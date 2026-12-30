namespace UICascaron.Core.Auth;

/// <summary>
/// La sesión del usuario en el cascarón (P4). La implementa Shell/Auth/SesionDelUsuario.cs. La usan el puente
/// (auth.*), el sincronizador (qué filas salen y con qué token), el DelegatingHandler (Authorization: Bearer) y la
/// guardia de acciones.
/// </summary>
public interface ISesionDelUsuario
{
    SesionInformada Actual { get; }

    /// <summary>Cambió la sesión. El puente emite auth.changed; la guardia reevalúa las acciones.</summary>
    event Action<SesionInformada>? Cambio;

    /// <summary>
    /// Arranque en frío: SinCuenta o Bloqueada (desbloqueo activado), con Api y con Oidc. Sin cuenta, Activa; con
    /// -p:FcDesbloqueo=Sistema, Bloqueada. Con Sistema y un teléfono que no cumple la regla, TelefonoSinDesbloqueoException.
    /// </summary>
    Task IniciarAsync();

    /// <summary>El dueño para una fila NUEVA del outbox: el de la identidad presente. En modo Dispositivo, el id de instalación.</summary>
    Task<string> ObtenerDuenoAsync();

    /// <summary>
    /// P4 — El dueño cuyas filas ve la persona (conteos de outbox.status y outbox.changed). Las de otro dueño son
    /// invisibles. null = todas (modo Dispositivo, como en A3).
    /// </summary>
    string? DuenoVisible { get; }

    /// <summary>P4 — ¿Esta fila puede salir ahora? Sólo con la identidad de su dueño y sesión válida.</summary>
    bool PuedeEnviarFilaDe(string dueno);

    /// <summary>Access token vigente (renovado si hacía falta), o null si no hay sesión válida. Nunca el refresh.</summary>
    Task<string?> ObtenerAccessTokenAsync(CancellationToken ct);

    /// <summary>
    /// Corrector E03 — El access token para enviar UNA fila de <paramref name="dueno"/>: se comprueba el dueño y se
    /// obtiene el token bajo el mismo cerrojo con que cambia la identidad (ingreso, cierre). Así una fila de A nunca
    /// sale con el token de B. null = esa fila no puede salir ahora (otro dueño, sin sesión válida o sin token).
    /// </summary>
    Task<string?> ObtenerAccessTokenParaAsync(string dueno, CancellationToken ct);

    /// <summary>El servidor contestó 401 a <paramref name="tokenRechazado"/>: si sigue siendo el token de la sesión, se renueva una vez; si el emisor o la API rechazan, Revocada.</summary>
    Task InformarNoAutorizadoAsync(string tokenRechazado, CancellationToken ct);

    /// <summary>auth.signIn — OIDC code + PKCE en el navegador del sistema.</summary>
    Task<SesionInformada> IngresarAsync(CancellationToken ct);

    /// <summary>
    /// auth.signInWithPassword — ADR-0002, ingreso Api: manda usuario y clave a la API del producto y los descarta. La
    /// clave nunca se registra ni se guarda. Sin -p:FcIngreso=Api, CapacidadNoDisponible (no hay canje contra un emisor).
    /// </summary>
    Task<SesionInformada> IngresarConClaveAsync(string usuario, string clave, CancellationToken ct);

    /// <summary>
    /// La primera entrada (el PO, 20/12/2026): canjea el código de alta y fija la clave que eligió la persona, con las
    /// mismas reglas que <see cref="IngresarConClaveAsync"/> (la clave cruza una vez y no se guarda). Sólo con Api.
    /// </summary>
    Task<SesionInformada> IngresarConCodigoAsync(string codigo, string clave, CancellationToken ct) => throw ExcepcionDeAutenticacion.SinIngresoConClave();

    /// <summary>GET {api}/sesion/formas: si se muestra «Tengo un código de alta». Sin red, sí; el servidor decide al canjear.</summary>
    Task<FormasDeAlta> ConsultarFormasAsync(CancellationToken ct) => Task.FromResult(new FormasDeAlta(false, false));

    /// <summary>auth.lock — bloquea ya (Activa → Bloqueada), igual que al volver de segundo plano, con cuenta o sin ella. Con -p:FcDesbloqueo=Ninguno, CapacidadNoDisponible.</summary>
    Task<SesionInformada> BloquearAsync(CancellationToken ct);

    /// <summary>auth.enableUnlock — con -p:FcDesbloqueo=Sistema devuelve la sesión sin cambios (lo activa el cascarón); con Ninguno, CapacidadNoDisponible.</summary>
    Task<SesionInformada> ActivarDesbloqueoAsync(CancellationToken ct);

    /// <summary>auth.unlock — BiometricPrompt (huella, rostro, PIN o patrón) abre la clave de datos del cofre; con cuenta, descifra la renovación y renueva. Sin cuenta, abre la puerta (la primera vez, configura el cofre).</summary>
    Task<SesionInformada> DesbloquearAsync(CancellationToken ct);

    /// <summary>auth.signOut — borra los tokens y la renovación cifrada (el cofre sigue); devuelve cuántas filas pendientes quedaron con su dueño.</summary>
    Task<(SesionInformada Sesion, int PendientesConservados)> CerrarAsync(CancellationToken ct);

    /// <summary>La app pasó a segundo plano (Window.Stopped): se anota la hora.</summary>
    void AlPasarASegundoPlano();

    /// <summary>La app volvió (Window.Resumed): si pasaron más de ParametrosDeSesion.BloqueoTrasSegundoPlano, Bloqueada.</summary>
    void AlVolverAlFrente();
}
