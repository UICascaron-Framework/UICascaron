using UICascaron.Core.Auth;
using UICascaron.Core.Red;
using UICascaron.Core.Update;
using UICascaron.Shell.Actualizacion;
using UICascaron.Shell.Auth;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Pages;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell;

/// <summary>
/// La aplicación del cascarón. Arranca siempre por su pantalla XAML de arranque (P1): nunca abre el contenido sin que
/// el actualizador haya decidido antes qué versión mostrar.
/// </summary>
public sealed class App(IServiceProvider servicios) : Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        // T1-12 — Los tokens (Estilo/Tokens.xaml) antes de la primera pantalla: las páginas los usan con StaticResource.
        // El PO, 20/12/2026 (pregunta 5) — El tema es del usuario: el del arranque anterior antes de la primera pantalla
        // (sin destello); ConfiguracionDelEquipo lo vuelve a aplicar con el valor resuelto de ui.tema cuando carga y cambia.
        if (!Resources.MergedDictionaries.OfType<Estilo.Tokens>().Any()) Resources.MergedDictionaries.Add(new Estilo.Tokens());
        // ADR-0003 — Los estilos de las pantallas propias, después de los tokens: sus StaticResource los buscan acá.
        if (!Resources.MergedDictionaries.OfType<Estilo.Componentes>().Any()) Resources.MergedDictionaries.Add(new Estilo.Componentes());
        UserAppTheme = Estilo.TemaDelCascaron.ComoAppTheme(Estilo.TemaDelCascaron.Leer());
#if ANDROID
        // El teclado en pantalla achica la ventana en lugar de desplazarla (MAUI usa Pan si no se dice otra cosa): con
        // Pan, el WebView conservaba su alto y el teclado tapaba los campos de abajo y el botón del formulario, sin forma de
        // llegar a ellos. Con Resize, el contenido se reacomoda arriba del teclado y js/teclado.js oculta las pestañas.
        Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.Application.UseWindowSoftInputModeAdjust(
            this.On<Microsoft.Maui.Controls.PlatformConfiguration.Android>(),
            Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.WindowSoftInputModeAdjust.Resize);
#endif
        var ventana = new Window(Navegacion(servicios.GetRequiredService<ArranquePage>()));

        // Captura de fallas — Si la app registró un IPuertoDeReporte, una pasada de la cola al abrir. Sin puerto (el
        // framework no trae ninguno), las fallas quedan pendientes en la cola local.
        _ = Fallas.ReportarSiHayPuertoAsync(servicios);

        // P2 — Volver desde segundo plano: consulta en segundo plano (el actualizador la omite si no pasaron 15
        // minutos desde la última exitosa) y una pasada del outbox. MAUI llama a Resumed sólo al volver, no al abrir.
        // Folio 038, P4 — Pasar a segundo plano anota la hora; volver después de X minutos bloquea la entrada local.
        // ADR-0002, pieza A — Con el desbloqueo activado, la cubierta del cascarón tapa el contenido ya al salir; al volver,
        // PresentadorDeSesion.AlVolver la saca o pone DesbloqueoPage (después de AlVolverAlFrente, que decide si bloquea).
        ventana.Stopped += (_, _) =>
        {
            var sesion = servicios.GetRequiredService<ISesionDelUsuario>();
            sesion.AlPasarASegundoPlano();
            PresentadorDeSesion.AlPasarASegundoPlano(sesion.Actual);
        };

        ventana.Resumed += (_, _) =>
        {
            Bitacora.Log("app: reanudada");
            var sesion = servicios.GetRequiredService<ISesionDelUsuario>();
            sesion.AlVolverAlFrente();
            PresentadorDeSesion.AlVolver(sesion.Actual);
            servicios.GetRequiredService<IMonitorDeRed>().Reevaluar();   // borrador §6 — chequeo de salud al volver
            if (servicios.GetRequiredService<ContenidoActivo>().Version is not null)
                servicios.GetRequiredService<ConsultasDelCanal>().ConsultarEnSegundoPlano(DisparadorDeConsulta.Reanudacion);
            servicios.GetRequiredService<SincronizadorDelOutbox>().Despertar();
            _ = servicios.GetRequiredService<UICascaron.Shell.Configuracion.ConfiguracionDelEquipo>().PuntoSeguroAsync("frente");   // K2-2
        };
        return ventana;
    }

    /// <summary>Reemplaza la pantalla raíz (el arranque decide a cuál ir y no se vuelve atrás).</summary>
    public static void MostrarRaiz(Page pagina)
    {
        if (Current?.Windows.FirstOrDefault() is { } ventana)
            ventana.Page = Navegacion(pagina);
    }

    // Texto blanco en la barra: el color de fondo por defecto de MAUI es oscuro y el título no se leía. En iOS la barra es clara (la del sistema): se deja el color del sistema.
    // El PO, 20/12/2026 (pregunta 5) — En el oscuro, la barra es superficie con texto de tinta (par ink sobre surface medido).
    internal static NavigationPage Navegacion(Page raiz)
    {
        var navegacion = new NavigationPage(raiz);
        if (OperatingSystem.IsIOS()) return navegacion;
        navegacion.SetAppThemeColor(NavigationPage.BarBackgroundColorProperty, Estilo.Tokens.ColorPorClave("Primario"), Estilo.Tokens.ColorPorClave("SurfaceOscuro"));
        navegacion.SetAppThemeColor(NavigationPage.BarTextColorProperty, Estilo.Tokens.ColorPorClave("OnColor"), Estilo.Tokens.ColorPorClave("InkOscuro"));
        return navegacion;
    }

    /// <summary>Una pantalla nueva, creada por el contenedor de servicios.</summary>
    public static T Pantalla<T>() where T : Page =>
        IPlatformApplication.Current!.Services.GetRequiredService<T>();
}
