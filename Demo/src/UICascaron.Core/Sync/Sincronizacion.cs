using UICascaron.Core.Red;

namespace UICascaron.Core.Sync;

/// <summary>
/// ADR-0004, regla 5 (K2-3) — La hora del servidor: la del teléfono más el desfase que se leyó del encabezado
/// <c>Date</c> de la última respuesta del receptor o del canal. Sin desfase conocido, la del teléfono.
///
/// La usan el <c>fin</c> del comprobante y el vencimiento de la sesión, que antes se calculaba y se comparaba con la
/// hora del teléfono: si la persona corrige el reloj entre el ingreso y la renovación, la sesión vencía antes o
/// después de lo que dijo el servidor. El reloj nunca bloquea la captura: sólo avisa (<see cref="FueraDeUmbral"/>).
///
/// <c>Date</c> tiene resolución de un segundo y llega con la demora de la red: el desfase lleva ese error (menos de
/// un par de segundos en una red sana), muy por debajo del umbral del aviso.
/// </summary>
public sealed class RelojDelServidor(TimeProvider telefono)
{
    private readonly object _cerrojo = new();
    private TimeSpan? _desfase;
    private DateTimeOffset? _ultimaRespuesta;

    /// <summary>Hora del servidor menos hora del teléfono al recibir la última respuesta. Null si nunca respondió.</summary>
    public TimeSpan? Desfase { get { lock (_cerrojo) return _desfase; } }

    /// <summary>La hora (del servidor) de la última respuesta. La muestra Diagnóstico.</summary>
    public DateTimeOffset? UltimaRespuesta { get { lock (_cerrojo) return _ultimaRespuesta; } }

    /// <summary>El desfase en segundos enteros, como lo publica <c>sync.status</c> (<c>desfaseSeg</c>).</summary>
    public int? DesfaseSeg => Desfase is { } d ? (int)Math.Round(d.TotalSeconds) : null;

    /// <summary>Cambió el desfase o llegó otra respuesta. Quien guarda el estado entre arranques se suscribe.</summary>
    public event Action? Cambio;

    /// <summary>La hora del servidor ahora.</summary>
    public DateTimeOffset Ahora => telefono.GetUtcNow() + (Desfase ?? TimeSpan.Zero);

    /// <summary>Una respuesta del servidor con su <c>Date</c>: se recalcula el desfase contra la hora del teléfono de ahora.</summary>
    public void Registrar(DateTimeOffset horaDelServidor)
    {
        lock (_cerrojo)
        {
            _desfase = horaDelServidor - telefono.GetUtcNow();
            _ultimaRespuesta = horaDelServidor;
        }
        Cambio?.Invoke();
    }

    /// <summary>Lo que se guardó en el arranque anterior. No dispara <see cref="Cambio"/>.</summary>
    public void Restaurar(TimeSpan? desfase, DateTimeOffset? ultimaRespuesta)
    {
        lock (_cerrojo)
        {
            _desfase = desfase;
            _ultimaRespuesta = ultimaRespuesta;
        }
    }

    /// <summary>Si ya pasó un instante calculado con esta misma hora (un vencimiento de la sesión).</summary>
    public bool YaPaso(DateTimeOffset instante) => instante <= Ahora;

    /// <summary>Regla 5 — El aviso «Revisá la hora del teléfono»: el desfase, para un lado o para el otro, pasa el umbral.</summary>
    public bool FueraDeUmbral(int umbralSeg) => Desfase is { } d && Math.Abs(d.TotalSeconds) > umbralSeg;
}

/// <summary>
/// Regla 5 — El eslabón de la cadena de <c>FabricaHttp</c> (receptor y canal) que lee el <c>Date</c> de cada
/// respuesta y se lo pasa al <see cref="RelojDelServidor"/>. Una respuesta sin <c>Date</c> no cambia nada.
/// </summary>
public sealed class ManejadorDeHoraDelServidor(RelojDelServidor reloj) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var respuesta = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (respuesta.Headers.Date is { } hora) reloj.Registrar(hora);
        return respuesta;
    }
}

/// <summary>K3 2 — Con qué red envía sola la bandeja (<c>-p:FcSincronizacionAutomatica</c> y <c>sync.setAutomatic</c>).</summary>
public enum RedDeLaAutomatica
{
    /// <summary>No envía sola: sólo con el botón.</summary>
    Apagada,
    /// <summary>Sólo con Wi-Fi o Ethernet (no con datos móviles). La sugerencia de Trayecto.</summary>
    Wifi,
    /// <summary>Con cualquier red. Lo que hacía la bandeja antes de esta pieza; la de RelevamientoVial.</summary>
    WifiYDatos
}

/// <summary>K3 10 — Cómo bajan los cambios del servidor (<c>-p:FcBajada</c>).</summary>
public enum ModoDeBajada
{
    /// <summary>Sólo con <c>sync.run</c>; si el servidor tiene algo más nuevo, se avisa. Como Trayecto.</summary>
    Manual,
    /// <summary>Cada sincronización automática también baja: el plan se iguala solo. Como RelevamientoVial.</summary>
    Automatica
}

