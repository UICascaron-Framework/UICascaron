using UICascaron.Core.Auth;

namespace UICascaron.Core.Sync;

/// <summary>
/// ADR-0004, K2-6 — El ajuste del envío con la app cerrada (<c>sync.segundoPlano</c>), una clave administrada del
/// esquema de la app (ADR-0005). Configurable por el administrador, por app (el PO, 21/12/2026, K3 1).
/// </summary>
public enum SegundoPlano
{
    /// <summary>Sin trabajo de fondo: lo pendiente sale con la app abierta. Valor por defecto de la demo.</summary>
    Apagado,

    /// <summary>El trabajo corre con cualquier red.</summary>
    Cualquiera,

    /// <summary>El trabajo corre sólo con una red no medida (wifi).</summary>
    Wifi
}

/// <summary>Puente 2.9.0 — Qué hace el trabajo de fondo con las filas de un dueño: <c>envia</c>, <c>avisa</c> o <c>apagado</c>.</summary>
public enum DecisionDeFondo { Envia, Avisa, Apagado }

/// <summary>
/// ADR-0004, K2-6 — Las decisiones del trabajo de fondo, como funciones puras. Shell/Sync/TrabajoDeFondo.cs las
/// aplica; el registro en el sistema es de cada plataforma (Android: JobScheduler).
/// </summary>
public static class PoliticaDelTrabajoDeFondo
{
    /// <summary>La clave administrada del esquema (ajustes.demo.json).</summary>
    public const string Clave = "sync.segundoPlano";

    /// <summary>Un texto que no es una de las opciones cuenta como apagado: el trabajo nunca corre por un error.</summary>
    public static SegundoPlano Leer(string? texto) => texto switch
    {
        "cualquiera" => SegundoPlano.Cualquiera,
        "wifi" => SegundoPlano.Wifi,
        _ => SegundoPlano.Apagado
    };

    public static string Texto(SegundoPlano ajuste) => ajuste switch
    {
        SegundoPlano.Cualquiera => "cualquiera",
        SegundoPlano.Wifi => "wifi",
        _ => "apagado"
    };

    public static string Texto(DecisionDeFondo decision) => decision switch
    {
        DecisionDeFondo.Envia => "envia",
        DecisionDeFondo.Avisa => "avisa",
        _ => "apagado"
    };

    /// <summary>
    /// K3 1 (el PO, 21/12/2026) y K2-6 — Con el ajuste apagado el trabajo no envía, pero avisa: el aviso «hay N
    /// pendientes: abrí la app» queda para cuando la pieza está apagada, la credencial se revocó o la sesión venció.
    /// Encendido: en <c>Dispositivo</c> envía, porque no necesita token; con cuenta envía sólo con la credencial propia
    /// del teléfono, porque el token de la persona no se abre sin pantalla (ADR-0002). Sin credencial (no emitida,
    /// revocada o vencida), avisa. <see cref="DecisionDeFondo.Apagado"/> queda en el contrato del puente y ya no sale de acá.
    /// </summary>
    public static DecisionDeFondo Decidir(ModoDeSesion modo, SegundoPlano ajuste, bool hayCredencial) =>
        ajuste != SegundoPlano.Apagado && (modo == ModoDeSesion.Dispositivo || hayCredencial) ? DecisionDeFondo.Envia
        : DecisionDeFondo.Avisa;

    /// <summary>
    /// D1 y K2-6 — El trabajo sigue programado mientras haya filas pendientes, con el ajuste encendido o apagado: apagado,
    /// corre sólo para avisar.
    /// </summary>
    public static bool DebeProgramarse(SegundoPlano ajuste, int pendientes) => pendientes > 0;

    /// <summary>
    /// El PO, 21/12/2026, K3 1 — Un 401 o un 403 a la credencial del teléfono quiere decir que se revocó o venció: se
    /// olvida y la fila queda pendiente, sin contar un intento ni ir a carta muerta (K2-7); el trabajo avisa.
    /// </summary>
    public static bool CredencialRechazada(int? codigo) => codigo is 401 or 403;

    /// <summary>D1 — Con <c>wifi</c>, la condición del sistema es una red no medida; con <c>cualquiera</c>, cualquier red.</summary>
    public static bool SoloRedNoMedida(SegundoPlano ajuste) => ajuste == SegundoPlano.Wifi;

    /// <summary>D4 — El motivo antes del diálogo del sistema (notifications.request), como el de la cámara.</summary>
    public const string TituloDelMotivo = "Permiso para avisos";

    public const string Motivo =
        "La app te avisa sólo cuando quedan envíos pendientes que no pudo mandar sola, para que la abras y salgan.";

    /// <summary>Regla 6 — La marca de Diagnóstico y de la app cuando el sistema no deja publicar avisos.</summary>
    public const string SinAvisos = "sin avisos";

    /// <summary>La marca del ingreso cuando no hay cuenta (modo Dispositivo): el permiso se pide una vez por instalación.</summary>
    public const string IngresoSinCuenta = "instalacion";

    /// <summary>La marca del ingreso vigente: la que la sesión guarda en cada ingreso con cuenta; sin ella, la instalación.</summary>
    public static string MarcaDelIngreso(string? guardada) => string.IsNullOrEmpty(guardada) ? IngresoSinCuenta : guardada;

    /// <summary>
    /// D4 — El permiso de avisos se pide por el estado, no por el cambio del ajuste: con <c>sync.segundoPlano</c>
    /// encendido, sin permiso y con una pantalla al frente (el motivo y el diálogo la necesitan). Vale también cuando
    /// el ajuste ya viene encendido al arrancar o al ingresar, donde el ajuste no cambia y el aviso de
    /// <see cref="UICascaron.Core.Auth.CredencialDelTelefono.HayQueRevisarlaAlCambiarElAjuste"/> no salta.
    /// Cuántas veces: una por ingreso con cuenta, o una por instalación sin cuenta (<paramref name="pedidoEn"/> es la
    /// marca del ingreso en que se pidió, guardada). Después de «Ahora no» no se vuelve a pedir solo hasta el próximo
    /// ingreso. Nunca cuando el sistema ya lo bloqueó (<paramref name="bloqueadas"/>): se pidió antes y el sistema ya no
    /// muestra el diálogo. El contenido igual puede pedirlo con notifications.request.
    /// </summary>
    public static bool HayQuePedirElPermisoDeAvisos(SegundoPlano ajuste, bool permitidas, bool bloqueadas, string? pedidoEn, string ingreso, bool hayPantalla) =>
        ajuste != SegundoPlano.Apagado && !permitidas && !bloqueadas && hayPantalla && !string.Equals(pedidoEn, ingreso, StringComparison.Ordinal);

    /// <summary>K3 4 (el PO, 21/12/2026) — El diálogo al cerrar sesión con pendientes, que ofrece «enviar ahora».</summary>
    public const string TituloAntesDeCerrar = "Quedan envíos pendientes";
    public static string TextoAntesDeCerrar(int pendientes) =>
        (pendientes == 1 ? "Queda 1 envío pendiente." : $"Quedan {pendientes} envíos pendientes.")
        + " Podés enviarlos ahora o cerrar igual: quedan guardados y salen cuando vuelvas a entrar.";

    /// <summary>El aviso del trabajo de fondo cuando no puede enviar (Q8: el mismo de la sesión vencida).</summary>
    public static string TextoDelAviso(int pendientes) =>
        pendientes == 1 ? "Hay 1 pendiente: abrí la app" : $"Hay {pendientes} pendientes: abrí la app";
}
