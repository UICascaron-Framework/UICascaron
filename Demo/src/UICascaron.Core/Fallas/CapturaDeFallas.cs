namespace UICascaron.Core.Fallas;

/// <summary>
/// La captura de fallas del cascarón, en una carpeta de los datos privados de la app: el registro (JSONL rotado), la
/// cola local de reportes y el estado del cierre anterior. Ninguno usa la base.
///
/// Qué se reporta (va a la cola, además del registro): las excepciones sin manejar, las tareas no observadas, las
/// fallas del contenido y un cierre anterior inesperado. Los errores manejados del cascarón (Bitacora.Error) sólo se
/// anotan en el registro.
/// </summary>
public sealed class CapturaDeFallas
{
    private readonly TimeProvider _reloj;
    private readonly object _cerrojoDelCierre = new();

    public CapturaDeFallas(string carpeta, TimeProvider? reloj = null, long topeDelRegistro = RegistroDeFallas.TopePorDefecto,
        int topeDeLaCola = ColaDeReportes.TopePorDefecto)
    {
        _reloj = reloj ?? TimeProvider.System;
        Registro = new RegistroDeFallas(carpeta, topeDelRegistro);
        Cola = new ColaDeReportes(carpeta, topeDeLaCola);
        Cierre = new ArchivoDelCierre(carpeta);
    }

    public RegistroDeFallas Registro { get; }

    public ColaDeReportes Cola { get; }

    public ArchivoDelCierre Cierre { get; }

    /// <summary>Anota una falla en el registro y, si <paramref name="reportar"/>, la encola para la API de reportes.</summary>
    public Falla Anotar(OrigenDeFalla origen, string tipo, string mensaje, string? detalle = null, string? pantalla = null,
        bool reportar = false)
    {
        var falla = Falla.Nueva(_reloj.GetUtcNow(), origen, tipo, mensaje, detalle, pantalla);
        Registro.Anotar(falla);
        if (reportar) Cola.Encolar(falla);
        return falla;
    }

    /// <summary>Una excepción sin manejar, justo antes de que muera el proceso: registro, cola y cierre sin ver.</summary>
    public Falla AnotarSinManejo(string tipo, Exception excepcion)
    {
        var falla = Anotar(OrigenDeFalla.Cascaron, tipo, $"{excepcion.GetType().FullName}: {excepcion.Message}", excepcion.ToString(),
            reportar: true);
        lock (_cerrojoDelCierre)
            Cierre.Guardar(SeguimientoDelCierre.AlFallarSinManejo(Cierre.Leer(), excepcion.GetType().FullName ?? excepcion.GetType().Name, falla.Fecha));
        return falla;
    }

    /// <summary>
    /// Al arrancar, con la última salida que informó el sistema (null si no informa). Una salida nueva queda en el
    /// registro; si fue inesperada, también en la cola. Devuelve el estado que quedó.
    /// </summary>
    public EstadoDelCierre AlArrancar(SalidaDelSistema? salida)
    {
        EstadoDelCierre antes, despues;
        lock (_cerrojoDelCierre)
        {
            antes = Cierre.Leer();
            despues = SeguimientoDelCierre.AlArrancar(antes, salida);
            if (despues == antes) return antes;
            Cierre.Guardar(despues);
        }

        var nueva = despues.UltimaSalida!;
        var inesperada = !ReferenceEquals(despues.Cierre, antes.Cierre);
        var falla = Falla.Nueva(DateTimeOffset.FromUnixTimeMilliseconds(nueva.MarcaMs), OrigenDeFalla.Sistema,
            inesperada ? "cierreAnterior" : "salidaEsperada",
            $"{CausaDeCierre.Nombre(nueva.Codigo)} (código {nueva.Codigo}, estado {nueva.Estado}){(inesperada ? $": {despues.Cierre!.Texto}" : "")}",
            nueva.Descripcion);
        Registro.Anotar(falla);
        if (inesperada) Cola.Encolar(falla);
        return despues;
    }

    /// <summary>El estado del cierre, sin cambiarlo (para la pantalla Diagnóstico).</summary>
    public EstadoDelCierre LeerEstadoDelCierre()
    {
        lock (_cerrojoDelCierre) return Cierre.Leer();
    }

    /// <summary>diagnostics.lastExit: el cierre inesperado sin ver, si hay, y desde ahora queda visto.</summary>
    public CierreAnterior? TomarCierreSinVer()
    {
        lock (_cerrojoDelCierre)
        {
            var (cierre, estado) = SeguimientoDelCierre.Tomar(Cierre.Leer());
            if (cierre is not null) Cierre.Guardar(estado);
            return cierre;
        }
    }
}
