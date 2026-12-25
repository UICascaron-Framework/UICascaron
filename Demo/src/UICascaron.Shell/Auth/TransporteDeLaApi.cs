using UICascaron.Core.Auth;
using UICascaron.Core.Red;
using UICascaron.Shell.Red;

namespace UICascaron.Shell.Auth;

/// <summary>
/// ADR-0002, pieza B — El transporte del ingreso Api en el cascarón, al estilo de <see cref="ClienteDelEmisor"/>: el
/// contrato y la lectura de respuestas son de Core (<see cref="ClienteDeLaApi"/>, <see cref="ContratoDeLaApi"/>).
///
/// El HttpClient NO lleva ManejadorDeSesion (el ingreso, la renovación y el cierre no usan el token de datos) y SÍ
/// ManejadorDeRed: la llamada queda en el registro de Diagnóstico, que anota URL y código HTTP, nunca cuerpos (la clave
/// y la renovación sólo viajan en el cuerpo del POST). HttpClientHandler usa el manejador nativo de la plataforma.
/// </summary>
public static class TransporteDeLaApi
{
    public static ClienteDeLaApi Crear(ConfiguracionApi configuracion, IMonitorDeRed red, UICascaron.Core.Sync.RelojDelServidor reloj) =>
        new(new HttpClient(new ManejadorDeRed(red, "api") { InnerHandler = new HttpClientHandler() })
        {
            Timeout = TimeSpan.FromSeconds(20)
        }, configuracion, () => reloj.Ahora);   // regla 5: vencimientos en la hora del servidor
}
