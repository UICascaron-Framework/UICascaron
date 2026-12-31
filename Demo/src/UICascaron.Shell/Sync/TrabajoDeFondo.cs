using UICascaron.Core.Auth;
using UICascaron.Core.Red;
using UICascaron.Core.Sync;
using UICascaron.Shell.Configuracion;
using UICascaron.Shell.Data;

namespace UICascaron.Shell.Sync;

/// <summary>D1 — Programa o cancela el trabajo de fondo en el sistema. Android: JobScheduler; otras plataformas, nada.</summary>
public interface IProgramadorDelTrabajoDeFondo
{
    void Programar(SegundoPlano ajuste);
    void Cancelar();
}

/// <summary>D4 — Las notificaciones locales (notifications.local 1.0.0): el permiso y el aviso de pendientes.</summary>
public interface INotificacionesLocales
{
    /// <summary>¿El sistema deja publicar avisos? Desde Android 13 hace falta el permiso POST_NOTIFICATIONS.</summary>
    bool Permitidas { get; }

    /// <summary>
    /// ¿El sistema ya no muestra el diálogo del permiso? Desde Android 13: se pidió antes y el sistema no sugiere el
    /// motivo (la persona lo negó dos veces). Antes de Android 13 no hay diálogo: sin avisos, sólo se encienden en Ajustes.
    /// </summary>
    bool BloqueadasPorElSistema { get; }

    /// <summary>Pide el permiso en el uso, con el motivo antes (capítulo 02, §2.9). Devuelve si quedó permitido.</summary>
    Task<bool> PedirAsync();

    /// <summary>Publica o actualiza el aviso «hay N pendientes: abrí la app»; con 0, lo quita.</summary>
    void AvisarPendientes(int pendientes);
}

/// <summary>Sin trabajo de fondo en esta plataforma (iOS no se miró: propuesta del expediente 0003, §3.1).</summary>
public sealed class ProgramadorSinFondo : IProgramadorDelTrabajoDeFondo
{
    public void Programar(SegundoPlano ajuste) { }
    public void Cancelar() { }
}

/// <summary>Sin notificaciones locales en esta plataforma: «sin avisos».</summary>
public sealed class NotificacionesSinSoporte : INotificacionesLocales
{
    public bool Permitidas => false;
    public bool BloqueadasPorElSistema => true;
    public Task<bool> PedirAsync() => Task.FromResult(false);
    public void AvisarPendientes(int pendientes) { }
}

/// <summary>
/// ADR-0004, K2-6 — El estado del envío con la app cerrada que ve el contenido (outbox.status y outbox.changed,
/// campo <c>segundoPlano</c> del puente 2.9.0): el ajuste <c>sync.segundoPlano</c> vigente y la decisión por dueño.
/// </summary>
public sealed class EstadoDelSegundoPlano(ConfiguracionDelCascaron configuracion, ICredencialesDeEquipo credenciales)
{
    /// <summary>El valor resuelto de sync.segundoPlano. Apagado hasta que la configuración se carga (D2).</summary>
    public SegundoPlano Ajuste { get; set; } = SegundoPlano.Apagado;

    public ModoDeSesion Modo => configuracion.Piezas.Ingreso;

    /// <summary>La decisión para las filas de <paramref name="dueno"/>; sin dueño con cuenta, no hay credencial.</summary>
    public async Task<DecisionDeFondo> DecisionAsync(string? dueno, CancellationToken ct = default)
    {
        if (Ajuste == SegundoPlano.Apagado || Modo == ModoDeSesion.Dispositivo)
            return PoliticaDelTrabajoDeFondo.Decidir(Modo, Ajuste, hayCredencial: false);
        var hay = !string.IsNullOrEmpty(dueno) && await CredencialAsync(dueno, ct) is not null;
        return PoliticaDelTrabajoDeFondo.Decidir(Modo, Ajuste, hay);
    }

