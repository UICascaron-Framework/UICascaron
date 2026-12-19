using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Content.Bridge;

// Puente 2.3: la pantalla Diagnóstico del cascarón, desde el contenido (método sin capacidad).
//
// Un cascarón anterior al 2.3 no tiene el método y contesta MetodoInexistente. Antes de ofrecerlo, el contenido
// pregunta BridgeSession.PuedeAbrirDiagnostico, que mira la versión del puente del saludo.
public sealed partial class BridgeClient
{
    /// <summary>La versión del puente que trajo diagnostics.open (método nuevo: menor, P3).</summary>
    public static VersionSemantica PuenteConDiagnostico { get; } = VersionSemantica.Crear(2, 3, 0);

    /// <summary>
    /// diagnostics.open — El cascarón abre su pantalla Diagnóstico encima del contenido (la persona vuelve con la
    /// flecha de su barra). Contesta enseguida; no espera a que la persona salga.
    /// </summary>
    /// <exception cref="BridgeException">
    /// Con la app bloqueada, <see cref="BridgeException.EsBloqueada"/>. Con un cascarón anterior al puente 2.3,
    /// <see cref="CodigosDeError.MetodoInexistente"/>.
    /// </exception>
    public Task DiagnosticsOpenAsync() => CallAsync("diagnostics.open");
}
