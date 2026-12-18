using UICascaron.Core.Auth;
using UICascaron.Core.Red;

namespace UICascaron.Shell.Auth;

/// <summary>Ingreso con la cuenta (P4). Ver IngresoPage.xaml.</summary>
public partial class IngresoPage : ContentPage
{
    private readonly ISesionDelUsuario _sesion;
    private readonly IGuardiaDeAcciones _guardia;
    private string? _error;

    public IngresoPage(ISesionDelUsuario sesion, IGuardiaDeAcciones guardia)
    {
        InitializeComponent();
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
