using System.Text.Json;
using System.Text.Json.Serialization;

namespace UICascaron.Core.Fallas;

/// <summary>
/// El cierre inesperado anterior, tal como lo recibe el contenido por <c>diagnostics.lastExit</c> (tipo
/// «CierreAnterior» del contrato del puente).
/// </summary>
/// <param name="Clase">bajoMemoria, fallaNativa, anr, fallaAdministrada u otro.</param>
/// <param name="Texto">Lo que se le dice a la persona después de «La app se cerró la última vez: ».</param>
/// <param name="Fecha">Cuándo se cerró.</param>
/// <param name="Codigo">El código de ApplicationExitInfo (Android 11 o posterior); null si lo anotó el propio cascarón.</param>
/// <param name="Estado">El código de salida o la señal que informó el sistema.</param>
/// <param name="Descripcion">La descripción del sistema, que puede faltar y no tiene un formato estable.</param>
/// <param name="Detalle">El tipo de la excepción, si el cascarón la llegó a anotar antes de morir.</param>
public sealed record CierreAnterior(ClaseDeCierre Clase, string Texto, DateTimeOffset Fecha, int? Codigo = null,
    int? Estado = null, string? Descripcion = null, string? Detalle = null);

/// <summary>Una salida del proceso que informó el sistema (Android: el primer ApplicationExitInfo de la lista).</summary>
/// <param name="Codigo">getReason().</param>
/// <param name="Estado">getStatus().</param>
/// <param name="MarcaMs">getTimestamp(): milisegundos desde 1970-01-01 UTC.</param>
/// <param name="Descripcion">getDescription(); puede ser null.</param>
public sealed record SalidaDelSistema(int Codigo, int Estado, long MarcaMs, string? Descripcion = null);

/// <summary>
/// Lo que se guarda entre arranques: el último cierre inesperado y si ya se vio, y la última salida del sistema que
/// se procesó (para no avisar dos veces la misma).
/// </summary>
public sealed record EstadoDelCierre(CierreAnterior? Cierre = null, bool Visto = true, SalidaDelSistema? UltimaSalida = null)
{
    public static EstadoDelCierre Vacio { get; } = new();

    /// <summary>¿Hay un cierre inesperado que la persona todavía no vio?</summary>
    [JsonIgnore]
    public bool HaySinVer => Cierre is not null && !Visto;
}

/// <summary>Las decisiones sobre el cierre anterior, como funciones puras del estado guardado.</summary>
public static class SeguimientoDelCierre
{
    /// <summary>
    /// Al arrancar, con la salida más reciente que informó el sistema (null en iOS o en Android anterior al 11).
    ///   - Sin salida, o la misma (o una más vieja) que la ya procesada: nada cambia.
    ///   - Una salida nueva que la persona esperaba (la forzó, la quitó de recientes, se actualizó): se anota como
    ///     procesada y el cierre sin ver, si había, sigue sin ver.
    ///   - Una salida nueva inesperada: pasa a ser el cierre sin ver. Si el cascarón ya había anotado una falla
    ///     administrada sin manejar (el tipo de la excepción) y el sistema dice lo mismo, se conserva ese detalle.
    /// </summary>
    public static EstadoDelCierre AlArrancar(EstadoDelCierre estado, SalidaDelSistema? salida)
    {
        if (salida is null || salida.MarcaMs <= (estado.UltimaSalida?.MarcaMs ?? long.MinValue)) return estado;
        if (!CausaDeCierre.EsInesperado(salida.Codigo, salida.Estado)) return estado with { UltimaSalida = salida };

        var clase = CausaDeCierre.Clasificar(salida.Codigo);
        var detalle = estado is { HaySinVer: true, Cierre: { Clase: ClaseDeCierre.FallaAdministrada, Codigo: null } propio }
            && clase == ClaseDeCierre.FallaAdministrada ? propio.Detalle : null;
        var cierre = new CierreAnterior(clase, CausaDeCierre.Texto(clase), DateTimeOffset.FromUnixTimeMilliseconds(salida.MarcaMs),
            salida.Codigo, salida.Estado, salida.Descripcion, detalle);
        return new EstadoDelCierre(cierre, Visto: false, salida);
    }

    /// <summary>
    /// Una excepción sin manejar está por cerrar el proceso: se anota como cierre sin ver (con el tipo de la excepción),
    /// para el sistema que no informa salidas (iOS, Android anterior al 11). Si informa, el arranque siguiente la
    /// completa con su código.
    /// </summary>
    public static EstadoDelCierre AlFallarSinManejo(EstadoDelCierre estado, string tipoDeExcepcion, DateTimeOffset ahora) =>
        estado with
        {
            Cierre = new CierreAnterior(ClaseDeCierre.FallaAdministrada, CausaDeCierre.Texto(ClaseDeCierre.FallaAdministrada), ahora,
                Detalle: Falla.Recortar(tipoDeExcepcion, 200)),
            Visto = false
        };

    /// <summary>El cierre sin ver, si hay, y el estado con el cierre marcado como visto (se avisa una sola vez).</summary>
    public static (CierreAnterior? Cierre, EstadoDelCierre Estado) Tomar(EstadoDelCierre estado) =>
        estado.HaySinVer ? (estado.Cierre, estado with { Visto = true }) : (null, estado);
}

/// <summary>El estado del cierre, en un archivo JSON propio de los datos privados de la app.</summary>
public sealed class ArchivoDelCierre(string carpeta)
{
    public const string Archivo = "cierre-anterior.json";

    private readonly string _ruta = Path.Combine(carpeta, Archivo);

    /// <summary>El estado guardado; si no hay archivo, o está roto, el vacío.</summary>
    public EstadoDelCierre Leer()
    {
        if (!File.Exists(_ruta)) return EstadoDelCierre.Vacio;
        try
        {
            return JsonSerializer.Deserialize<EstadoDelCierre>(File.ReadAllText(_ruta, JsonDeFallas.Utf8SinBom), JsonDeFallas.EnUnaLinea)
                ?? EstadoDelCierre.Vacio;
        }
        catch (JsonException)
        {
            return EstadoDelCierre.Vacio;
        }
    }

    public void Guardar(EstadoDelCierre estado) =>
        JsonDeFallas.EscribirEntero(_ruta, JsonSerializer.Serialize(estado, JsonDeFallas.EnUnaLinea));
}
