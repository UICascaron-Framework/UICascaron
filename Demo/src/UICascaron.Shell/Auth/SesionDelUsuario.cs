using UICascaron.Core.Sync;
using System.Diagnostics;
using System.Globalization;
using UICascaron.Core.Auth;
using UICascaron.Core.Red;
using UICascaron.Shell.Bridge;
using UICascaron.Shell.Data;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Auth;

/// <summary>
/// P4 — La sesión del usuario: entrada local separada de la sesión con el servidor (DISENO-RED-Y-AUTENTICACION.md §3).
///
///   — Primer ingreso (ADR-0002, pieza B): con -p:FcIngreso=Api, usuario y clave contra la API del producto
///     (<see cref="ClienteDeLaApi"/>); con -p:FcIngreso=Oidc, code + PKCE en el navegador del sistema (WebAuthenticator,
///     RFC 8252). No hay canje de clave contra un emisor (RFC 9700 §2.4).
///   — Tokens: el access en memoria; el refresh (con Api, la renovación) en memoria y, con -p:FcDesbloqueo=Sistema,
///     cifrado en el cofre (<see cref="CofreDeLaSesion"/>: clave de datos AES-256-GCM sellada por <see cref="CofreDeSesion"/>,
///     Keystore + BiometricPrompt, API ≥ 30, D-03 = T1; en iOS, Keychain + LocalAuthentication). Cada rotación se vuelve
///     a cifrar con la clave de datos de memoria, sin pedir la huella (ADR-0002, pieza A).
///   — Ingresos siguientes: desbloqueo con huella, rostro, PIN o patrón; la entrada no espera a la red y la renovación
///     del access corre en segundo plano.
///   — Sin cuenta y con -p:FcDesbloqueo=Sistema: la puerta (ADR-0002 §2). Arranca bloqueada; desbloquear abre la clave
///     de datos (la primera vez, la crea). No cifra los datos: prueba que la persona está. Lo pendiente sigue saliendo.
///   — Cerrar o vencer la sesión no borra las filas pendientes: quedan con su dueño («api:{usuario.id}» u «oidc:{sub}»).
///   — El refresh token nunca cruza el puente (P3): al contenido sólo le llega <see cref="SesionInformada"/>.
///
/// Modo: con -p:FcIngreso=Ninguno (por defecto) es la sesión por dispositivo del caso base (A1–A3), sin cambios salvo la
/// puerta de la pieza A. Api y Oidc usan la misma máquina de estados (<see cref="TransicionesDeSesion"/>): sólo cambia
/// con quién se habla.
/// Los datos no secretos van a la tabla de configuración (claves «sesion.*»); el esquema NO cambia (C-1, DISENO §3.6).
/// </summary>
public sealed class SesionDelUsuario : ISesionDelUsuario
{
    // Claves de la tabla de configuración (DISENO §3.6). Un valor vacío equivale a «no está» (IDb no tiene borrado).
    private const string ClaveSub = "sesion.sub";
    private const string ClaveDueno = "sesion.dueno";
    private const string ClaveUsuario = "sesion.usuario";

    /// <summary>D4 — Una marca nueva en cada ingreso con cuenta: el permiso de avisos se pide una vez por ingreso.</summary>
    public const string ClaveIngreso = "sesion.ingreso";
    private const string ClaveDesbloqueo = "sesion.desbloqueo";
    // Antes de la pieza A, el desbloqueo con cuenta era opcional y sellaba el refresh directo con la clave del sistema.
    // Ese formato no se abre más: si aparece al arrancar, se borra y se pide la cuenta.
    private const string ClaveRefreshSelladoViejo = "sesion.refreshSellado";
    private const string ClaveDeDatosSellada = "sesion.claveSellada";
    private const string ClaveRenovacionCifrada = "sesion.renovacionCifrada";
    private const string ClaveRefreshExpira = "sesion.refreshExpira";
    private const string Activado = "activado";

    private const string MotivoBloqueada = "Desbloqueá con la seguridad del teléfono.";
    private const string MotivoPrimerArranque = "Confirmá con la seguridad del teléfono para abrir la app.";

    private readonly IdentidadDelDispositivo _identidad;
    private readonly IDb _db;
    private readonly CofreDeSesion _sello;
    private readonly CofreDeLaSesion _cofre;
    private readonly bool _conDesbloqueo;
    private readonly EmisorDeEventos _emisor;
    private readonly IMonitorDeRed _red;
    private readonly RelojDelServidor _reloj;
    private readonly ClienteDelEmisor? _oidc;
    private readonly ClienteDeLaApi? _api;
    private readonly ModoDeSesion _modo;
    private readonly ModoDeIngreso? _modoDeIngreso;
    // Corrector E03 — Un solo cerrojo para la renovación Y para el cambio de identidad (ingreso, cierre): mientras se
    // elige el token de una fila nadie cambia de dueño, y una renovación en vuelo no pisa los tokens de otra cuenta.
    private readonly SemaphoreSlim _renovacion = new(1, 1);
    // ADR-0002, pieza A — Un solo desbloqueo (o activación del cofre) a la vez: dos SellarAsync juntos borrarían y
    // crearían la clave del sistema uno encima del otro (p. ej., auth.unlock del contenido y el pedido automático de
    // DesbloqueoPage). El segundo espera y, si el primero ya desbloqueó, devuelve la sesión.
    private readonly SemaphoreSlim _desbloqueo = new(1, 1);
    private readonly object _cerrojo = new();

    // Estado de la máquina y lo que se muestra.
    private EstadoDeSesion _estado = EstadoDeSesion.SinCuenta;
    private string? _motivo;

    // Identidad presente (la de la última cuenta que ingresó en este teléfono).
    private string? _sub;
    private string? _dueno;
    private string? _usuario;
    // Con -p:FcDesbloqueo=Sistema: el cofre está configurado (clave de datos sellada y su clave del sistema).
    private bool _desbloqueoActivado;
    // ADR-0002 §2, enmienda 1 — Con Sistema, cuenta y un teléfono sin bloqueo de pantalla: el ingreso con la cuenta en
    // cada apertura. No se configura el cofre ni se guarda la renovación (SinCredencialDelDispositivo).
    private bool _sinCredencial;

    // Tokens: SÓLO en memoria. Nunca a disco en claro, nunca al puente.
    private string? _access;
    private DateTimeOffset _accessVence;
    private string? _refresh;
    private int _intentosFallidosConClave;
    private DateTimeOffset? _proximoIntentoConClave;
    private DateTimeOffset? _refreshVence;
    private string? _accessRenovadoPor401;

    private DateTimeOffset? _pasoASegundoPlano;

