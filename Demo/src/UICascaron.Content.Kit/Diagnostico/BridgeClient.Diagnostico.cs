using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Fallas;

namespace UICascaron.Content.Bridge;

// Puente 2.3: la pantalla Diagnóstico del cascarón, desde el contenido (método sin capacidad). Puente 2.4: la captura
// de fallas, el cierre anterior (diagnostics.lastExit) y las fallas del contenido (diagnostics.reportFault).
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

    /// <summary>La versión del puente que trajo la captura de fallas: diagnostics.lastExit y diagnostics.reportFault.</summary>
    public static VersionSemantica PuenteConFallas { get; } = VersionSemantica.Crear(2, 4, 0);

    /// <summary>
    /// diagnostics.lastExit — El cierre inesperado anterior de la app, si la persona todavía no lo vio; null si no hay.
    /// Desde esta llamada queda visto: el cascarón lo devuelve una sola vez.
    /// </summary>
    /// <exception cref="BridgeException">
    /// Con la app bloqueada, <see cref="BridgeException.EsBloqueada"/>. Con un cascarón anterior al puente 2.4,
    /// <see cref="CodigosDeError.MetodoInexistente"/>.
    /// </exception>
    public async Task<CierreAnterior?> DiagnosticsLastExitAsync() =>
        (await CallAsync<ResultadoDelCierre>("diagnostics.lastExit")).Cierre;

    /// <summary>
    /// diagnostics.reportFault — Anota una falla del contenido en el registro del cascarón y en su cola de reportes.
    /// El cascarón recorta mensaje a 500 caracteres, detalle a 4000 y pantalla a 200.
    /// </summary>
    public Task DiagnosticsReportFaultAsync(string mensaje, string? detalle = null, string? pantalla = null) =>
        CallAsync("diagnostics.reportFault", new { mensaje, detalle, pantalla });

    private sealed record ResultadoDelCierre(CierreAnterior? Cierre);
}
