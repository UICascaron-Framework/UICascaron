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
        EnlaceDeAlta.Llego += AlLlegarEnlace;
        TomarEnlace();
        Refrescar();
        _ = ConsultarFormasAsync();
    }

    protected override void OnDisappearing()
    {
        _sesion.Cambio -= AlCambiar;
        _guardia.Cambio -= AlCambiarAcciones;
        EnlaceDeAlta.Llego -= AlLlegarEnlace;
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
        // Primera entrada — Con el alta abierta, sus campos reemplazan a los del ingreso con clave.
        var conAlta = conFormulario && _enAlta;

        Usuario.IsVisible = Clave.IsVisible = conFormulario && !conAlta;
        BotonIngresar.IsVisible = !conAlta;
        Usuario.IsEnabled = Clave.IsEnabled = !ingresando;
        BotonTengoCodigo.IsVisible = conFormulario && !conAlta && _codigoHabilitado;
        SeccionDeAlta.IsVisible = conAlta;
        Codigo.IsEnabled = ClaveNueva.IsEnabled = ClaveRepetida.IsEnabled = BotonVolver.IsEnabled = !ingresando;
        BotonCanjear.IsEnabled = !ingresando && evaluacion.Permitida;
        BotonIngresar.Text = conFormulario ? "Ingresar" : "Ingresar con tu cuenta";
        Explicacion.Text = ingresando
            ? conFormulario ? "Ingresando…" : "Completá el ingreso en el navegador…"
            : sesion.Motivo is { Length: > 0 } motivoDeSesion
                ? motivoDeSesion
                : conAlta
                    ? "Escribí el código que te dio el administrador y elegí tu clave."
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

    // Primera entrada (el PO, 20/12/2026) — El alta con código.
    private bool _enAlta;
    private bool _codigoHabilitado;

    /// <summary>
    /// GET /sesion/formas: el servidor decide si hay alta con código. Sin red o con un error, el botón aparece igual y
    /// el servidor decide al canjear (decisión 5 de la presidencia).
    /// </summary>
    private async Task ConsultarFormasAsync()
    {
        if (_sesion.Actual.ModoDeIngreso != ModoDeIngreso.Formulario) return;
        bool habilitado;
        try
        {
            habilitado = (await _sesion.ConsultarFormasAsync(CancellationToken.None)).Codigo;
        }
        catch (Exception ex)
        {
            Bitacora.Log($"alta: no se pudieron consultar las formas de alta ({ex.GetType().Name}); se muestra «Tengo un código de alta»");
            habilitado = true;
        }
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _codigoHabilitado = habilitado;
            Refrescar();
        });
    }

    private void AlLlegarEnlace() => MainThread.BeginInvokeOnMainThread(() =>
    {
        TomarEnlace();
        Refrescar();
    });

    /// <summary>El código del enlace del QR abre el alta con él cargado (aunque /sesion/formas todavía no respondió).</summary>
    private void TomarEnlace()
    {
        if (EnlaceDeAlta.Tomar() is not { } codigo) return;
        _enAlta = true;
        _error = null;
        Codigo.Text = codigo;
        ClaveNueva.Focus();
    }

    private void AlTenerCodigo(object? remitente, EventArgs e)
    {
        _enAlta = true;
        _error = null;
        Refrescar();
        Codigo.Focus();
    }

    private void AlVolver(object? remitente, EventArgs e)
    {
        _enAlta = false;
        _error = null;
        ClaveNueva.Text = ClaveRepetida.Text = "";
        Refrescar();
    }

    /// <summary>Pegar «abcd efgh jkmn» o «ABCD-EFGH-JKMN» deja la forma canónica (ignora mayúsculas, guiones y espacios; O→0, I y L→1).</summary>
    private void AlCambiarCodigo(object? remitente, TextChangedEventArgs e)
    {
        if (CodigoDeAlta.Normalizar(e.NewTextValue) is { } canonico && canonico != e.NewTextValue)
            Codigo.Text = canonico;
    }

    private void AlCompletarCodigo(object? remitente, EventArgs e) => ClaveNueva.Focus();

    private void AlCompletarClaveNueva(object? remitente, EventArgs e) => ClaveRepetida.Focus();

    private async void AlCanjear(object? remitente, EventArgs e)
    {
        if (!BotonCanjear.IsEnabled) return;
        _error = null;
        var clave = ClaveNueva.Text ?? "";
        var repetida = ClaveRepetida.Text ?? "";
        ClaveNueva.Text = ClaveRepetida.Text = "";
        if (clave != repetida)
        {
            _error = "Las dos claves no coinciden: escribilas de nuevo.";
            Refrescar();
            ClaveNueva.Focus();
            return;
        }
        try
        {
            await _sesion.IngresarConCodigoAsync(Codigo.Text ?? "", clave, CancellationToken.None);
        }
        catch (ExcepcionDeAutenticacion ex)
        {
            _error = ex.Message;
        }
        Refrescar();
    }
}
