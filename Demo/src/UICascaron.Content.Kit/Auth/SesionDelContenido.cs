using System.Text.Json;
using UICascaron.Content.Bridge;
using UICascaron.Core.Auth;
using UICascaron.Core.Contracts;

namespace UICascaron.Content.Auth;

/// <summary>
/// Lo que el contenido sabe de la sesión (P4): modo, estado, usuario y en qué está el desbloqueo local. Viene de
/// auth.status y de auth.changed; nunca incluye tokens (P3). La usa PuertaDeSesion.razor para decidir si muestra la
/// página, el ingreso con cuenta o el desbloqueo.
///
/// El desbloqueo con la seguridad del teléfono lo decide el cascarón al compilarse (ADR-0002, pieza A): con
/// «Sistema» lo activa él solo en el primer arranque, con cuenta o sin ella, y el contenido no ofrece nada; sin la
/// pieza, el desbloqueo queda «noDisponible». «Bloqueada» puede llegar también en modo Dispositivo (sin cuenta).
///
/// Con un cascarón que no trae «auth.session» (capacidad opcional), la sesión queda en null y la puerta deja pasar:
/// es la sesión por dispositivo de A1–A3. El contenido no decide nada de la sesión: pide (auth.*) y muestra.
/// </summary>
public sealed class SesionDelContenido : IDisposable
{
    private readonly BridgeSession _sesion;
    private Task? _inicio;

    public SesionDelContenido(BridgeSession sesion, BridgeClient puente)
    {
        _sesion = sesion;
        Puente = puente;
        _sesion.EventoRecibido += AlRecibirEvento;
    }

    public BridgeClient Puente { get; }

    /// <summary>null mientras no se sepa, o si el cascarón no trae «auth.session».</summary>
    public SesionInformada? Sesion { get; private set; }

    /// <summary>
    /// Login tradicional (D) — Terminó la lectura inicial (haya o no «auth.session»). Hasta entonces la puerta no monta
    /// la página: así ninguna página toca documentos antes de saber si hay sesión.
    /// </summary>
    public bool Conocida { get; private set; }

    /// <summary>auth.status falló con la capacidad presente: la puerta ofrece reintentar y no deja pasar.</summary>
    public string? FallaDeLectura { get; private set; }

    /// <summary>
    /// Formulario propio (usuario y clave, auth.signInWithPassword) o navegador del sistema (auth.signIn). Con
    /// «auth.session» 2.0.0 el modo de ingreso sale del modo de la sesión: Api es formulario y Oidc es navegador. Un
    /// cascarón anterior lo informa en ModoDeIngreso; sin el campo es navegador, porque ese cascarón no tiene
    /// auth.signInWithPassword.
    /// </summary>
    public bool UsaFormulario =>
        Sesion?.Modo == ModoDeSesion.Api || Sesion?.ModoDeIngreso == ModoDeIngreso.Formulario;

    /// <summary>
    /// auth.lock llegó con «auth.session» 1.1.0 (puente 1.2): un cascarón 1.1 no lo tiene y el botón «Bloquear» no
    /// se muestra (fallaría con método no encontrado). La puerta «Desbloquear» sin cuenta no mira versiones: la decide
    /// el estado que informa el cascarón, y uno anterior a «auth.session» 2.1.0 nunca informa Dispositivo bloqueada.
    /// </summary>
    public bool PuedeBloquear =>
        _sesion.Handshake?.Catalogo.FirstOrDefault(e => e.Id == "auth.session") is { } entrada
        && entrada.Version.CompareTo(AuthLockDesde) >= 0;

    private static readonly VersionSemantica AuthLockDesde = VersionSemantica.Parse("1.1.0");

    /// <summary>Lo que salió mal en la última acción de sesión (cancelada, fallida), para mostrarlo.</summary>
    public string? Error { get; private set; }

    /// <summary>Después de cerrar sesión: cuántas filas pendientes quedaron con su dueño (P4).</summary>
    public int? PendientesConservados { get; private set; }

    /// <summary>
    /// La persona cerró («Entendido») el aviso de por qué el desbloqueo no está disponible: no se vuelve a mostrar en
    /// este arranque.
    /// </summary>
    public bool AvisoDeDesbloqueoCerrado { get; private set; }

    /// <summary>Hay una llamada auth.* en curso (los botones se deshabilitan).</summary>
    public bool Ocupada { get; private set; }

    public event Action? Cambio;

    /// <summary>Pide auth.status una vez por arranque del contenido; después todo llega por auth.changed.</summary>
    public Task IniciarAsync() => _inicio ??= LeerAsync();

    private async Task LeerAsync()
    {
        await _sesion.IniciarAsync();
        if (_sesion.Estado == EstadoDelPuente.Listo && _sesion.Capacidad("auth.session").Disponible)
        {
            try
            {
                Sesion = await Puente.AuthStatusAsync();
                FallaDeLectura = null;
            }
            catch (BridgeException excepcion)
            {
                Console.WriteLine("sesión: no se pudo leer el estado: " + excepcion.Message);
                FallaDeLectura = excepcion.Message;
            }
        }
        Conocida = true;
        await TomarCodigoDeAltaAsync();
        Avisar();
    }

