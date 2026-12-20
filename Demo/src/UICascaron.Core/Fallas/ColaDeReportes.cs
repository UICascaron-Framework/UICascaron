using System.Text.Json;

namespace UICascaron.Core.Fallas;

/// <summary>
/// El puerto para mandar una falla a una API de reportes. El framework NO trae una implementación ni un servidor: la
/// app que quiera reportar registra la suya, y mientras no haya ninguna las fallas quedan pendientes en la cola local.
/// </summary>
public interface IPuertoDeReporte
{
    /// <summary>Manda una falla. true si la API la recibió; false (o una excepción) si hay que reintentar después.</summary>
    Task<bool> EnviarAsync(Falla falla, CancellationToken cancelacion = default);
}

/// <summary>Estado de una falla en la cola de reportes.</summary>
public enum EstadoDeReporte
{
    Pendiente,
    Enviado
}

/// <summary>Una entrada de la cola: la falla, su estado y cuántas veces se intentó mandarla.</summary>
public sealed record EntradaDeReporte(Falla Falla, EstadoDeReporte Estado, int Intentos = 0);

/// <summary>
/// La cola local de reportes, con estado, en un archivo JSON propio (no en la base, por la misma razón que el registro).
/// Tiene un tope de entradas: al pasarlo se quitan primero las enviadas más viejas y después las pendientes más viejas.
/// </summary>
public sealed class ColaDeReportes
{
    public const string Archivo = "reportes.json";
    public const int TopePorDefecto = 50;

    private readonly object _cerrojo = new();
    private readonly string _ruta;
    private readonly SemaphoreSlim _unaPasada = new(1, 1);

    public ColaDeReportes(string carpeta, int tope = TopePorDefecto)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tope, 1);
        _ruta = Path.Combine(carpeta, Archivo);
        Tope = tope;
    }

    public int Tope { get; }

    /// <summary>Todas las entradas, de la más vieja a la más nueva.</summary>
    public IReadOnlyList<EntradaDeReporte> Entradas
    {
        get { lock (_cerrojo) return Leer(); }
    }

    public int Pendientes => Entradas.Count(e => e.Estado == EstadoDeReporte.Pendiente);

    public void Encolar(Falla falla)
    {
        lock (_cerrojo)
        {
            var entradas = Leer();
            entradas.Add(new EntradaDeReporte(falla, EstadoDeReporte.Pendiente));
            Guardar(Recortar(entradas, Tope));
        }
    }

    /// <summary>
    /// Una pasada: manda cada pendiente por el puerto. La que llega queda «Enviado»; la que no (false o excepción)
    /// sigue pendiente con un intento más. Una pasada a la vez. Devuelve cuántas llegaron.
    /// </summary>
    public async Task<int> ProcesarAsync(IPuertoDeReporte puerto, CancellationToken cancelacion = default)
    {
        ArgumentNullException.ThrowIfNull(puerto);
        await _unaPasada.WaitAsync(cancelacion).ConfigureAwait(false);
        try
        {
            List<EntradaDeReporte> pendientes;
            lock (_cerrojo) pendientes = Leer().Where(e => e.Estado == EstadoDeReporte.Pendiente).ToList();

            var enviadas = 0;
            foreach (var entrada in pendientes)
            {
                cancelacion.ThrowIfCancellationRequested();
                bool llego;
                try
                {
                    llego = await puerto.EnviarAsync(entrada.Falla, cancelacion).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    llego = false;
                }
                if (llego) enviadas++;
                Actualizar(entrada.Falla.Id, e => llego
                    ? e with { Estado = EstadoDeReporte.Enviado, Intentos = e.Intentos + 1 }
                    : e with { Intentos = e.Intentos + 1 });
            }
            return enviadas;
        }
        finally
        {
            _unaPasada.Release();
        }
    }

    /// <summary>Con más de <paramref name="tope"/> entradas, quita las enviadas más viejas y después las pendientes más viejas.</summary>
    public static List<EntradaDeReporte> Recortar(List<EntradaDeReporte> entradas, int tope)
    {
        var sobran = entradas.Count - tope;
        if (sobran <= 0) return entradas;
        var quitar = entradas.Where(e => e.Estado == EstadoDeReporte.Enviado)
            .Concat(entradas.Where(e => e.Estado == EstadoDeReporte.Pendiente))
            .Take(sobran)
            .Select(e => e.Falla.Id)
            .ToHashSet(StringComparer.Ordinal);
        return entradas.Where(e => !quitar.Contains(e.Falla.Id)).ToList();
    }

    private void Actualizar(string id, Func<EntradaDeReporte, EntradaDeReporte> cambio)
    {
        lock (_cerrojo)
        {
            var entradas = Leer();
            var i = entradas.FindIndex(e => e.Falla.Id == id);
            if (i < 0) return;   // la sacó el tope mientras se mandaba
            entradas[i] = cambio(entradas[i]);
            Guardar(entradas);
        }
    }

    private List<EntradaDeReporte> Leer()
    {
        if (!File.Exists(_ruta)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<EntradaDeReporte>>(File.ReadAllText(_ruta, JsonDeFallas.Utf8SinBom), JsonDeFallas.EnUnaLinea) ?? [];
        }
        catch (JsonException)
        {
            return [];   // un archivo roto no frena al cascarón: la cola vuelve a empezar
        }
    }

    private void Guardar(List<EntradaDeReporte> entradas) =>
        JsonDeFallas.EscribirEntero(_ruta, JsonSerializer.Serialize(entradas, JsonDeFallas.EnUnaLinea));
}