    public SesionDelUsuario(ConfiguracionDelCascaron configuracion, IdentidadDelDispositivo identidad, IDb db, CofreDeSesion cofre,
        EmisorDeEventos emisor, IMonitorDeRed red, RelojDelServidor reloj)
    {
        // ADR-0004, regla 5 (K2-3) — El vencimiento de la sesión se calcula y se compara en la hora del servidor.
        _reloj = reloj;
        _identidad = identidad;
        _db = db;
        _sello = cofre;
        _cofre = new CofreDeLaSesion(cofre);
        _conDesbloqueo = configuracion.Piezas.ConDesbloqueo;
        _emisor = emisor;
        // Primera entrada (puente 2.8.0): con la puerta HTML del contenido, el enlace de alta llega por el puente. Sin esto
        // sólo lo escuchaba IngresoPage (la pantalla propia), que con la puerta del contenido no está a la vista.
        EnlaceDeAlta.Llego += () => _emisor.Emitir("auth.signupLink", new { });
        _red = red;
        _modoDeIngreso = configuracion.ModoDeIngreso;
        _oidc = configuracion.Oidc is { } oidc ? new ClienteDelEmisor(oidc, red, reloj) : null;
        _api = configuracion.Api is { } api ? TransporteDeLaApi.Crear(api, red, reloj) : null;
        _modo = _api is not null ? ModoDeSesion.Api : _oidc is not null ? ModoDeSesion.Oidc : ModoDeSesion.Dispositivo;
        // Sin cuenta y con Sistema, cerrada desde el principio (falla cerrado hasta que IniciarAsync decide).
        _estado = ConCuenta ? EstadoDeSesion.SinCuenta : TransicionesDeSesion.AlArrancarSinCuenta(_conDesbloqueo);
        Actual = Informar();
    }

    public SesionInformada Actual { get; private set; }

    public event Action<SesionInformada>? Cambio;

    private EntradaDeLaApp Entrada() =>
        SinCredencialDelDispositivo.Entrada(_conDesbloqueo, !_sinCredencial, _modo);

    /// <summary>
    /// Enmienda 1 — El teléfono perdió el bloqueo de pantalla con la app abierta: desde acá, el ingreso en cada apertura.
    /// Devuelve false si el teléfono todavía lo tiene.
    /// </summary>
    private bool DetectarSinCredencial()
    {
        if (!_conDesbloqueo || !ConCuenta) return false;
        if (!_sinCredencial && _sello.Evaluar(activado: true).Desbloqueo != DesbloqueoLocal.NoDisponible) return false;
        if (!_sinCredencial) Bitacora.Log("sesión: el teléfono ya no tiene bloqueo de pantalla — la renovación queda sólo en memoria");
        _sinCredencial = true;
        return true;
    }

    /// <summary>Api u Oidc: hay ingreso con cuenta. Sin cuenta, la sesión por dispositivo.</summary>
    private bool ConCuenta => _modo != ModoDeSesion.Dispositivo;

    // --- Arranque -------------------------------------------------------------------------------------------

    /// <exception cref="TelefonoSinDesbloqueoException">Con -p:FcDesbloqueo=Sistema, el teléfono no cumple la regla: la app no abre.</exception>
    public async Task IniciarAsync()
    {
        if (await LeerAsync(ClaveRefreshSelladoViejo) is not null)
        {
            Bitacora.Log("sesión: refresh sellado con el formato anterior a la pieza A — se borra; se pide la cuenta");
            _sello.Borrar();
            foreach (var clave in new[] { ClaveRefreshSelladoViejo, ClaveRefreshExpira, ClaveDesbloqueo })
                await _db.EscribirConfiguracionAsync(clave, "");
        }

        if (_conDesbloqueo)
        {
            // ADR-0002 §2 — Con Sistema el desbloqueo es obligatorio: si el teléfono no cumple la regla, la app no abre.
            // Enmienda 1: con cuenta, un teléfono sin bloqueo de pantalla va al ingreso en cada apertura.
            var (desbloqueo, motivo) = _sello.Evaluar(activado: true);
            var admite = desbloqueo != DesbloqueoLocal.NoDisponible && CofreDeSesion.SistemaAdmite;
            switch (SinCredencialDelDispositivo.Entrada(_conDesbloqueo, admite, _modo))
            {
                case EntradaDeLaApp.NoAbre:
                    throw new TelefonoSinDesbloqueoException(motivo ?? ReglaDelDesbloqueo.MotivoApiVieja);
                case EntradaDeLaApp.IngresoEnCadaApertura:
                    Bitacora.Log("sesión: el teléfono no tiene bloqueo de pantalla — ingreso con la cuenta en cada apertura; la renovación no se guarda");
                    _sinCredencial = true;
                    // Lo sellado quedó invalidado al quitar el bloqueo: no se puede abrir, se borra.
                    await QuitarDesbloqueoAsync();
                    break;
                default:
                    _desbloqueoActivado = await LeerAsync(ClaveDesbloqueo) == Activado && await LeerAsync(ClaveDeDatosSellada) is not null;
                    break;
            }
        }
        else if (await LeerAsync(ClaveDeDatosSellada) is not null)
        {
            // Se recompiló sin la pieza A: el cofre que quedó no se usa más.
            await QuitarDesbloqueoAsync();
        }

        if (!ConCuenta)
        {
            // Modo Dispositivo: como en A3; con Sistema, la puerta arranca cerrada (la primera vez, para configurarla).
            if (_conDesbloqueo)
                Fijar(TransicionesDeSesion.AlArrancarSinCuenta(conDesbloqueo: true), _desbloqueoActivado ? MotivoBloqueada : MotivoPrimerArranque);
            return;
        }

        _sub = await LeerAsync(ClaveSub);
        _dueno = await LeerAsync(ClaveDueno);
        _usuario = await LeerAsync(ClaveUsuario);
        _refreshVence = await LeerAsync(ClaveRefreshExpira) is { } ms && long.TryParse(ms, CultureInfo.InvariantCulture, out var v)
            ? DateTimeOffset.FromUnixTimeMilliseconds(v) : null;

        // Corrector E03 — En frío la entrada exige prueba local: Bloqueada (desbloqueo) o SinCuenta (la cuenta). Con la
        // pieza A, Bloqueada pide además la renovación cifrada: sin ella no hay sesión que abrir.
        var huboIdentidad = _dueno is not null;
        var hayRenovacion = await LeerAsync(ClaveRenovacionCifrada) is not null;
        var inicial = SinCredencialDelDispositivo.AlArrancarConCuenta(Entrada(), huboIdentidad, hayRenovacion, _desbloqueoActivado);
        if (inicial == EstadoDeSesion.SinCuenta) OlvidarIdentidadEnMemoria();
        Fijar(inicial, inicial switch
        {
            EstadoDeSesion.Bloqueada => MotivoBloqueada,
            EstadoDeSesion.SinCuenta when _sinCredencial => SinCredencialDelDispositivo.MotivoIngresoEnCadaApertura,
            EstadoDeSesion.SinCuenta when huboIdentidad => "Tu sesión venció: ingresá con tu cuenta. Lo pendiente se conserva y sale con ella.",
            _ => null
        });
    }

    // --- Dueño de las filas del outbox (P4, P5) ---------------------------------------------------------------

    public async Task<string> ObtenerDuenoAsync()
    {
        if (!ConCuenta) return await _identidad.ObtenerAsync();
        // La guardia no deja llegar acá sin entrada abierta; si llegara, no se inventa un dueño.
        return _dueno ?? throw ExcepcionDeAutenticacion.Fallida("Ingresá con tu cuenta para registrar.");
    }

    // "" no coincide con ninguna fila: sin identidad no se ve ninguna (las de otra cuenta son invisibles).
    public string? DuenoVisible => ConCuenta ? _dueno ?? "" : null;

    public bool PuedeEnviarFilaDe(string dueno) =>
        !ConCuenta || PropiedadDelOutbox.PuedeEnviarse(dueno, _dueno, Actual);

    // --- Tokens ------------------------------------------------------------------------------------------------

    public async Task<string?> ObtenerAccessTokenAsync(CancellationToken ct)
    {
        if (!ConCuenta || _estado != EstadoDeSesion.Activa) return null;
        if (_access is not null && _accessVence - ParametrosDeSesion.RenovarConAnticipacion > _reloj.Ahora) return _access;
        return await RenovarAsync(ct);
    }