    /// <summary>La credencial del dueño, o null si no hay o si leerla falló (un error de lectura no frena el envío de otros).</summary>
    /// <summary>K3 1 — Olvida la credencial del dueño que el receptor rechazó (401 o 403). De mejor esfuerzo.</summary>
    public async Task OlvidarAsync(string dueno, CancellationToken ct)
    {
        try
        {
            if (credenciales is CredencialesDeEquipo guardadas) await guardadas.OlvidarAsync(dueno, ct);
        }
        catch (Exception ex)
        {
            Bitacora.Log($"fondo: no se pudo olvidar la credencial del teléfono ({ex.GetType().Name})");
        }
    }

    public async Task<string?> CredencialAsync(string dueno, CancellationToken ct)
    {
        try { return await credenciales.DeAsync(dueno, ct); }
        catch (Exception ex)
        {
            Bitacora.Log($"fondo: no se pudo leer la credencial del teléfono ({ex.GetType().Name})");
            return null;
        }
    }
}

/// <summary>
/// ADR-0004, K2-6; D1 — El trabajo de fondo de la bandeja: un solo trabajo por app que el sistema corre con la condición
/// de red de <c>sync.segundoPlano</c>, persistido entre reinicios. Se programa mientras haya filas pendientes y el ajuste
/// no esté apagado, y se cancela cuando no hay o se apaga (<see cref="ReprogramarAsync"/>, al terminar cada pasada).
///
/// Cada corrida (<see cref="CorrerAsync"/>) hace una pasada del envío: en <c>Dispositivo</c> envía; con cuenta pide la
/// credencial del teléfono por cada dueño con pendientes (K3 1). Lo que queda sin credencial se avisa con «hay N
/// pendientes: abrí la app» si hay permiso (regla 6: si no, Diagnóstico muestra «sin avisos»). Guarda la hora de su
/// última corrida. No es una garantía de entrega: en Doze no corre y en App Standby tiene red pocas veces al día.
///
/// Sin actividad (el sistema levantó el proceso sólo para el trabajo) la configuración del equipo no se carga: el
/// trabajo usa el último valor resuelto del ajuste, que la app guarda en la base al cambiar (<see cref="ClaveDelAjuste"/>).
/// </summary>
public sealed class TrabajoDeFondo(
    IDb db, SincronizadorDelOutbox sincronizador, EstadoDelSegundoPlano estado, IMonitorDeRed red,
    INotificacionesLocales avisos, IProgramadorDelTrabajoDeFondo programador, IServiceProvider servicios)
{
    /// <summary>El último valor resuelto de sync.segundoPlano, para la corrida sin actividad.</summary>
    public const string ClaveDelAjuste = "fondo.ajuste";

    /// <summary>La hora de la última corrida (UTC, ISO 8601), para Diagnóstico.</summary>
    public const string ClaveDeLaUltimaCorrida = "fondo.ultimaCorrida";

    private (SegundoPlano Ajuste, bool Programado)? _ultimo;

    /// <summary>D3 — El ajuste dejó de estar en apagado: la sesión revisa si falta la credencial del teléfono.</summary>
    public event Action? SeEncendio;
    private int _suscripto;

    /// <summary>Al arrancar la app (después de la configuración del equipo): reprograma al terminar cada pasada.</summary>
    public async Task IniciarAsync()
    {
        if (Interlocked.Exchange(ref _suscripto, 1) == 1) return;
        estado.Ajuste = PoliticaDelTrabajoDeFondo.Leer(await db.LeerConfiguracionAsync(ClaveDelAjuste));
        sincronizador.PasadaTerminada += () => _ = ReprogramarAsync();
        await ReprogramarAsync();
    }

    /// <summary>
    /// Toma el ajuste de la configuración del equipo (si ya cargó) y programa o cancela el trabajo. Sólo llama al
    /// sistema cuando cambia el ajuste o si corresponde programar o no.
    /// </summary>
    public async Task ReprogramarAsync(CancellationToken ct = default)
    {
        try
        {
            if (AjusteDeLaConfiguracion() is { } ajuste && ajuste != estado.Ajuste)
            {
                var anterior = estado.Ajuste;
                estado.Ajuste = ajuste;
                if (CredencialDelTelefono.HayQueRevisarlaAlCambiarElAjuste(anterior, ajuste)) SeEncendio?.Invoke();
                await db.EscribirConfiguracionAsync(ClaveDelAjuste, PoliticaDelTrabajoDeFondo.Texto(ajuste), ct);
                Bitacora.Log($"fondo: sync.segundoPlano = {PoliticaDelTrabajoDeFondo.Texto(ajuste)}");
            }
            // D4 — Por el estado y no por el cambio: también con el ajuste ya encendido al arrancar o al ingresar.
            _ = AsegurarPermisoDeAvisosAsync();
            var pendientes = (await db.ContarOutboxAsync(ct)).Pendientes;
            var programar = PoliticaDelTrabajoDeFondo.DebeProgramarse(estado.Ajuste, pendientes);
            if (_ultimo == (estado.Ajuste, programar)) return;
            _ultimo = (estado.Ajuste, programar);
            if (programar) programador.Programar(estado.Ajuste);
            else programador.Cancelar();
            Bitacora.Log(programar ? $"fondo: programado ({pendientes} pendientes)" : "fondo: cancelado");
        }
        catch (Exception ex)
        {
            Bitacora.Error("fondo: no se pudo reprogramar", ex);
        }
    }

    /// <summary>La marca del ingreso en que se pidió el permiso de avisos (D4): uno por ingreso, o por instalación sin cuenta.</summary>
    public const string ClaveDelPermisoPedido = "avisos.pedidoEn";

    private int _pidiendo;

    /// <summary>
    /// D4 — Pide el permiso de avisos (con el motivo antes, <see cref="INotificacionesLocales.PedirAsync"/>) si el ajuste
    /// está encendido y falta, sólo con una pantalla al frente: una vez por ingreso con cuenta (una por instalación sin
    /// cuenta) y nunca si el sistema ya lo bloqueó (<see cref="PoliticaDelTrabajoDeFondo.HayQuePedirElPermisoDeAvisos"/>).
    /// La marca se guarda antes del diálogo: «Ahora no», o un proceso que muere con el diálogo abierto, no lo repite
    /// hasta el próximo ingreso. Sin esperar: el diálogo espera al usuario y la reprogramación no.
    /// </summary>
    public async Task AsegurarPermisoDeAvisosAsync()
    {
        if (Interlocked.Exchange(ref _pidiendo, 1) == 1) return;
        try
        {
            var hayPantalla = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page is not null;
            if (estado.Ajuste == SegundoPlano.Apagado || avisos.Permitidas || !hayPantalla) return;
            var ingreso = PoliticaDelTrabajoDeFondo.MarcaDelIngreso(await db.LeerConfiguracionAsync(UICascaron.Shell.Auth.SesionDelUsuario.ClaveIngreso));
            var pedidoEn = await db.LeerConfiguracionAsync(ClaveDelPermisoPedido);
            var bloqueadas = await MainThread.InvokeOnMainThreadAsync(() => avisos.BloqueadasPorElSistema);
            if (!PoliticaDelTrabajoDeFondo.HayQuePedirElPermisoDeAvisos(estado.Ajuste, avisos.Permitidas, bloqueadas, pedidoEn, ingreso, hayPantalla))
            {
                if (bloqueadas && !string.Equals(pedidoEn, ingreso, StringComparison.Ordinal))
                {
                    await db.EscribirConfiguracionAsync(ClaveDelPermisoPedido, ingreso);
                    Bitacora.Log("avisos: el sistema bloqueó el permiso; no se pide");
                }
                return;
            }
            await db.EscribirConfiguracionAsync(ClaveDelPermisoPedido, ingreso);
            Bitacora.Log("avisos: se pide el permiso (ajuste encendido, sin permiso, primera vez en este ingreso)");
            var permitidas = await MainThread.InvokeOnMainThreadAsync(avisos.PedirAsync);
            Bitacora.Log($"avisos: permitidas = {permitidas}");
        }
        catch (Exception ex)
        {
            Bitacora.Error("avisos: no se pudo pedir el permiso", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _pidiendo, 0);
        }
    }

    /// <summary>
    /// Una corrida del trabajo. Devuelve true si el sistema tiene que volver a correrlo: el ajuste sigue encendido y
    /// quedan filas pendientes. El reintento es el del sistema (JobScheduler: espera exponencial desde 30 s, hasta 5 h),
    /// así una fila trabada o sin credencial no hace correr el trabajo en seguida otra vez.
    /// </summary>
    public async Task<bool> CorrerAsync(CancellationToken ct)
    {
        await db.AbrirAsync(ct);   // sin actividad nadie abrió la base; con la app abierta, sólo comprueba
        red.Iniciar();
        if (AjusteDeLaConfiguracion() is null)
            estado.Ajuste = PoliticaDelTrabajoDeFondo.Leer(await db.LeerConfiguracionAsync(ClaveDelAjuste, ct));

        // K2-6 — Con el ajuste apagado no envía, pero avisa de todo lo pendiente.
        var pendientes = (await db.ListarOutboxSinEnviarAsync(ct)).Where(f => f.Estado == EstadoDeFila.Pendiente).ToList();
        var sinCredencial = pendientes.Count;
        if (estado.Ajuste != SegundoPlano.Apagado)
        {
            sinCredencial = 0;
            Dictionary<string, string>? credenciales = null;
            if (estado.Modo != ModoDeSesion.Dispositivo)
            {
                credenciales = new(StringComparer.Ordinal);
                foreach (var dueno in pendientes.Select(f => f.Dueno).Distinct(StringComparer.Ordinal))
                    if (await estado.CredencialAsync(dueno, ct) is { } credencial) credenciales[dueno] = credencial;
                sinCredencial = pendientes.Count(f => !credenciales.ContainsKey(f.Dueno));
            }
            if (pendientes.Count > sinCredencial)
            {
                var r = await sincronizador.PasadaDeFondoAsync(credenciales, ct);
                Bitacora.Log($"fondo: pasada con {r.Enviadas} enviadas, quedan {r.Pendientes} del dueño visible");
                // K3 1 — La credencial que el receptor rechazó (revocada o vencida) se olvida; sus filas quedan pendientes y avisan.
                foreach (var dueno in r.CredencialesRechazadas)
                {
                    await estado.OlvidarAsync(dueno, ct);
                    sinCredencial += pendientes.Count(f => f.Dueno == dueno);
                }
            }
        }

        // Regla 6 — Sin permiso no hay aviso del sistema: Diagnóstico muestra «sin avisos».
        if (avisos.Permitidas) avisos.AvisarPendientes(sinCredencial);
        else if (sinCredencial > 0) Bitacora.Log($"fondo: {sinCredencial} pendientes sin credencial y sin permiso para avisar");

        await db.EscribirConfiguracionAsync(ClaveDeLaUltimaCorrida, DateTimeOffset.UtcNow.ToString("O"), ct);
        var reintentar = PoliticaDelTrabajoDeFondo.DebeProgramarse(estado.Ajuste, (await db.ContarOutboxAsync(ct)).Pendientes);
        if (!reintentar) _ultimo = null;   // el trabajo termina y sale del sistema: la app lo vuelve a programar si hace falta
        Bitacora.Log($"fondo: corrida terminada (sin credencial: {sinCredencial}; {(reintentar ? "vuelve a correr" : "termina")})");
        return reintentar;
    }

    /// <summary>Para Diagnóstico: la hora de la última corrida, o null si nunca corrió.</summary>
    public async Task<DateTimeOffset?> UltimaCorridaAsync(CancellationToken ct = default) =>
        DateTimeOffset.TryParse(await db.LeerConfiguracionAsync(ClaveDeLaUltimaCorrida, ct), out var h) ? h : null;

    /// <summary>El valor resuelto de sync.segundoPlano, o null si la configuración del equipo no cargó (sin actividad).</summary>
    private SegundoPlano? AjusteDeLaConfiguracion()
    {
        var servicio = (servicios.GetService(typeof(ConfiguracionDelEquipo)) as ConfiguracionDelEquipo)?.Servicio;
        var ajuste = servicio?.Obtener([PoliticaDelTrabajoDeFondo.Clave]).Ajustes.FirstOrDefault();
        return ajuste is null ? null
            : PoliticaDelTrabajoDeFondo.Leer(ajuste.Valor.ValueKind == System.Text.Json.JsonValueKind.String ? ajuste.Valor.GetString() : null);
    }
}
