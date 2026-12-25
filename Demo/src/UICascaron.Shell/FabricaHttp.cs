using UICascaron.Core.Sync;
using UICascaron.Core.Auth;
using UICascaron.Core.Outbox;
using UICascaron.Core.Red;
using UICascaron.Shell.Auth;
using UICascaron.Shell.Red;

namespace UICascaron.Shell;

/// <summary>
/// Borrador §6 «Actividad» — Todo HttpClient del framework sale de acá, con la cadena de DelegatingHandler propia:
///
///   receptor:  ManejadorDeSesion (Bearer, 401)  →  ManejadorDeRed (registro, falla → RedSinServidor)  →  HttpClientHandler
///   canal:                                         ManejadorDeRed                                    →  HttpClientHandler
///
/// El canal no lleva token: es un servidor estático público cuyo índice va firmado (P2).
/// HttpClientHandler, en .NET para Android, usa el manejador nativo (AndroidMessageHandler) como el «new HttpClient()»
/// de A3: respeta la configuración de red de Android (sólo HTTPS y la CA de demostración en Debug). En iOS usa el
/// manejador nativo (NSUrlSessionHandler), que respeta App Transport Security con sus valores por defecto; la CA de
/// demostración no va en la app sino en el simulador (UICascaron.Shell.csproj, README «El cascarón en iOS»).
/// El chequeo de salud del monitor NO usa esta fábrica: si pasara por ManejadorDeRed se contaría dos veces.
///
/// K2-4 — El tope de la conexión (DNS, TCP y TLS) va aparte del tope del pedido y es corto (TopesDelEnvio.Conexion):
/// en Android, AndroidMessageHandler.ConnectTimeout; fuera de los teléfonos, SocketsHttpHandler.ConnectTimeout. En iOS
/// el manejador nativo no tiene un tope de conexión propio: ahí manda sólo el tope del pedido.
///
/// Regla 5 (ADR-0004) — ManejadorDeHoraDelServidor va primero en las dos cadenas: lee el Date de toda respuesta del
/// receptor y del canal (también la de un 401) y guarda el desfase en el RelojDelServidor.
///
/// K2-5 (B2) — Al cambiar de red se recrean los clientes del receptor y del canal: quien los usa guarda un
/// <see cref="ClienteRenovable"/> (Renovable…) y pide el HttpClient en cada uso; el próximo pedido después del cambio sale
/// por uno nuevo, con el mismo manejador nativo (conexión nueva y el nombre resuelto otra vez).
/// </summary>
public sealed class FabricaHttp(ISesionDelUsuario sesion, IMonitorDeRed red, RelojDelServidor reloj, RenovadorDeClientes renovador)
{
    public ClienteRenovable RenovableParaReceptor(Uri baseAddress, TimeSpan timeout) =>
        new(renovador, () => CrearParaReceptor(baseAddress, timeout));

    public ClienteRenovable RenovableParaCanal(Uri baseAddress, TimeSpan timeout) =>
        new(renovador, () => CrearParaCanal(baseAddress, timeout));

    /// <summary>K2-5 (B2) — El corte de la red vigente: un cambio de red lo cancela. Se pide en cada envío.</summary>
    public CancellationToken CorteDeRed => renovador.Corte;

    public HttpClient CrearParaReceptor(Uri baseAddress, TimeSpan timeout) =>
        new(new ManejadorDeHoraDelServidor(reloj) { InnerHandler = new ManejadorDeSesion(sesion) { InnerHandler = new ManejadorDeRed(red, "receptor") { InnerHandler = ManejadorNativo() } } })
        {
            BaseAddress = baseAddress,
            Timeout = timeout
        };

    public HttpClient CrearParaCanal(Uri baseAddress, TimeSpan timeout) =>
        new(new ManejadorDeHoraDelServidor(reloj) { InnerHandler = new ManejadorDeRed(red, "canal") { InnerHandler = ManejadorNativo() } })
        {
            BaseAddress = baseAddress,
            Timeout = timeout
        };

    /// <summary>K2-4 — El manejador de la plataforma, con el tope corto de conexión donde la plataforma lo tiene.</summary>
    private static HttpMessageHandler ManejadorNativo() =>
#if ANDROID
        new Xamarin.Android.Net.AndroidMessageHandler { ConnectTimeout = TopesDelEnvio.Conexion };
#elif IOS || MACCATALYST
        new HttpClientHandler();
#else
        new SocketsHttpHandler { ConnectTimeout = TopesDelEnvio.Conexion };
#endif
}