    public async Task<string?> ObtenerAccessTokenParaAsync(string dueno, CancellationToken ct)
    {
        if (!ConCuenta) return null;
        await _renovacion.WaitAsync(ct);
        try
        {
            // Corrector E03 — Dueño y token se deciden juntos, bajo el cerrojo del cambio de identidad.
            if (!PuedeEnviarFilaDe(dueno)) return null;
            if (_access is not null && _accessVence - ParametrosDeSesion.RenovarConAnticipacion > _reloj.Ahora) return _access;
            return await RenovarConCerrojoAsync(ct);
        }
        finally
        {
            _renovacion.Release();
        }
    }

    public async Task InformarNoAutorizadoAsync(string tokenRechazado, CancellationToken ct)
    {
        if (!ConCuenta || _estado != EstadoDeSesion.Activa) return;
        // Se renueva UNA vez por token: si el token recién renovado también recibe 401, no se insiste (la fila se
        // reintenta con el backoff del sincronizador, DISENO §3.5). Corrector E03: un 401 a un token que ya no es el
        // de la sesión (otra cuenta ingresó en el medio) no toca la sesión actual.
        var rechazado = _access;
        if (rechazado is null || rechazado != tokenRechazado || rechazado == _accessRenovadoPor401) return;
        Bitacora.Log("sesión: el servidor contestó 401; se renueva el token una vez");
        _access = null;
        if (await RenovarAsync(ct) is { } nuevo) _accessRenovadoPor401 = nuevo;
    }

    /// <summary>
    /// Renueva con el refresh token. invalid_grant → Vencida (si pasó su vencimiento) o Revocada; sin red, null y la
    /// sesión sigue Activa (P4: sin red se opera; la renovación se reintenta en el próximo envío).
    /// </summary>
    private async Task<string?> RenovarAsync(CancellationToken ct)
    {
        await _renovacion.WaitAsync(ct);
        try
        {
            return await RenovarConCerrojoAsync(ct);
        }
        finally
        {
            _renovacion.Release();
        }
    }

    /// <summary>La renovación propiamente dicha; quien llama ya tiene <see cref="_renovacion"/>.</summary>
    private async Task<string?> RenovarConCerrojoAsync(CancellationToken ct)
    {
        if (_estado != EstadoDeSesion.Activa) return null;
        if (_access is not null && _accessVence - ParametrosDeSesion.RenovarConAnticipacion > _reloj.Ahora) return _access;

        if (_refresh is null || _refreshVence is { } vence && vence <= _reloj.Ahora)
        {
            await PerderSesionAsync(EventoDeSesion.SesionVencida, "Tu sesión venció: ingresá para enviar lo pendiente.");
            return null;
        }

        try
        {
            // ADR-0002 — Con Api, la renovación rota: la vieja deja de valer y Guardar se queda con la nueva.
            var tokens = _api is not null
                ? (await _api.RenovarAsync(_refresh, ct)).ComoTokens()
                : await _oidc!.RenovarAsync(_refresh, ct);
            Guardar(tokens);
            // ADR-0002, pieza A — La rotación se vuelve a cifrar con la clave de datos de memoria, sin diálogo. Sin
            // cancelación: la renovación vieja ya no vale en el servidor y la nueva no se puede perder.
            await PersistirRenovacionAsync(CancellationToken.None);
            Bitacora.Log($"sesión: access renovado (vence {tokens.ExpiraEn:HH:mm:ss}Z)");
            AsegurarCredencialDeEquipo();
            return _access;
        }
        catch (Exception ex) when (ex is ErrorDelEmisorException { EsInvalidGrant: true }
                                       or RechazoDeLaApiException { Motivo: RechazoDeLaApi.RenovacionRechazada })
        {
            Bitacora.Log(_api is not null ? "sesión: la API rechazó la renovación (401)" : "sesión: el emisor rechazó la renovación (invalid_grant)");
            var vencida = _refreshVence is { } v && v <= _reloj.Ahora;
            // El PO, 20/12/2026 — Con Api, un 401 antes del vencimiento es un reseteo o una revocación del equipo. Lo
            // pendiente no se borra: su dueño es «api:{id}» y el id no cambia; sale al volver a entrar con el código.
            if (!vencida && _api is not null)
                Bitacora.Log("sesión: cuenta reseteada o equipo revocado; lo pendiente se conserva hasta volver a entrar");
            await PerderSesionAsync(vencida ? EventoDeSesion.SesionVencida : EventoDeSesion.RenovacionRechazada,
                vencida ? "Tu sesión venció: ingresá para enviar lo pendiente."
                        : _api is not null ? ParametrosDeSesion.MotivoReseteoORevocacion
                        : "El servidor cerró tu sesión: ingresá de nuevo para enviar lo pendiente.");
            return null;
        }
        catch (Exception ex) when (FallasDelEmisor.EsFalla(ex, ct))
        {
            // Corrector E03 (H-4) — Cualquier falla (WebException en Android incluida): sin token, sigue Activa.
            Bitacora.Error("sesión: renovación sin respuesta del emisor", ex);
            return null;
        }
    }

    // --- auth.signIn: OIDC code + PKCE en el navegador del sistema ----------------------------------------------

