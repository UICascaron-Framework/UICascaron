namespace UICascaron.Shell.Sync;

/// <summary>
/// La credencial propia del teléfono, que sólo sirve para subir (el PO, 21/12/2026, K3 1). El trabajo de fondo
/// la pide por dueño cuando la app tiene cuenta y el envío con la app cerrada está encendido; sin ella, avisa.
/// </summary>
public interface ICredencialesDeEquipo
{
    /// <summary>La credencial vigente del dueño, o null si no hay.</summary>
    Task<string?> DeAsync(string dueno, CancellationToken ct = default);
}