/// <summary>ADR-0004, regla 10 — Las decisiones de la sincronización automática, sin teléfono, para probarlas.</summary>
public static class PoliticaDeSincronizacion
{
    /// <summary>K3 2 — Si la bandeja envía sola con esta red. El botón (sync.run, outbox.sendNow) no pasa por acá: siempre anda.</summary>
    public static bool EnviaSola(RedDeLaAutomatica automatica, EstadoDeRed red) => automatica switch
    {
        RedDeLaAutomatica.Apagada => false,
        // EnLinea es Wi-Fi o Ethernet; EnLineaMedida, datos móviles sin Wi-Fi (perfiles de conexión del monitor de red).
        RedDeLaAutomatica.Wifi => red == EstadoDeRed.EnLinea,
        _ => red is EstadoDeRed.EnLinea or EstadoDeRed.EnLineaMedida
    };

    /// <summary>El valor del puente: "apagada", "wifi" o "wifiYDatos".</summary>
    public static string Texto(RedDeLaAutomatica red) => red switch
    {
        RedDeLaAutomatica.Apagada => "apagada",
        RedDeLaAutomatica.Wifi => "wifi",
        _ => "wifiYDatos"
    };

    /// <summary>Lee "apagada", "wifi" o "wifiYDatos" (sin distinguir mayúsculas). Null si no es ninguno.</summary>
    public static RedDeLaAutomatica? LeerRed(string? texto) =>
        Enum.TryParse<RedDeLaAutomatica>(texto, ignoreCase: true, out var red) && Enum.IsDefined(red) ? red : null;

    /// <summary>Lee "automatica" o "manual". Null si no es ninguno.</summary>
    public static ModoDeBajada? LeerBajada(string? texto) =>
        Enum.TryParse<ModoDeBajada>(texto, ignoreCase: true, out var modo) && Enum.IsDefined(modo) ? modo : null;

    /// <summary>
    /// K3 10, modo manual — Los conjuntos que el servidor tiene en una versión más nueva que la del teléfono: el aviso
    /// «hay datos nuevos para bajar». Un conjunto que el teléfono no tiene no se avisa: se baja con sync.run.
    /// </summary>
    public static IReadOnlyList<string> Novedades(IReadOnlyDictionary<string, int> delTelefono, IReadOnlyDictionary<string, int> delServidor) =>
        [.. delServidor.Where(s => delTelefono.TryGetValue(s.Key, out var v) && s.Value > v).Select(s => s.Key).Order(StringComparer.Ordinal)];
}

/// <summary>Un conjunto bajado en una sincronización, con la versión que quedó en el teléfono.</summary>
public sealed record BajadaDelComprobante(string Conjunto, int Version);

/// <summary>
/// Propuesta del expediente 0003, §3.2 — Lo que dejó una sincronización. <c>fin</c> va en ms Unix, en la hora del
/// servidor (regla 5). <c>pendientes</c> y <c>enRevision</c> son del dueño visible; <c>otrosDuenos</c> cuenta los
/// pendientes de las otras cuentas del teléfono (respuesta 4 del PO, teléfono compartido).
/// </summary>
public sealed record Comprobante(
    string Resultado,
    string? Motivo,
    long Fin,
    int Subidas,
    IReadOnlyList<BajadaDelComprobante> Bajadas,
    int Pendientes,
    int OtrosDuenos,
    int EnRevision)
{
    public const string Completa = "completa";
    public const string Incompleta = "incompleta";

    /// <summary>Lo que lee la persona: «Datos sincronizados» o «Sincronización incompleta: …».</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Texto => Resultado == Completa ? "Datos sincronizados" : $"Sincronización incompleta: {Motivo}";

    /// <summary>
    /// Arma el comprobante. Completa = no quedó nada pendiente y la bajada no falló. Si no, incompleta, con el motivo en
    /// palabras de la persona: «sin conexión», «quedan N por enviar», «no se pudo bajar X» (juntos si hay más de uno).
    /// </summary>
    /// <param name="conServidor">Si había servidor al empezar. Sin él no se sube ni se baja nada.</param>
    /// <param name="noBajados">Los conjuntos que se intentaron bajar y no se pudo.</param>
    public static Comprobante Armar(bool conServidor, int subidas, IReadOnlyList<BajadaDelComprobante> bajadas,
        IReadOnlyList<string> noBajados, int pendientes, int otrosDuenos, int enRevision, DateTimeOffset finDelServidor)
    {
        List<string> motivos = [];
        if (!conServidor) motivos.Add("sin conexión");
        if (pendientes > 0) motivos.Add(pendientes == 1 ? "queda 1 por enviar" : $"quedan {pendientes} por enviar");
        if (conServidor && noBajados.Count > 0) motivos.Add($"no se pudo bajar {string.Join(", ", noBajados)}");
        return new Comprobante(motivos.Count == 0 ? Completa : Incompleta, motivos.Count == 0 ? null : string.Join("; ", motivos),
            finDelServidor.ToUnixTimeMilliseconds(), subidas, bajadas, pendientes, otrosDuenos, enRevision);
    }
}