    /// <summary>
    /// Primera entrada (puente 2.8.0) — El código del enlace de alta que trajo el cascarón, hasta que la puerta lo carga
    /// en el alta (<see cref="SacarCodigoDeAlta"/>). Se pide al terminar la lectura inicial (el enlace pudo abrir la app
    /// antes de que el contenido existiera) y con cada auth.signupLink (la app ya abierta).
    /// </summary>
    public string? CodigoDeAlta { get; private set; }

    /// <summary>El código del enlace de alta, una vez: la puerta lo saca y abre el alta con él cargado.</summary>
    public string? SacarCodigoDeAlta()
    {
        var codigo = CodigoDeAlta;
        CodigoDeAlta = null;
        return codigo;
    }

    private async Task TomarCodigoDeAltaAsync()
    {
        if (_sesion.Estado != EstadoDelPuente.Listo || !_sesion.Capacidad("auth.session").Disponible) return;
        try
        {
            if (await Puente.AuthTakeSignupCodeAsync() is { Length: > 0 } codigo) CodigoDeAlta = codigo;
        }
        catch (BridgeException excepcion)
        {
            // Un cascarón anterior a 2.8.0 no tiene el método: no hay enlace de alta que tomar.
            Console.WriteLine("sesión: no se pudo tomar el código de alta: " + excepcion.Code);
        }
    }

    /// <summary>«Reintentar» de la puerta cuando auth.status falló.</summary>
    public Task ReintentarAsync()
    {
        FallaDeLectura = null;
        Conocida = false;
        Avisar();
        return _inicio = LeerAsync();
    }

    public Task IngresarAsync() => EjecutarAsync(Puente.AuthSignInAsync);

    /// <summary>Login tradicional: usuario y clave al cascarón (auth.signInWithPassword). La clave no se guarda acá.</summary>
    public Task IngresarConClaveAsync(string usuario, string clave) =>
        EjecutarAsync(() => Puente.AuthSignInWithPasswordAsync(usuario, clave));

    /// <summary>Primera entrada: el código de alta y la clave nueva al cascarón (auth.signInWithCode). La clave no se guarda acá.</summary>
    public Task IngresarConCodigoAsync(string codigo, string clave) =>
        EjecutarAsync(() => Puente.AuthSignInWithCodeAsync(codigo, clave));

    /// <summary>
    /// El botón «Bloquear» (auth.lock). La puerta sólo lo muestra con el desbloqueo activado: la activación es del
    /// cascarón (pieza A en «Sistema»), el contenido no la pide.
    /// </summary>
    public Task BloquearAsync() => EjecutarAsync(Puente.AuthLockAsync);

    /// <summary>«Desbloquear» (auth.unlock): el diálogo es del sistema. Vale con cuenta y sin ella.</summary>
    public Task DesbloquearAsync() => EjecutarAsync(Puente.AuthUnlockAsync);

    /// <summary>«Entendido» en el aviso de por qué el desbloqueo no está disponible.</summary>
    public void CerrarAvisoDeDesbloqueo()
    {
        AvisoDeDesbloqueoCerrado = true;
        Avisar();
    }

    public Task CerrarAsync() => EjecutarAsync(async () =>
    {
        var (sesion, pendientes) = await Puente.AuthSignOutAsync();
        PendientesConservados = pendientes;
        return sesion;
    });

    private async Task EjecutarAsync(Func<Task<SesionInformada>> accion)
    {
        Error = null;
        Ocupada = true;
        Avisar();
        try
        {
            Sesion = await accion();
        }
        catch (BridgeException excepcion)
        {
            // CapacidadNoDisponible (-32002, p. ej. usuario y clave en una app que no ingresa así), AccionBloqueada
            // (-32005, también la app bloqueada), AutenticacionCancelada (-32006) o AutenticacionFallida (-32007: credenciales rechazadas o
            // demasiados intentos): el mensaje del cascarón es para la persona.
            Error = excepcion.Mensaje;
        }
        finally
        {
            Ocupada = false;
        }
        Avisar();
    }

    private void AlRecibirEvento(string metodo, JsonElement parametros)
    {
        if (metodo == "auth.signupLink")
        {
            _ = TomarYAvisarAsync();
            return;
        }
        if (metodo != "auth.changed") return;
        Sesion = parametros.GetProperty("sesion").Deserialize<SesionInformada>(JsonDelContrato.Opciones);
        if (Sesion is not null) FallaDeLectura = null;
        if (Sesion?.Estado == EstadoDeSesion.Activa) PendientesConservados = null;
        // P4 — El dueño visible cambió (otra cuenta, o ninguna): el conteo «Por enviar» se vuelve a pedir.
        _ = _sesion.RefrescarAsync();
        Avisar();
    }

    private async Task TomarYAvisarAsync()
    {
        await TomarCodigoDeAltaAsync();
        Avisar();
    }

    private void Avisar() => Cambio?.Invoke();

    public void Dispose() => _sesion.EventoRecibido -= AlRecibirEvento;
}
