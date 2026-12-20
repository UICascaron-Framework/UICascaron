namespace UICascaron.Core.Fallas;

/// <summary>Una entrada de la lista de salidas que guarda el sistema (ApplicationExitInfo): el proceso y su salida.</summary>
/// <param name="Proceso">El nombre del proceso (ProcessName). El principal se llama como el paquete.</param>
public sealed record SalidaDeUnProceso(string? Proceso, SalidaDelSistema Salida);

/// <summary>
/// Cuál de las salidas que guarda el sistema es la de la app. Con el pid 0 la lista trae las de TODOS los procesos del
/// paquete, de la más reciente a la más vieja, y el proceso aislado del WebView («…:sandboxed_process0») muere unos
/// milisegundos después del nuestro con otra causa (OTHER 13, «isolated not needed»). Si se toma la primera, la banda
/// del cierre anterior culpa al sistema de lo que fue, por ejemplo, un cierre forzado.
/// </summary>
public static class SalidasDelSistema
{
    /// <summary>Cuántas salidas se piden: alcanza para saltar las de los procesos del WebView.</summary>
    public const int CuantasPedir = 5;

    /// <summary>La primera salida (la más reciente) del proceso principal, el que se llama como el paquete; si no hay, null.</summary>
    public static SalidaDelSistema? DelProcesoPrincipal(IEnumerable<SalidaDeUnProceso>? salidas, string paquete) =>
        salidas?.FirstOrDefault(s => string.Equals(s.Proceso, paquete, StringComparison.Ordinal))?.Salida;
}
