using UICascaron.Core.Auth;

namespace UICascaron.Shell.Auth;

/// <summary>Desbloqueo con la seguridad del teléfono (P4). Ver DesbloqueoPage.xaml.</summary>
public partial class DesbloqueoPage : ContentPage
{
    private readonly ISesionDelUsuario _sesion;
    private bool _pedidoAlAparecer;
    private bool _confirmandoCierre;

    public DesbloqueoPage(ISesionDelUsuario sesion)
    {
        InitializeComponent();
        NombreDeLaApp.Text = AppInfo.Current.Name; // ApplicationTitle del csproj; antes del corte, «Movilidad urbana» fijo
        _sesion = sesion;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        var actual = _sesion.Actual;
        // ADR-0002, pieza A — Sin cuenta es la puerta de la app: no hay saludo ni sesión que cerrar; se dice por qué
        // está bloqueada (la primera vez, que hay que confirmar para abrirla).
        var sinCuenta = actual.Modo == ModoDeSesion.Dispositivo;
        Saludo.Text = sinCuenta ? actual.Motivo ?? "" : actual.Usuario is { Length: > 0 } usuario ? $"Hola, {usuario}." : "";
        BotonCerrar.IsVisible = !sinCuenta;
        // La primera vez que aparece, el diálogo del sistema se abre solo: es lo que la persona viene a hacer.
        if (!_pedidoAlAparecer)
        {
            _pedidoAlAparecer = true;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => AlDesbloquear(null, EventArgs.Empty));
        }
    }

    // Bloqueada no se sale con atrás.
    protected override bool OnBackButtonPressed() => true;

    private async void AlDesbloquear(object? remitente, EventArgs e)
    {
        Motivo.IsVisible = false;
        try
        {
            await _sesion.DesbloquearAsync(CancellationToken.None);
        }
        catch (TelefonoSinDesbloqueoException ex)
        {
            // ADR-0002 §2 — Se quitó el bloqueo de pantalla: la app no abre y dice el motivo.
            Bitacora.Log("desbloqueo: el teléfono ya no admite la seguridad del sistema");
            App.MostrarRaiz(App.Pantalla<Pages.EstadoTerminalPage>().Configurar(Pages.MotivoTerminal.SinDesbloqueoDelSistema, ex.Message));
        }
        catch (ExcepcionDeAutenticacion ex)
        {
            Motivo.Text = ex.Message;
            Motivo.IsVisible = true;
        }
        catch (Exception ex)
        {
            // async void: nada puede escapar de acá. Se registra sólo el tipo (sin el mensaje, que podría traer datos).
            Bitacora.Log($"desbloqueo: falló ({ex.GetType().Name})");
            Motivo.Text = "No se pudo desbloquear. Probá de nuevo.";
            Motivo.IsVisible = true;
        }
    }

    private async void AlCerrar(object? remitente, EventArgs e)
    {
        // Dos toques: el primero explica que lo pendiente se conserva (P4).
        if (!_confirmandoCierre)
        {
            _confirmandoCierre = true;
            AvisoDeCierre.IsVisible = true;
            BotonCerrar.Text = "Sí, cerrar sesión";
            return;
        }
        await _sesion.CerrarAsync(CancellationToken.None);
    }
}
