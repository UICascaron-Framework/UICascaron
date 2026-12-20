using UICascaron.Core.Auth;
using UICascaron.Core.Red;

namespace UICascaron.Shell.Auth;

/// <summary>Ingreso con la cuenta (P4). Ver IngresoPage.xaml.</summary>
public partial class IngresoPage : ContentPage
{
    private readonly ISesionDelUsuario _sesion;
    private readonly IGuardiaDeAcciones _guardia;
    private string? _error;

    /// <summary>
    /// El alto del pie fijo de abajo (la barra de navegación del sistema o la franja de sugerencias del teclado), en
    /// unidades independientes del dispositivo. El relleno inferior lo suma para que «Ingresar» nunca quede debajo.
    /// </summary>
    public const double AltoDelPie = 72;

    /// <summary>El relleno del formulario: 24 de cada lado y, abajo, 24 más el alto del pie.</summary>
    public static readonly Thickness Relleno = new(24, 24, 24, 24 + AltoDelPie);

    public IngresoPage(ISesionDelUsuario sesion, IGuardiaDeAcciones guardia)
    {
        InitializeComponent();
        Usuario.HandlerChanged += (_, _) => ApagarAutocompletado(Usuario);
        NombreDeLaApp.Text = AppInfo.Current.Name; // ApplicationTitle del csproj; antes del corte, «Movilidad urbana» fijo
        _sesion = sesion;
        _guardia = guardia;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _sesion.Cambio += AlCambiar;
        _guardia.Cambio += AlCambiarAcciones;
        Refrescar();
    }

    protected override void OnDisappearing()
    {
        _sesion.Cambio -= AlCambiar;
        _guardia.Cambio -= AlCambiarAcciones;
        base.OnDisappearing();
    }

    /// <summary>
    /// El campo Usuario queda fuera del autocompletado del sistema: View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS
    /// («the view is not important for autofill, and its children (if any) will not be traversed»), y sin sugerencias
    /// del teclado. Así el teclado no ofrece cuentas guardadas que, elegidas, mandan otra credencial a la API.
    /// </summary>
    private static void ApagarAutocompletado(Entry campo)
    {
#if ANDROID
        if (campo.Handler?.PlatformView is not Android.Widget.EditText editor) return;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            editor.ImportantForAutofill = Android.Views.ImportantForAutofill.NoExcludeDescendants;
        editor.InputType |= Android.Text.InputTypes.TextFlagNoSuggestions;
#endif
    }

    // Sin cuenta no hay adónde volver: atrás no cierra esta pantalla.
    protected override bool OnBackButtonPressed() => true;

    private void AlCambiar(SesionInformada _) => MainThread.BeginInvokeOnMainThread(Refrescar);

    private void AlCambiarAcciones(IReadOnlyList<EvaluacionDeAccion> _) => MainThread.BeginInvokeOnMainThread(Refrescar);

    private void Refrescar()
    {
        var sesion = _sesion.Actual;
        var ingresando = sesion.Estado == EstadoDeSesion.Ingresando;
        var evaluacion = _guardia.Evaluar(AccionesDelFramework.Ingresar);
        // ADR-0002 — Con Api, el formulario propio; con Oidc, el navegador del sistema.
        var conFormulario = sesion.ModoDeIngreso == ModoDeIngreso.Formulario;

        Usuario.IsVisible = Clave.IsVisible = conFormulario;
        Usuario.IsEnabled = Clave.IsEnabled = !ingresando;
        BotonIngresar.Text = conFormulario ? "Ingresar" : "Ingresar con tu cuenta";
        Explicacion.Text = ingresando
            ? conFormulario ? "Ingresando…" : "Completá el ingreso en el navegador…"
            : sesion.Motivo is { Length: > 0 } motivoDeSesion
                ? motivoDeSesion
                : conFormulario
                    ? "Ingresá con tu usuario y tu clave."
                    : "Ingresá con tu cuenta. Se abre el navegador del teléfono; al terminar, volvés acá.";
        BotonIngresar.IsEnabled = !ingresando && evaluacion.Permitida;
        Ocupado.IsVisible = Ocupado.IsRunning = ingresando;

        // Borrador §7 «botón deshabilitado + motivo»; si el último intento falló, por qué.
        var motivo = !evaluacion.Permitida && !ingresando ? evaluacion.Motivo : _error;
        Motivo.Text = motivo;
        Motivo.IsVisible = !string.IsNullOrEmpty(motivo);
    }

    private async void AlIngresar(object? remitente, EventArgs e)
    {
        _error = null;
        try
        {
            if (_sesion.Actual.ModoDeIngreso == ModoDeIngreso.Formulario)
            {
                // La clave cruza una sola vez hacia la sesión y no queda en el campo (ADR-0002).
                var clave = Clave.Text ?? "";
                Clave.Text = "";
                await _sesion.IngresarConClaveAsync(Usuario.Text ?? "", clave, CancellationToken.None);
            }
            else
            {
                await _sesion.IngresarAsync(CancellationToken.None);
            }
        }
        catch (ExcepcionDeAutenticacion ex)
        {
            _error = ex.Message;
        }
        Refrescar();
    }
}