    public async Task<SesionInformada> IngresarAsync(CancellationToken ct)
    {
        if (_oidc is null)
            throw ExcepcionDeAutenticacion.Fallida(_api is null ? "Esta app no usa cuenta." : "Este cascarón ingresa con usuario y clave, no con el navegador.");
        if (_estado is not (EstadoDeSesion.SinCuenta or EstadoDeSesion.Vencida or EstadoDeSesion.Revocada)) return Actual;

        var antes = _estado;
        // auth.signIn abre el navegador del sistema: sólo existe con -p:FcIngreso=Oidc (ADR-0002).
        Transicionar(EventoDeSesion.IngresoIniciado, "Completá el ingreso en el navegador…");
        try
        {
            var descubrimiento = await _oidc.DescubrirAsync(ct);
            var verificador = FlujoOidc.CrearVerificador();
            var state = FlujoOidc.CrearState();
            var url = FlujoOidc.UrlDeAutorizacion(descubrimiento, _oidc.Configuracion, FlujoOidc.Desafio(verificador), state);

            // RFC 8252 — El navegador del sistema (Custom Tabs si hay), nunca un WebView embebido. Vuelve por
            // com.uicascaron.demo://callback a CallbackDeAutenticacion.
            Bitacora.Log("sesión: abriendo el navegador del sistema");
            WebAuthenticatorResult vuelta;
            try
            {
                // Corrector E03 (H-3, ANR) — ConfigureAwait(false): lo que sigue a la vuelta del navegador (canje HTTP,
                // escrituras en SQLite, avisos) NO corre en el hilo principal, que en ese momento está devolviendo el foco.
                // iOS — sesión efímera (ASWebAuthenticationSession.prefersEphemeralWebBrowserSession): no aparece el
                // diálogo «quiere utilizar … para iniciar sesión» y no comparte cookies con Safari. Se pierde el SSO con
                // el navegador, que la app no usa (cada ingreso pide clave y después vale el PIN). Android lo ignora.
                vuelta = await MainThread.InvokeOnMainThreadAsync(() =>
                    WebAuthenticator.Default.AuthenticateAsync(new WebAuthenticatorOptions
                    {
                        Url = url, CallbackUrl = _oidc.Configuracion.Redireccion, PrefersEphemeralWebBrowserSession = true,
                    }))
                    .ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                // WebAuthenticator cancela cuando la persona cierra el navegador sin terminar.
                throw ExcepcionDeAutenticacion.Cancelada("Cerraste el navegador sin terminar el ingreso.");
            }

            // Primero el state: una vuelta sin el state de este ingreso no es del emisor, y su «error» (texto que elige
            // quien armó la vuelta) no se muestra. El emisor devuelve el state también en los errores (RFC 6749 §4.1.2.1).
            if (!vuelta.Properties.TryGetValue("state", out var stateVuelto) || stateVuelto != state)
                throw ExcepcionDeAutenticacion.Fallida("La respuesta del navegador no corresponde a este ingreso (state distinto).");
            if (vuelta.Properties.TryGetValue("error", out var error))
                throw ExcepcionDeAutenticacion.Fallida($"El emisor contestó «{error}».");
            if (!vuelta.Properties.TryGetValue("code", out var code))
                throw ExcepcionDeAutenticacion.Fallida("El navegador volvió sin código de autorización.");

            Bitacora.Log($"sesión: volvió el navegador (hilo principal: {MainThread.IsMainThread})");
            var reloj = Stopwatch.StartNew();
            var tokens = await _oidc.CanjearAsync(code, verificador, ct).ConfigureAwait(false);
            var canje = reloj.ElapsedMilliseconds;
            await AdoptarIdentidadAsync(tokens, reloj, canje, ct).ConfigureAwait(false);
            return Actual;
        }
        catch (ExcepcionDeAutenticacion)
        {
            Transicionar(EventoDeSesion.IngresoFallido, MotivoDe(antes), antes);
            throw;
        }
        catch (Exception ex) when (FallasDelEmisor.EsFalla(ex, ct))
        {
            // Corrector E03 (H-4) — Toda falla que no sea de autenticación (la WebException de Android incluida)
            // devuelve el estado previo: nunca queda Ingresando para siempre.
            Bitacora.Error("sesión: ingreso", ex);
            Transicionar(EventoDeSesion.IngresoFallido, MotivoDe(antes), antes);
            throw ExcepcionDeAutenticacion.Fallida("No se pudo completar el ingreso: " + ex.Message, ex);
        }
    }

    // --- auth.signInWithPassword: el ingreso Api (ADR-0002, pieza B) ------------------------------------------

    /// <summary>
    /// ADR-0002 — El formulario (del contenido o la pantalla XAML) manda usuario y clave por el puente y el cascarón los
    /// manda a la API del producto (POST {api}/sesion/ingreso). Sólo con -p:FcIngreso=Api: en otro modo, CapacidadNoDisponible
    /// (no hay canje de clave contra un emisor OIDC, RFC 9700 §2.4). Después, lo mismo que el ingreso por el navegador:
    /// tokens en memoria, dueño «api:{usuario.id}», IngresoExitoso.
    ///
    /// La clave no se registra (ni en Bitacora ni en mensajes de excepción) ni se guarda en campos: vive en el
    /// parámetro hasta que termina el POST. Los string de .NET no se pueden borrar; lo que sí se garantiza es que
    /// ninguna referencia sobreviva a esta llamada.
    /// </summary>
    public async Task<SesionInformada> IngresarConClaveAsync(string usuario, string clave, CancellationToken ct)
    {
        if (_api is null) throw ExcepcionDeAutenticacion.SinIngresoConClave();
        if (_estado is not (EstadoDeSesion.SinCuenta or EstadoDeSesion.Vencida or EstadoDeSesion.Revocada)) return Actual;
        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrEmpty(clave))
            throw ExcepcionDeAutenticacion.Fallida("Escribí tu usuario y tu clave.");
        // Freno local a la prueba de claves (un contenido comprometido llega por OTA): tras cada 401 la espera crece
        // 2 s por intento fallido, hasta 30 s. El freno de la API es suyo (429 con Retry-After, ADR-0002 §5).
        if (_proximoIntentoConClave is { } proximo && proximo > DateTimeOffset.UtcNow)
            throw ExcepcionDeAutenticacion.Fallida("Esperá unos segundos antes de volver a intentar.");

