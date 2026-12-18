using UICascaron.Core.Auth;
using UICascaron.Core.Red;

namespace UICascaron.Shell.Auth;

/// <summary>
/// P4, borrador §3 «pantallas mínimas propias (arranque, login, error)» — Pone las pantallas XAML del cascarón encima del
/// contenido cuando la sesión lo pide, y las saca cuando ya no:
///
///   SinCuenta, Ingresando (Api u Oidc) → IngresoPage (Api: usuario y clave; Oidc: el navegador)
///   Bloqueada                          → DesbloqueoPage
///   Activa, Vencida, Revocada          → ninguna: se trabaja en el contenido (Vencida y Revocada muestran una banda de
///                                        reingreso en el contenido, Content/Auth/PuertaDeSesion.razor; P4 «sin red se opera»)
///
/// Sólo con -p:FcPantallasDeSesion=Cascaron. Por defecto la cara del ingreso y del desbloqueo es la puerta de sesión del
/// contenido (Content/Auth/PuertaDeSesion.razor), que pide el trabajo al cascarón por auth.session: las credenciales,
/// los tokens y el diálogo del sistema nunca pasan por el contenido.
///
/// ADR-0002, pieza A — Con -p:FcDesbloqueo=Sistema, Bloqueada pone DesbloqueoPage SIEMPRE: también sin cuenta y aunque
/// FcPantallasDeSesion sea Contenido. El contenido queda tapado (un contenido 2.0.0 no sabe que «dispositivo» se
/// bloquea) y el despachador le rechaza los datos. La decisión es <see cref="PantallasDeSesion.Buscada"/> (Core).
///
/// Sólo actúa después de que el contenido está a la vista (lo marca el primer auth.status o el aviso de listo del
/// puente): antes, el arranque todavía está decidiendo qué mostrar (P1) y cambiar la pantalla raíz descartaría estas
/// pantallas modales.
/// </summary>
public static class PresentadorDeSesion
{
    private static bool _contenidoVisible;

    /// <summary>El contenido pidió auth.status o avisó que está listo: ya está a la vista.</summary>
    public static void ContenidoVisible(SesionInformada actual)
    {
        _contenidoVisible = true;
        Actualizar(actual);
    }

    public static void Actualizar(SesionInformada sesion)
    {
        if (!_contenidoVisible) return;
        if (IPlatformApplication.Current?.Services.GetService<ConfiguracionDelCascaron>() is not { } configuracion) return;
        var buscada = PantallasDeSesion.Buscada(sesion, configuracion.PantallasDeSesionEnElCascaron, configuracion.Piezas.ConDesbloqueo);
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                await AplicarAsync(buscada);
            }
            catch (Exception ex)
            {
                Bitacora.Error("presentador de sesión", ex);
            }
        });
    }

    private static async Task AplicarAsync(PantallaDeSesion pantalla)
    {
        if (Application.Current?.Windows.FirstOrDefault()?.Page is not { } raiz) return;
        var navegacion = raiz.Navigation;
        // Cada pantalla propia va dentro de su NavigationPage (para el título): se mira la página de adentro.
        var modal = navegacion.ModalStack.LastOrDefault();
        var arriba = modal is NavigationPage envoltorio ? envoltorio.RootPage : modal;

        var buscada = pantalla switch
        {
            PantallaDeSesion.Ingreso => typeof(IngresoPage),
            PantallaDeSesion.Desbloqueo => typeof(DesbloqueoPage),
            _ => null
        };
        if (arriba?.GetType() == buscada) return;

        if (arriba is IngresoPage or DesbloqueoPage) await navegacion.PopModalAsync(animated: false);
        if (buscada is null) return;

        var servicios = IPlatformApplication.Current!.Services;
        var sesionDelUsuario = servicios.GetRequiredService<ISesionDelUsuario>();
        Page pagina = buscada == typeof(IngresoPage)
            ? new IngresoPage(sesionDelUsuario, servicios.GetRequiredService<IGuardiaDeAcciones>())
            : new DesbloqueoPage(sesionDelUsuario);
        Bitacora.Log($"sesión: pantalla propia {buscada.Name}");
        await navegacion.PushModalAsync(App.Navegacion(pagina), animated: false);
    }
}
