using System.Text.Json;
using UICascaron.Core.Auth;

namespace UICascaron.Shell.Auth;

/// <summary>
/// Los métodos auth.* del puente (DISENO §6). El despachador le pasa todo método que empiece con «auth.»: así el
/// constructor de autenticación trabaja en este archivo y no en el despachador. Sólo devuelve SesionInformada: nunca
/// tokens (P3).
/// </summary>
public sealed class AtencionDeSesion(ISesionDelUsuario sesion, IServiceProvider servicios)
{
    public static bool Atiende(string metodo) => metodo.StartsWith("auth.", StringComparison.Ordinal);

    public async Task<object> ResolverAsync(string metodo, JsonElement p, CancellationToken ct)
    {
        switch (metodo)
        {
            case "auth.status":
                // El contenido lo pide al arrancar: desde acá está a la vista y las pantallas propias de ingreso y
                // desbloqueo pueden ir encima (PresentadorDeSesion).
                PresentadorDeSesion.ContenidoVisible(sesion.Actual);
                return new { sesion = sesion.Actual };
            case "auth.signIn":
                return new { sesion = await sesion.IngresarAsync(ct) };
            case "auth.signInWithPassword":
            {
                // Regla 2 del login tradicional: la credencial cruza el puente UNA vez, por este método; se pasa al canje
                // y se descarta. Nunca se registra (el despachador sólo anota el nombre del método) ni se guarda.
                if (!p.TryGetProperty("usuario", out var usuario) || usuario.ValueKind != JsonValueKind.String
                    || !p.TryGetProperty("clave", out var clave) || clave.ValueKind != JsonValueKind.String)
                    throw ExcepcionDeAutenticacion.Fallida("Falta usuario o clave.");
                return new { sesion = await sesion.IngresarConClaveAsync(usuario.GetString()!, clave.GetString()!, ct) };
            }
            case "auth.signInWithCode":
            {
                // Primera entrada (puente 2.8.0; el PO, 20/12/2026): la clave nueva cruza el puente UNA vez, como en
                // auth.signInWithPassword; va al canje y se descarta. Ni el código ni la clave se registran ni se guardan.
                if (!p.TryGetProperty("codigo", out var codigo) || codigo.ValueKind != JsonValueKind.String
                    || !p.TryGetProperty("clave", out var claveNueva) || claveNueva.ValueKind != JsonValueKind.String)
                    throw ExcepcionDeAutenticacion.Fallida("Falta el código o la clave.");
                return new { sesion = await sesion.IngresarConCodigoAsync(codigo.GetString()!, claveNueva.GetString()!, ct) };
            }
            case "auth.takeSignupCode":
                // Primera entrada (puente 2.8.0): el código del enlace de alta, una vez. No se registra.
                return new { codigo = EnlaceDeAlta.Tomar() };
            case "auth.lock":
                return new { sesion = await sesion.BloquearAsync(ct) };
            case "auth.enableUnlock":
                return new { sesion = await sesion.ActivarDesbloqueoAsync(ct) };
            case "auth.unlock":
                try
                {
                    return new { sesion = await sesion.DesbloquearAsync(ct) };
                }
                catch (TelefonoSinDesbloqueoException ex)
                {
                    // Se quitó el bloqueo de pantalla: AutenticacionFallida con el motivo (la pantalla terminal la pone
                    // DesbloqueoPage, que con -p:FcDesbloqueo=Sistema está encima del contenido).
                    throw ExcepcionDeAutenticacion.Fallida(ex.Message, ex);
                }
            case "auth.signOut":
            {
                await OfrecerEnviarAntesDeCerrarAsync(ct);
                var (nueva, pendientesConservados) = await sesion.CerrarAsync(ct);
                return new { sesion = nueva, pendientesConservados };
            }
            default:
                throw new InvalidOperationException($"AtencionDeSesion no atiende «{metodo}».");
        }
    }

    /// <summary>
    /// K3 4 (el PO, 21/12/2026) — Al cerrar sesión con pendientes del dueño, ofrece «enviar ahora»: una pasada del envío
    /// antes de cerrar. Con «Cerrar igual», las filas quedan guardadas para su dueño, como siempre.
    /// </summary>
    private async Task OfrecerEnviarAntesDeCerrarAsync(CancellationToken ct)
    {
        if (servicios.GetService(typeof(UICascaron.Shell.Sync.SincronizadorDelOutbox)) is not UICascaron.Shell.Sync.SincronizadorDelOutbox sincronizador
            || servicios.GetService(typeof(UICascaron.Shell.Data.IDb)) is not UICascaron.Shell.Data.IDb db) return;
        var pendientes = (await db.ContarOutboxDeAsync(sesion.DuenoVisible, ct)).Pendientes;
        if (pendientes == 0 || Application.Current?.Windows.FirstOrDefault()?.Page is not { } pagina) return;
        var enviar = await MainThread.InvokeOnMainThreadAsync(() => pagina.DisplayAlertAsync(
            UICascaron.Core.Sync.PoliticaDelTrabajoDeFondo.TituloAntesDeCerrar,
            UICascaron.Core.Sync.PoliticaDelTrabajoDeFondo.TextoAntesDeCerrar(pendientes), "Enviar ahora", "Cerrar igual"));
        if (!enviar) return;
        try
        {
            var r = await sincronizador.PasadaAsync(ct, ignorarBackoff: true);
            Bitacora.Log($"sesión: «enviar ahora» antes de cerrar: {r.Enviadas} enviadas, quedan {r.Pendientes}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Bitacora.Error("sesión: «enviar ahora» antes de cerrar", ex);
        }
    }
}