        var antes = _estado;
        Transicionar(EventoDeSesion.IngresoIniciado, "Ingresando…");
        try
        {
            Bitacora.Log("sesión: ingreso con usuario y clave contra la API del producto");
            var reloj = Stopwatch.StartNew();
            // El equipo es el id estable de la instalación: el administrador ve desde dónde entró y puede revocarlo.
            var respuesta = await _api.IngresarAsync(usuario.Trim(), clave, ct, await _identidad.ObtenerAsync().ConfigureAwait(false)).ConfigureAwait(false);
            var canje = reloj.ElapsedMilliseconds;
            await AdoptarIdentidadAsync(respuesta.UsuarioId, PropiedadDelOutbox.DuenoApi(respuesta.UsuarioId), respuesta.UsuarioNombre,
                respuesta.ComoTokens(), reloj, canje, ct).ConfigureAwait(false);
            AsegurarCredencialDeEquipo();
            _intentosFallidosConClave = 0;
            _proximoIntentoConClave = null;
            return Actual;
        }
        catch (RechazoDeLaApiException ex)
        {
            // 401: usuario o clave mal (la API no dice cuál). 429: la API frena los intentos; se respeta su Retry-After.
            Bitacora.Log($"sesión: la API rechazó el ingreso ({ex.Motivo})");
            var espera = ex.Motivo == RechazoDeLaApi.DemasiadosIntentos
                ? ex.ReintentarEn ?? TimeSpan.FromSeconds(30)
                : TimeSpan.FromSeconds(Math.Min(2 * ++_intentosFallidosConClave, 30));
            _proximoIntentoConClave = DateTimeOffset.UtcNow + espera;
            Transicionar(EventoDeSesion.IngresoFallido, MotivoDe(antes), antes);
            throw ExcepcionDeAutenticacion.Fallida(ex.Motivo == RechazoDeLaApi.DemasiadosIntentos
                ? ParametrosDeSesion.MotivoDemasiadosIntentos(espera)
                : ParametrosDeSesion.MotivoClaveIncorrecta);
        }
        catch (ExcepcionDeAutenticacion)
        {
            Transicionar(EventoDeSesion.IngresoFallido, MotivoDe(antes), antes);
            throw;
        }
        catch (Exception ex) when (FallasDelEmisor.EsFalla(ex, ct))
        {
            Bitacora.Error("sesión: ingreso con clave", ex);
            Transicionar(EventoDeSesion.IngresoFallido, MotivoDe(antes), antes);
            throw ExcepcionDeAutenticacion.Fallida("No se pudo completar el ingreso: " + ex.Message, ex);
        }
    }

    // --- La primera entrada con código de alta (el PO, 20/12/2026) -------------------------------------------------

    /// <summary>GET {api}/sesion/formas al mostrar la pantalla de ingreso. Sin Api, ninguna forma; sin red, el código.</summary>
    public Task<FormasDeAlta> ConsultarFormasAsync(CancellationToken ct) =>
        _api is null ? Task.FromResult(new FormasDeAlta(false, false)) : _api.ConsultarFormasAsync(ct);

    /// <summary>
    /// Canjea el código de alta (POST {api}/sesion/alta) con la clave que eligió la persona. La clave cruza una sola vez,
    /// como en <see cref="IngresarConClaveAsync"/>, y no se registra ni se guarda. Después, lo mismo que el ingreso:
    /// dueño «api:{usuario.id}» (el mismo de antes de un reseteo: lo pendiente sale) e IngresoExitoso.
    /// </summary>
    public async Task<SesionInformada> IngresarConCodigoAsync(string codigo, string clave, CancellationToken ct)
    {
        if (_api is null) throw ExcepcionDeAutenticacion.SinIngresoConClave();
        if (_estado is not (EstadoDeSesion.SinCuenta or EstadoDeSesion.Vencida or EstadoDeSesion.Revocada)) return Actual;
        if (CodigoDeAlta.Normalizar(codigo) is not { } normalizado)
            throw ExcepcionDeAutenticacion.Fallida("Revisá el código: son 12 letras y números, como ABCD-EFGH-JKMN.");
        // El largo mínimo lo decide el receptor (--clave-minima) y vuelve en el 400 «clave-corta»: acá sólo la vacía.
        if (string.IsNullOrEmpty(clave))
            throw ExcepcionDeAutenticacion.Fallida("Escribí la clave nueva.");
        if (_proximoIntentoConClave is { } proximo && proximo > DateTimeOffset.UtcNow)
            throw ExcepcionDeAutenticacion.Fallida("Esperá unos segundos antes de volver a intentar.");

        var antes = _estado;
        Transicionar(EventoDeSesion.IngresoIniciado, "Ingresando…");
        try
        {
            Bitacora.Log("sesión: alta con código contra la API del producto");
            var reloj = Stopwatch.StartNew();
            var respuesta = await _api.CanjearCodigoAsync(normalizado, clave, await _identidad.ObtenerAsync().ConfigureAwait(false), ct).ConfigureAwait(false);
            var canje = reloj.ElapsedMilliseconds;
            Bitacora.Log("sesión: código de alta canjeado; la clave nueva quedó en el servidor");
            await AdoptarIdentidadAsync(respuesta.UsuarioId, PropiedadDelOutbox.DuenoApi(respuesta.UsuarioId), respuesta.UsuarioNombre,
                respuesta.ComoTokens(), reloj, canje, ct).ConfigureAwait(false);
            AsegurarCredencialDeEquipo();
            _intentosFallidosConClave = 0;
            _proximoIntentoConClave = null;
            return Actual;
        }
        catch (RechazoDeLaApiException ex)
        {
            Bitacora.Log($"sesión: la API rechazó el código de alta ({ex.Motivo})");
            var espera = ex.Motivo == RechazoDeLaApi.DemasiadosIntentos
                ? ex.ReintentarEn ?? TimeSpan.FromSeconds(30)
                : TimeSpan.FromSeconds(Math.Min(2 * ++_intentosFallidosConClave, 30));
            _proximoIntentoConClave = DateTimeOffset.UtcNow + espera;
            Transicionar(EventoDeSesion.IngresoFallido, MotivoDe(antes), antes);
            throw ExcepcionDeAutenticacion.Fallida(ex.Motivo switch
            {
                RechazoDeLaApi.DemasiadosIntentos => ParametrosDeSesion.MotivoDemasiadosIntentos(espera),
                RechazoDeLaApi.ClaveCorta => ParametrosDeSesion.MotivoClaveCorta(ex.MinimoDeLaClave),
                RechazoDeLaApi.FormaNoHabilitada => ParametrosDeSesion.MotivoSinCodigoDeAlta,
                _ => ParametrosDeSesion.MotivoCodigoInvalido
            });
        }
        catch (Exception ex) when (FallasDelEmisor.EsFalla(ex, ct))
        {
            Bitacora.Error("sesión: alta con código", ex);
            Transicionar(EventoDeSesion.IngresoFallido, MotivoDe(antes), antes);
            throw ExcepcionDeAutenticacion.Fallida("No se pudo completar el ingreso: " + ex.Message, ex);
        }
    }

    /// <summary>Ingreso por el navegador (Oidc): la identidad sale del id_token, validado contra el emisor.</summary>
    private async Task AdoptarIdentidadAsync(RespuestaDeTokens tokens, Stopwatch reloj, long canje, CancellationToken ct)
    {
        var idToken = tokens.IdToken ?? throw ExcepcionDeAutenticacion.Fallida("El emisor no devolvió id_token.");
        FlujoOidc.ValidarIdToken(idToken, (await _oidc!.DescubrirAsync(ct).ConfigureAwait(false)).Issuer, _oidc.Configuracion.ClienteId, _reloj.Ahora);
        var (sub, usuario) = FlujoOidc.LeerIdentidad(idToken);
        await AdoptarIdentidadAsync(sub, PropiedadDelOutbox.DuenoOidc(sub), usuario, tokens, reloj, canje, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Lo común a los dos ingresos (Api y Oidc) después del canje: dueño de las filas, escrituras de configuración,
    /// tokens en memoria e IngresoExitoso.
    /// </summary>
    private async Task AdoptarIdentidadAsync(string sub, string dueno, string? usuario, RespuestaDeTokens tokens, Stopwatch reloj, long canje, CancellationToken ct)
    {
        // Corrector E03 — El cambio de identidad va bajo el cerrojo del envío: una fila elegida con otro dueño no
        // puede salir con estos tokens.
        await _renovacion.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Un ingreso nuevo deja la renovación guardada sin uso: se borra antes de cambiar de identidad (la nueva se
            // cifra después, ActivarCofreTrasIngresarAsync). El cofre (la clave de datos) sigue: no es de una cuenta.
            await _db.EscribirConfiguracionAsync(ClaveRenovacionCifrada, "", ct).ConfigureAwait(false);
            _sub = sub;
            _dueno = dueno;
            _usuario = usuario;
            _accessRenovadoPor401 = null;
            await _db.EscribirConfiguracionAsync(ClaveSub, sub, ct).ConfigureAwait(false);
            await _db.EscribirConfiguracionAsync(ClaveDueno, _dueno, ct).ConfigureAwait(false);
            await _db.EscribirConfiguracionAsync(ClaveUsuario, usuario ?? "", ct).ConfigureAwait(false);
            await _db.EscribirConfiguracionAsync(ClaveIngreso, Guid.NewGuid().ToString("N"), ct).ConfigureAwait(false);
            Guardar(tokens);
        }
        finally
        {
            _renovacion.Release();
        }
        Bitacora.Log($"sesión: ingresó {usuario} ({_dueno}); canje {canje} ms, escrituras {reloj.ElapsedMilliseconds - canje} ms");
        Transicionar(EventoDeSesion.IngresoExitoso, null);
        await ActivarCofreTrasIngresarAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// ADR-0002, pieza A — Con cuenta y -p:FcDesbloqueo=Sistema, el cascarón activa el desbloqueo al ingresar, sin
    /// preguntarle al contenido (antes de ingresar no hay nada que guardar): abre la clave de datos, o configura el cofre
    /// la primera vez, con el diálogo del sistema, y guarda la renovación cifrada. Si la clave de datos ya está en
    /// memoria (se desbloqueó o se configuró en este proceso), no hay diálogo. Si la persona cancela, la sesión sigue en
    /// memoria y en frío se pide la cuenta.
    /// </summary>
    private async Task ActivarCofreTrasIngresarAsync(CancellationToken ct)
    {
        if (!_conDesbloqueo || _refresh is null) return;
        // Enmienda 1 — Sin bloqueo de pantalla no se puede crear la clave del sistema: no se intenta.
        if (DetectarSinCredencial()) return;
        await _desbloqueo.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ActivarCofreConCerrojoAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _desbloqueo.Release();
        }
    }

    private async Task ActivarCofreConCerrojoAsync(CancellationToken ct)
    {
        try
        {
            if (!_cofre.Abierto)
            {
                if (_desbloqueoActivado && await LeerAsync(ClaveDeDatosSellada).ConfigureAwait(false) is { } sellada)
                {
                    try
                    {
                        await _cofre.AbrirAsync(sellada, ct).ConfigureAwait(false);
                    }
                    catch (ClaveInvalidadaException ex)
                    {
                        Bitacora.Log("sesión: clave invalidada al ingresar — " + ex.Message + "; se configura el cofre de nuevo");
                        await ConfigurarCofreAsync(ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    await ConfigurarCofreAsync(ct).ConfigureAwait(false);
                }
            }
            await PersistirRenovacionAsync(CancellationToken.None).ConfigureAwait(false);
            Publicar();
        }
        catch (ExcepcionDeAutenticacion ex)
        {
            Bitacora.Log("sesión: el diálogo del sistema no terminó al ingresar; la renovación queda sólo en memoria — " + ex.Message);
        }
    }

    // --- auth.lock: el botón «Bloquear» ------------------------------------------------------------------------

    /// <summary>
    /// Bloquea ya, igual que <see cref="AlVolverAlFrente"/> pasado el umbral: Activa → Bloqueada (ver <see cref="Bloquear"/>),
    /// con cuenta o sin ella (auth.session 2.1.0). Con -p:FcDesbloqueo=Ninguno, CapacidadNoDisponible.
    /// </summary>
    public Task<SesionInformada> BloquearAsync(CancellationToken ct)
    {
        if (!_conDesbloqueo) throw ExcepcionDeAutenticacion.SinDesbloqueo();
        if (_estado != EstadoDeSesion.Activa) return Task.FromResult(Actual);   // Bloqueada: idempotente
        if (!_desbloqueoActivado) throw ExcepcionDeAutenticacion.Fallida("La seguridad del teléfono todavía no está activa en esta app.");
        Bitacora.Log("sesión: bloqueada por la persona");
        Bloquear();
        return Task.FromResult(Actual);
    }

    // --- auth.enableUnlock / auth.unlock: la seguridad del teléfono ------------------------------------------

    /// <summary>
    /// ADR-0002, pieza A — Ya no hay oferta: con -p:FcDesbloqueo=Sistema lo activa el cascarón (primer arranque sin
    /// cuenta, primer ingreso con cuenta) y esto devuelve la sesión sin cambios; con Ninguno, CapacidadNoDisponible.
    /// </summary>
    public Task<SesionInformada> ActivarDesbloqueoAsync(CancellationToken ct) =>
        _conDesbloqueo ? Task.FromResult(Actual) : throw ExcepcionDeAutenticacion.SinDesbloqueo();

    public async Task<SesionInformada> DesbloquearAsync(CancellationToken ct)
    {
        if (_estado != EstadoDeSesion.Bloqueada) return Actual;   // con Ninguno nunca se bloquea
        await _desbloqueo.WaitAsync(ct);
        try
        {
            return await DesbloquearConCerrojoAsync(ct);
        }
        finally
        {
            _desbloqueo.Release();
        }
    }

    private async Task<SesionInformada> DesbloquearConCerrojoAsync(CancellationToken ct)
    {
        if (_estado != EstadoDeSesion.Bloqueada) return Actual;   // otro desbloqueo terminó mientras se esperaba
        if (!CofreDeSesion.SistemaAdmite) throw ExcepcionDeAutenticacion.Fallida(ReglaDelDesbloqueo.MotivoApiVieja);
        if (!ConCuenta) return await AbrirLaPuertaAsync(ct);

        string? cifrada;
        try
        {
            var sellada = await LeerAsync(ClaveDeDatosSellada) ?? throw new ClaveInvalidadaException("No hay sesión guardada en este teléfono.");
            await _cofre.AbrirAsync(sellada, ct);
            cifrada = await LeerAsync(ClaveRenovacionCifrada);
            if (cifrada is not null) _refresh = _cofre.Descifrar(cifrada, SobreDelCofre.PropositoDeLaRenovacion);
        }
        catch (ClaveInvalidadaException ex)
        {
            // Borrador §4 — bloqueo quitado o copia restaurada: con cuenta rige lo de antes, se borra el cofre y se pide
            // la cuenta.
            Bitacora.Log("sesión: clave invalidada — " + ex.Message);
            await QuitarDesbloqueoAsync();
            // Corrector E03 — Desde Bloqueada no hubo prueba local: SinCuenta (la entrada no se abre); las filas quedan.
            OlvidarIdentidadEnMemoria();
            // Enmienda 1 — Si fue porque se quitó el bloqueo de pantalla, desde acá el ingreso en cada apertura.
            var motivo = DetectarSinCredencial()
                ? SinCredencialDelDispositivo.MotivoIngresoEnCadaApertura
                : ex.Message + " Ingresá de nuevo con tu cuenta.";
            Transicionar(EventoDeSesion.ClaveInvalidada, motivo);
            throw ExcepcionDeAutenticacion.Fallida(motivo, ex);
        }
        catch (ExcepcionDeAutenticacion ex) when (ex.Codigo == Core.Contracts.Puente.CodigosDeError.AutenticacionCancelada)
        {
            Transicionar(EventoDeSesion.DesbloqueoCancelado, MotivoBloqueada);
            throw;
        }

        // La renovación quedó sólo en memoria (la persona canceló el diálogo al ingresar): ahora se cifra.
        if (cifrada is null && _refresh is not null) await PersistirRenovacionAsync(CancellationToken.None);
        Bitacora.Log("sesión: desbloqueada con la seguridad del teléfono");
        Transicionar(EventoDeSesion.DesbloqueoExitoso, null);

        // Corrector E03 — La renovación guardada ya venció, o no hay: hubo prueba local (la entrada queda abierta), la
        // sesión con el servidor no.
        if (_refresh is null || _refreshVence is { } vence && vence <= _reloj.Ahora)
        {
            await PerderSesionAsync(EventoDeSesion.SesionVencida, "Tu sesión venció: ingresá para enviar lo pendiente.");
            return Actual;
        }

        // P4 — La entrada no espera a la red: la renovación corre en segundo plano.
        _ = Task.Run(() => ObtenerAccessTokenAsync(CancellationToken.None));
        return Actual;
    }

    /// <summary>
    /// ADR-0002 §2 — La puerta sin cuenta: abrir la clave de datos prueba que la persona está (no se descifra nada). La
    /// primera vez, desbloquear configura el cofre. Si la clave del sistema se invalidó, se vuelve a configurar después
    /// de autenticar con el sistema, sin tocar lo pendiente (ADR-0002 §5).
    /// </summary>
    private async Task<SesionInformada> AbrirLaPuertaAsync(CancellationToken ct)
    {
        try
        {
            try
            {
                if (_desbloqueoActivado && await LeerAsync(ClaveDeDatosSellada) is { } sellada)
                    await _cofre.AbrirAsync(sellada, ct);
                else
                    await ConfigurarCofreAsync(ct);   // primer arranque
            }
            catch (ClaveInvalidadaException ex)
            {
                // Si se invalidó porque quitaron el bloqueo de pantalla, configurar de nuevo no puede andar: la app no
                // abre y dice el motivo, como al arrancar (DesbloqueoPage pasa a EstadoTerminalPage).
                var (desbloqueo, motivo) = _sello.Evaluar(activado: true);
                if (desbloqueo == DesbloqueoLocal.NoDisponible)
                    throw new TelefonoSinDesbloqueoException(motivo ?? ReglaDelDesbloqueo.MotivoSinBloqueo);
                Bitacora.Log("sesión: clave invalidada sin cuenta — " + ex.Message + "; se configura el cofre de nuevo");
                _desbloqueoActivado = false;
                Transicionar(EventoDeSesion.ClaveInvalidada, "La seguridad del teléfono cambió: confirmá de nuevo para abrir la app. Lo pendiente se conserva.");
                await ConfigurarCofreAsync(ct);
            }
        }
        catch (ExcepcionDeAutenticacion ex) when (ex.Codigo == Core.Contracts.Puente.CodigosDeError.AutenticacionCancelada)
        {
            Transicionar(EventoDeSesion.DesbloqueoCancelado, _desbloqueoActivado ? MotivoBloqueada : MotivoPrimerArranque);
            throw;
        }
        Bitacora.Log("sesión: puerta abierta con la seguridad del teléfono");
        Transicionar(EventoDeSesion.DesbloqueoExitoso, null);
        return Actual;
    }

    /// <summary>Clave de datos nueva, sellada por una clave del sistema nueva (un diálogo). Queda abierta en memoria.</summary>
    private async Task ConfigurarCofreAsync(CancellationToken ct)
    {
        var sellada = await _cofre.ConfigurarAsync(ct).ConfigureAwait(false);
        await _db.EscribirConfiguracionAsync(ClaveDeDatosSellada, sellada, ct).ConfigureAwait(false);
        await _db.EscribirConfiguracionAsync(ClaveDesbloqueo, Activado, ct).ConfigureAwait(false);
        _desbloqueoActivado = true;
        Bitacora.Log("sesión: cofre configurado (clave de datos nueva, sellada por la clave del sistema)");
    }

    // --- la credencial del teléfono (el PO, 21/12/2026, K3 1) ----------------------------------------------------

    /// <summary>
    /// D3 — La credencial del teléfono se usa, y por eso se pide, sólo si <c>sync.segundoPlano</c> no está en
    /// <c>apagado</c>. Lo conecta el arranque, con el estado del trabajo de fondo; sin conectar, no se pide.
    /// </summary>
    public Func<bool> SegundoPlanoEncendido { get; set; } = () => false;

    /// <summary>
    /// Después de cada ingreso, alta o renovación con cuenta de la API, y cuando <c>sync.segundoPlano</c> deja de estar
    /// en <c>apagado</c> (la configuración llega después del ingreso): si el dueño no tiene credencial guardada, la
    /// pide. De mejor esfuerzo y sin esperar: sin ella la app sigue enviando con su sesión; el trabajo de fondo avisa.
    /// </summary>
    public void AsegurarCredencialDeEquipo()
    {
        if (_api is not { } api || _dueno is not { } dueno || _access is not { } access) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var credenciales = CredencialesDeEquipo.Instancia;
                if (!CredencialDelTelefono.HayQuePedirla(true, SegundoPlanoEncendido(), dueno, await credenciales.DeAsync(dueno) is not null)) return;
                var credencial = await api.PedirCredencialAsync(access, await _identidad.ObtenerAsync(), CancellationToken.None);
                await credenciales.GuardarAsync(dueno, credencial);
                Bitacora.Log($"sesión: credencial de equipo guardada ({dueno})");
            }
            catch (Exception ex)
            {
                Bitacora.Error("sesión: credencial de equipo", ex);
            }
        });
    }

    /// <summary>Olvida las credenciales de los dueños que no son el de la sesión y ya no tienen pendientes.</summary>
    public async Task RevisarCredencialesAsync(string? duenoDeLaSesion)
    {
        if (_api is null) return;
        try
        {
            await CredencialesDeEquipo.Instancia.RevisarAsync(duenoDeLaSesion,
                async d => (await _db.ContarOutboxDeAsync(d, CancellationToken.None)).Pendientes);
        }
        catch (Exception ex)
        {
            Bitacora.Error("sesión: revisión de credenciales de equipo", ex);
        }
    }

    // --- auth.signOut ------------------------------------------------------------------------------------------

    public async Task<(SesionInformada Sesion, int PendientesConservados)> CerrarAsync(CancellationToken ct)
    {
        if (!ConCuenta) throw ExcepcionDeAutenticacion.Fallida("Esta app no usa cuenta.");

        // Corrector E03 — El cambio de identidad va bajo el cerrojo del envío (ver ObtenerAccessTokenParaAsync).
        await _renovacion.WaitAsync(ct);
        try
        {
            // P4 — Las filas pendientes NO se tocan: quedan con su dueño y salen cuando ese dueño vuelva con red.
            var pendientes = _dueno is null ? 0 : (await _db.ContarOutboxDeAsync(_dueno, ct)).Pendientes;

            // Revocación en el emisor (RFC 7009) o cierre en la API (POST sesion/cierre, ADR-0002): de mejor esfuerzo;
            // sin servidor no se espera.
            if (_refresh is { } refresh && _red.Actual.ConServidor)
            {
                try
                {
                    using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    limite.CancelAfter(TimeSpan.FromSeconds(3));
                    if (_api is not null)
                        Bitacora.Log($"sesión: cierre en la API → HTTP {await _api.CerrarAsync(refresh, limite.Token)}");
                    else
                        await _oidc!.RevocarAsync(refresh, limite.Token);
                }
                catch (Exception ex) when (FallasDelEmisor.EsFalla(ex, ct))
                {
                    // Corrector E03 (H-4) — WebException incluida: la revocación es de mejor esfuerzo.
                    Bitacora.Error("sesión: revocación", ex);
                }
            }

            // El PO, 21/12/2026, K3 1 — La credencial del teléfono se olvida si este dueño ya no tiene pendientes; si
            // le quedan, se guarda hasta que salgan (también revisa la de dueños anteriores que ya se vaciaron).
            await RevisarCredencialesAsync(null);

            _access = _refresh = null;
            _refreshVence = null;
            // §4 «cerrar sesión = borrar tokens»: la renovación cifrada se borra. El cofre sigue (con Sistema el
            // desbloqueo es de la app, no de la cuenta): el próximo ingreso cifra la suya con la misma clave de datos.
            await BorrarRenovacionGuardadaAsync();
            foreach (var clave in new[] { ClaveSub, ClaveDueno, ClaveUsuario })
                await _db.EscribirConfiguracionAsync(clave, "", ct);
            Bitacora.Log($"sesión: cerrada por la persona ({_dueno}); pendientes conservados {pendientes}");
            OlvidarIdentidadEnMemoria();
            Transicionar(EventoDeSesion.Cierre, pendientes switch
            {
                0 => null,
                1 => "Quedó 1 pendiente guardado: sale cuando vuelvas a ingresar con esa cuenta.",
                _ => $"Quedaron {pendientes} pendientes guardados: salen cuando vuelvas a ingresar con esa cuenta."
            });
            return (Actual, pendientes);
        }
        finally
        {
            _renovacion.Release();
        }
    }

    // --- Segundo plano (borrador §4 «re-pedir la seguridad del teléfono después de X minutos») -----------------

    public void AlPasarASegundoPlano() => _pasoASegundoPlano = DateTimeOffset.UtcNow;

    public void AlVolverAlFrente()
    {
        // Con cuenta o sin ella (ADR-0002, pieza A): sin el desbloqueo activado no hay nada que bloquear.
        if (TransicionesDeSesion.DebeBloquearAlVolver(_estado, _desbloqueoActivado, _pasoASegundoPlano, DateTimeOffset.UtcNow,
                ParametrosDeSesion.BloqueoTrasSegundoPlano))
        {
            Bitacora.Log("sesión: bloqueada al volver de segundo plano");
            Bloquear();
        }
        _pasoASegundoPlano = null;
    }

    // --- Auxiliares --------------------------------------------------------------------------------------------

    /// <summary>
    /// Activa → Bloqueada. Mientras dure, el despachador rechaza los datos (-32005, <see cref="PuertaDelDesbloqueo"/>) y
    /// la renovación no corre (sólo en Activa). ADR-0002, pieza A: la clave de datos sale de memoria y, con cuenta,
    /// también el access y la renovación. La renovación cifrada del cofre está siempre al día (cada rotación se vuelve a
    /// cifrar), así que el desbloqueo la recupera: ya no es sólo un bloqueo de la app, también protege la renovación.
    /// Se espera a una renovación en vuelo, para no perder la que esté rotando.
    /// </summary>
    private void Bloquear()
    {
        _access = null;
        Transicionar(EventoDeSesion.Bloquear, MotivoBloqueada);
        _ = OlvidarAlBloquearAsync();
    }

    private async Task OlvidarAlBloquearAsync()
    {
        await _renovacion.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_estado != EstadoDeSesion.Bloqueada || !_cofre.Abierto) return;
            _cofre.Cerrar();
            // Si el cofre estaba abierto, la renovación está cifrada: la de memoria sobra.
            _access = _refresh = null;
        }
        finally
        {
            _renovacion.Release();
        }
    }

    /// <summary>ADR-0002, pieza A — La renovación de memoria, cifrada con la clave de datos (sin diálogo). Sin cofre abierto, nada.</summary>
    private async Task PersistirRenovacionAsync(CancellationToken ct)
    {
        if (!SinCredencialDelDispositivo.GuardaLaRenovacion(Entrada()) || !_cofre.Abierto || _refresh is null) return;
        await _db.EscribirConfiguracionAsync(ClaveRenovacionCifrada, _cofre.Cifrar(_refresh, SobreDelCofre.PropositoDeLaRenovacion), ct).ConfigureAwait(false);
        await _db.EscribirConfiguracionAsync(ClaveRefreshExpira,
            _refreshVence?.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) ?? "", ct).ConfigureAwait(false);
    }

    private async Task BorrarRenovacionGuardadaAsync()
    {
        await _db.EscribirConfiguracionAsync(ClaveRenovacionCifrada, "");
        await _db.EscribirConfiguracionAsync(ClaveRefreshExpira, "");
    }

    private void Guardar(RespuestaDeTokens tokens)
    {
        _access = tokens.AccessToken;
        _accessVence = tokens.ExpiraEn;
        // Algunos emisores no rotan el refresh: si no vino uno nuevo, sigue el anterior.
        if (tokens.RefreshToken is { } refresh)
        {
            _refresh = refresh;
            _refreshVence = tokens.RefreshExpiraEn;
        }
    }

    /// <summary>Vencida o Revocada por el emisor: el refresh no sirve más, ni el de memoria ni el cifrado. El cofre sigue.</summary>
    private async Task PerderSesionAsync(EventoDeSesion evento, string motivo)
    {
        _access = _refresh = null;
        await BorrarRenovacionGuardadaAsync();
        Transicionar(evento, motivo);
    }

    /// <summary>Sin identidad presente: nadie es dueño de filas nuevas y no se ve el conteo de nadie (las filas quedan en la base).</summary>
    private void OlvidarIdentidadEnMemoria()
    {
        _sub = _dueno = _usuario = null;
        _access = _refresh = null;
        _refreshVence = null;
    }

    /// <summary>Borra el cofre entero: la clave del sistema, la clave de datos sellada y la renovación cifrada.</summary>
    private async Task QuitarDesbloqueoAsync()
    {
        _cofre.Borrar();
        _desbloqueoActivado = false;
        foreach (var clave in new[] { ClaveDeDatosSellada, ClaveRenovacionCifrada, ClaveRefreshExpira, ClaveDesbloqueo })
            await _db.EscribirConfiguracionAsync(clave, "");
    }

    private async Task<string?> LeerAsync(string clave) =>
        await _db.LeerConfiguracionAsync(clave) is { Length: > 0 } valor ? valor : null;


    private static string? MotivoDe(EstadoDeSesion estado) => estado switch
    {
        EstadoDeSesion.Vencida => "Tu sesión venció: ingresá para enviar lo pendiente.",
        EstadoDeSesion.Revocada => "Tu sesión fue cerrada: ingresá de nuevo para enviar lo pendiente.",
        _ => null
    };

    private void Transicionar(EventoDeSesion evento, string? motivo, EstadoDeSesion antesDeIngresar = EstadoDeSesion.SinCuenta)
    {
        lock (_cerrojo)
        {
            var siguiente = ConCuenta
                ? TransicionesDeSesion.Siguiente(_estado, evento, antesDeIngresar)
                : TransicionesDeSesion.SiguienteSinCuenta(_estado, evento);
            Bitacora.Log($"sesión: {_estado} --{evento}--> {siguiente}");
            _estado = siguiente;
            _motivo = motivo;
        }
        Publicar();
    }

    private void Fijar(EstadoDeSesion estado, string? motivo)
    {
        lock (_cerrojo)
        {
            _estado = estado;
            _motivo = motivo;
        }
        Bitacora.Log($"sesión: al arrancar {estado}");
        Publicar();
    }

    private SesionInformada Informar()
    {
        // ADR-0002, pieza A — Con Ninguno, NoDisponible sin motivo. Con Sistema, «activado» desde el primer arranque,
        // también en SinCuenta: es obligatorio y lo completa el cascarón (no hay oferta que mostrar). Sólo si el teléfono
        // dejó de cumplir la regla con la app abierta, NoDisponible con su motivo.
        var (desbloqueo, motivoDelDesbloqueo) = _conDesbloqueo
            ? _sello.Evaluar(activado: true)
            : (DesbloqueoLocal.NoDisponible, (string?)null);
        var usuario = !ConCuenta || _estado == EstadoDeSesion.SinCuenta ? null : _usuario;
        // El motivo del estado manda; sin él, por qué no se ofrece el desbloqueo (D-03 = T1). Corrector E03: en SinCuenta
        // sólo el del estado (por qué se pide la cuenta), así la pantalla de ingreso lo puede mostrar.
        var motivo = _estado == EstadoDeSesion.SinCuenta ? _motivo : _motivo ?? motivoDelDesbloqueo;
        return new SesionInformada(_modo, _estado, usuario, desbloqueo, motivo, _modoDeIngreso);
    }

    /// <summary>Cambia el estado informado, avisa a los suscriptores (guardia, sincronizador) y emite auth.changed.</summary>
    private void Publicar()
    {
        var nueva = Informar();
        Actual = nueva;
        Cambio?.Invoke(nueva);
        _emisor.Emitir("auth.changed", new { sesion = nueva });
        PresentadorDeSesion.Actualizar(nueva);
    }
}
