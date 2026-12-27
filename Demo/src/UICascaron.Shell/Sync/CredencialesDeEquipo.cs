using Microsoft.Maui.Storage;
using UICascaron.Core.Auth;

namespace UICascaron.Shell.Sync;

/// <summary>
/// El PO, 21/12/2026, K3 1 — La credencial propia del teléfono en el almacén seguro del sistema (SecureStorage: en
/// Android, cifrada con una clave de la Keystore), una por dueño. Las reglas de cuándo se pide y cuándo se olvida son
/// de Core (<see cref="CredencialDelTelefono"/>). Una sola instancia por proceso: el índice se reescribe bajo cerrojo.
/// </summary>
public sealed class CredencialesDeEquipo : ICredencialesDeEquipo
{
    public static CredencialesDeEquipo Instancia { get; } = new();

    private readonly SemaphoreSlim _cerrojo = new(1, 1);

    private CredencialesDeEquipo() { }

    public async Task<string?> DeAsync(string dueno, CancellationToken ct = default) =>
        await SecureStorage.Default.GetAsync(CredencialDelTelefono.ClaveDe(dueno)).ConfigureAwait(false) is { Length: > 0 } c ? c : null;

    /// <summary>Guarda la credencial del dueño (reemplaza la anterior) y lo anota en el índice.</summary>
    public async Task GuardarAsync(string dueno, string credencial, CancellationToken ct = default)
    {
        await _cerrojo.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await SecureStorage.Default.SetAsync(CredencialDelTelefono.ClaveDe(dueno), credencial).ConfigureAwait(false);
            var indice = CredencialDelTelefono.LeerIndice(await SecureStorage.Default.GetAsync(CredencialDelTelefono.ClaveDelIndice).ConfigureAwait(false));
            await SecureStorage.Default.SetAsync(CredencialDelTelefono.ClaveDelIndice, CredencialDelTelefono.EscribirIndice(indice.Append(dueno))).ConfigureAwait(false);
        }
        finally
        {
            _cerrojo.Release();
        }
    }

    /// <summary>El PO, 21/12/2026, K3 1 — Olvida la credencial del dueño: el receptor la rechazó porque se revocó o venció.</summary>
    public async Task OlvidarAsync(string dueno, CancellationToken ct = default)
    {
        await _cerrojo.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SecureStorage.Default.Remove(CredencialDelTelefono.ClaveDe(dueno));
            var quedan = CredencialDelTelefono.LeerIndice(await SecureStorage.Default.GetAsync(CredencialDelTelefono.ClaveDelIndice).ConfigureAwait(false))
                .Where(d => !string.Equals(d, dueno, StringComparison.Ordinal)).ToList();
            if (quedan.Count == 0) SecureStorage.Default.Remove(CredencialDelTelefono.ClaveDelIndice);
            else await SecureStorage.Default.SetAsync(CredencialDelTelefono.ClaveDelIndice, CredencialDelTelefono.EscribirIndice(quedan)).ConfigureAwait(false);
            Bitacora.Log($"sesión: credencial de equipo olvidada ({dueno}, el receptor la rechazó)");
        }
        finally
        {
            _cerrojo.Release();
        }
    }

    /// <summary>
    /// Olvida la credencial de cada dueño guardado que ya no es el de la sesión y no tiene pendientes
    /// (<see cref="CredencialDelTelefono.HayQueOlvidarla"/>). Se llama al cerrar sesión y cuando sale lo pendiente.
    /// </summary>
    public async Task RevisarAsync(string? duenoDeLaSesion, Func<string, Task<int>> pendientesDe, CancellationToken ct = default)
    {
        await _cerrojo.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var indice = CredencialDelTelefono.LeerIndice(await SecureStorage.Default.GetAsync(CredencialDelTelefono.ClaveDelIndice).ConfigureAwait(false));
            var quedan = new List<string>();
            foreach (var dueno in indice)
            {
                if (CredencialDelTelefono.HayQueOlvidarla(dueno, duenoDeLaSesion, await pendientesDe(dueno).ConfigureAwait(false)))
                {
                    SecureStorage.Default.Remove(CredencialDelTelefono.ClaveDe(dueno));
                    Bitacora.Log($"sesión: credencial de equipo olvidada ({dueno}, sin pendientes)");
                }
                else quedan.Add(dueno);
            }
            if (quedan.Count == 0) SecureStorage.Default.Remove(CredencialDelTelefono.ClaveDelIndice);
            else await SecureStorage.Default.SetAsync(CredencialDelTelefono.ClaveDelIndice, CredencialDelTelefono.EscribirIndice(quedan)).ConfigureAwait(false);
        }
        finally
        {
            _cerrojo.Release();
        }
    }
}
