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
        // Los tokens son sólo de tema claro: con el sistema en oscuro, el fondo de las páginas sería oscuro y los textos no
        // llegarían a su contraste. Se fija el claro hasta que exista el oscuro (iOS: UIUserInterfaceStyle en Info.plist).
        if (!Resources.MergedDictionaries.OfType<Estilo.Tokens>().Any()) Resources.MergedDictionaries.Add(new Estilo.Tokens());
        // ADR-0003 — Los estilos de las pantallas propias, después de los tokens: sus StaticResource los buscan acá.
        if (!Resources.MergedDictionaries.OfType<Estilo.Componentes>().Any()) Resources.MergedDictionaries.Add(new Estilo.Componentes());
        UserAppTheme = AppTheme.Light;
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
    internal static NavigationPage Navegacion(Page raiz) => OperatingSystem.IsIOS()
        ? new(raiz)
        : new(raiz) { BarBackgroundColor = Estilo.Tokens.Color("Primario"), BarTextColor = Estilo.Tokens.Color("OnColor") };

    /// <summary>Una pantalla nueva, creada por el contenedor de servicios.</summary>
    public static T Pantalla<T>() where T : Page =>
        IPlatformApplication.Current!.Services.GetRequiredService<T>();
}
