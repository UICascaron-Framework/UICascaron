using UICascaron.Core.Configuracion;
#if ANDROID
using Microsoft.Maui.Platform;
#endif

namespace UICascaron.Shell.Estilo;

/// <summary>
/// El PO, 20/12/2026 (pregunta 5) — «El tema es del usuario, por accesibilidad»: el valor resuelto de ui.tema
/// (sistema, claro u oscuro) rige las pantallas nativas con <see cref="Application.UserAppTheme"/> (los recursos usan
/// AppThemeBinding con los pares …Oscuro de Tokens.xaml) y las barras del sistema. Se guarda en Preferences para
/// pintar la primera pantalla del próximo arranque con el tema elegido, antes de que cargue la configuración.
/// </summary>
public static class TemaDelCascaron
{
    public const string Clave = "ui.tema";
    private const string Guardado = "uicascaron.tema";
    private static bool _escuchaAlSistema;

    /// <summary>El tema del arranque anterior (o «sistema»).</summary>
    public static string Leer() => Preferences.Default.Get(Guardado, "sistema");

    /// <summary>«claro» u «oscuro» tal cual; cualquier otra cosa es «sistema».</summary>
    public static string Resolver(ServicioDeConfiguracion? servicio) =>
        servicio?.Obtener([Clave]).Ajustes.SingleOrDefault() is { Valor.ValueKind: System.Text.Json.JsonValueKind.String } a
            && a.Valor.GetString() is "claro" or "oscuro" ? a.Valor.GetString()! : "sistema";

    public static AppTheme ComoAppTheme(string valor) => valor switch
    {
        "claro" => AppTheme.Light,
        "oscuro" => AppTheme.Dark,
        _ => AppTheme.Unspecified,   // sigue al sistema, también si cambia en vivo
    };

    /// <summary>Aplica el tema (en el hilo de la interfaz) y lo guarda para el próximo arranque.</summary>
    public static void Aplicar(string valor)
    {
        Preferences.Default.Set(Guardado, valor);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Application.Current is not { } app) return;
            app.UserAppTheme = ComoAppTheme(valor);
            if (!_escuchaAlSistema)
            {
                _escuchaAlSistema = true;
                app.RequestedThemeChanged += (_, _) => PintarBarras();
            }
            PintarBarras();
        });
    }

    /// <summary>La barra de estado y la de navegación (Android) con los mismos tokens que la barra de la app.</summary>
    public static void PintarBarras()
    {
#if ANDROID
        if (Application.Current is not { } app || Platform.CurrentActivity?.Window is not { } ventana) return;
        var oscuro = app.RequestedTheme == AppTheme.Dark;
        var estado = Tokens.ColorPorClave(oscuro ? "SurfaceOscuro" : "PrimarioDeep");   // clave exacta: Color() ya suma «Oscuro»
        var navegacion = Tokens.ColorPorClave(oscuro ? "BgOscuro" : "Bg");
#pragma warning disable CA1422, CS0618 // En Android 15 de borde a borde los colores no rigen; los íconos sí.
        ventana.SetStatusBarColor(estado.ToPlatform());
        ventana.SetNavigationBarColor(navegacion.ToPlatform());
#pragma warning restore CA1422, CS0618
        if (AndroidX.Core.View.WindowCompat.GetInsetsController(ventana, ventana.DecorView) is not { } controlador) return;
        controlador.AppearanceLightStatusBars = false;            // íconos claros: los dos fondos son oscuros
        controlador.AppearanceLightNavigationBars = !oscuro;      // íconos oscuros sobre el fondo claro
#endif
    }
}
