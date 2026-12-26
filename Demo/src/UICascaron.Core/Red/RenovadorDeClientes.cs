using UICascaron.Core.Outbox;

namespace UICascaron.Core.Red;

/// <summary>
/// K2-5 (B2) — Lo que dice el sistema sobre la red en un momento: si hay internet y por qué perfiles (WiFi, celular…).
/// Dos huellas distintas son un cambio de red; un evento repetido con la misma huella no lo es.
/// </summary>
public sealed record HuellaDeRed(bool HayRed, IReadOnlyCollection<string> Perfiles)
{
    public static readonly HuellaDeRed SinRed = new(false, []);

    private string Clave => HayRed ? string.Join(",", Perfiles.Order(StringComparer.Ordinal)) : "";

    /// <summary>K2-5 — Cambió el perfil (WiFi → datos, una WiFi → otra que el sistema anuncia distinto) o volvió la red.</summary>
    public static bool EsCambio(HuellaDeRed anterior, HuellaDeRed nueva) =>
        nueva.HayRed && (!anterior.HayRed || anterior.Clave != nueva.Clave);

    public override string ToString() => HayRed ? (Perfiles.Count == 0 ? "con red" : string.Join(", ", Perfiles)) : "sin red";
}

/// <summary>
/// K2-5 (B2) — «Al cambiar de red se recrean los clientes del receptor y del canal, cancelando el PUT en curso (la
/// idempotencia cubre el doble envío). […] La persona ve "reconectando"».
///
///   - Cada cambio de red abre una generación nueva: los <see cref="ClienteRenovable"/> crean su HttpClient de nuevo en
///     el próximo uso (conexión nueva y el nombre resuelto otra vez) y el <see cref="Corte"/> de la generación vieja se
///     cancela, lo que corta el pedido en vuelo con el cliente viejo.
///   - Ese corte es falla de red: la fila se reintenta y nunca va a carta muerta (K2-7), y no suma al contador de la
///     foto (K2-4): el corte no es culpa del adjunto (<see cref="TramoDeEnvio.CortePorCambioDeRed"/>).
///   - <see cref="Reconectando"/> vale desde el cambio hasta el próximo chequeo de salud bueno.
/// Sin teléfono: el monitor de red le pasa la huella de cada evento y la bitácora entra como delegado.
/// </summary>
public sealed class RenovadorDeClientes(Action<string>? bitacora = null)
{
    private readonly object _cerrojo = new();
    private CancellationTokenSource _corte = new();
    private HuellaDeRed? _ultima;
    private bool _reconectando;

    /// <summary>Cuántas veces se recrearon los clientes.</summary>
    public int Generacion { get; private set; }

    /// <summary>El token de la generación vigente: el cambio de red lo cancela. Se pide en cada envío, nunca se guarda.</summary>
    public CancellationToken Corte { get { lock (_cerrojo) return _corte.Token; } }

    public bool Reconectando { get { lock (_cerrojo) return _reconectando; } }

    /// <summary>Un evento del sistema. Devuelve true si fue un cambio de red (y se recrearon los clientes).</summary>
    public bool AlCambiarLaRed(HuellaDeRed nueva)
    {
        CancellationTokenSource vieja;
        HuellaDeRed? anterior;
        lock (_cerrojo)
        {
            anterior = _ultima;
            _ultima = nueva;
            // La primera lectura es la línea de base: los clientes recién creados ya son de esta red.
            if (anterior is null || !HuellaDeRed.EsCambio(anterior, nueva)) return false;
            vieja = _corte;
            _corte = new CancellationTokenSource();
            Generacion++;
            _reconectando = true;
        }
        bitacora?.Invoke($"red: clientes recreados ({anterior} → {nueva})");
        vieja.Cancel();   // no se libera: quien lo enlazó todavía puede preguntarle si se canceló
        return true;
    }

    /// <summary>El chequeo de salud (o una llamada) respondió: termina el «reconectando».</summary>
    public void AlChequeoBueno()
    {
        lock (_cerrojo) _reconectando = false;
    }

    /// <summary>
    /// K2-5 — El tramo de una foto cortada por el cambio de red: Reintentar, sin sumar al contador de la foto, y la
    /// línea de la bitácora con lo que llegó a salir.
    /// </summary>
    public static TramoDeEnvio FotoCancelada(string id, long enviados, long total, out string lineaDeBitacora)
    {
        lineaDeBitacora = $"red: foto {id} cancelada por cambio de red ({enviados} de {total} bytes)";
        return new(ResultadoDeEnvio.Reintentar, $"cancelada por cambio de red ({enviados} de {total} bytes)") { CortePorCambioDeRed = true };
    }
}

/// <summary>
/// K2-5 (B2) — Un HttpClient que se pide en cada uso (<see cref="Actual"/>), nunca una copia guardada: después de un
/// cambio de red, el próximo pedido sale por un cliente nuevo de la misma fábrica (en Android, AndroidMessageHandler).
/// </summary>
public sealed class ClienteRenovable(RenovadorDeClientes renovador, Func<HttpClient> crear) : IDisposable
{
    private readonly object _cerrojo = new();
    private HttpClient? _cliente;
    private int _generacion = -1;

    public HttpClient Actual
    {
        get
        {
            HttpClient? viejo = null;
            HttpClient actual;
            lock (_cerrojo)
            {
                var generacion = renovador.Generacion;
                if (_cliente is null || generacion != _generacion)
                {
                    viejo = _cliente;
                    _cliente = crear();
                    _generacion = generacion;
                }
                actual = _cliente;
            }
            // El pedido en vuelo del viejo ya se canceló con el corte de su generación; liberarlo cierra sus conexiones.
            viejo?.Dispose();
            return actual;
        }
    }

    public void Dispose()
    {
        lock (_cerrojo) _cliente?.Dispose();
    }
}
