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

/// <summary>Puente 2.7.0 — Qué hace el trabajo de fondo con las filas de un dueño: <c>envia</c>, <c>avisa</c> o <c>apagado</c>.</summary>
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
    /// K3 1 (el PO, 21/12/2026) — Con el ajuste apagado no hay trabajo de fondo. Encendido: en <c>Dispositivo</c> envía,
    /// porque no necesita token; con cuenta envía sólo con la credencial propia del teléfono, porque el token de la
    /// persona no se abre sin pantalla (ADR-0002). Sin credencial (no emitida, revocada o vencida), avisa.
    /// </summary>
    public static DecisionDeFondo Decidir(ModoDeSesion modo, SegundoPlano ajuste, bool hayCredencial) =>
        ajuste == SegundoPlano.Apagado ? DecisionDeFondo.Apagado
        : modo == ModoDeSesion.Dispositivo || hayCredencial ? DecisionDeFondo.Envia
        : DecisionDeFondo.Avisa;

    /// <summary>D1 — El trabajo se programa mientras haya filas pendientes y el ajuste no esté apagado.</summary>
    public static bool DebeProgramarse(SegundoPlano ajuste, int pendientes) =>
        ajuste != SegundoPlano.Apagado && pendientes > 0;

    /// <summary>D1 — Con <c>wifi</c>, la condición del sistema es una red no medida; con <c>cualquiera</c>, cualquier red.</summary>
    public static bool SoloRedNoMedida(SegundoPlano ajuste) => ajuste == SegundoPlano.Wifi;

    /// <summary>D4 — El motivo antes del diálogo del sistema (notifications.request), como el de la cámara.</summary>
    public const string TituloDelMotivo = "Permiso para avisos";

    public const string Motivo =
        "La app te avisa sólo cuando quedan envíos pendientes que no pudo mandar sola, para que la abras y salgan.";

    /// <summary>Regla 6 — La marca de Diagnóstico y de la app cuando el sistema no deja publicar avisos.</summary>
    public const string SinAvisos = "sin avisos";

    /// <summary>El aviso del trabajo de fondo cuando no puede enviar (Q8: el mismo de la sesión vencida).</summary>
    public static string TextoDelAviso(int pendientes) =>
        pendientes == 1 ? "Hay 1 pendiente: abrí la app" : $"Hay {pendientes} pendientes: abrí la app";
}
