using System.Collections.Concurrent;
using UICascaron.Core.Auth;
using UICascaron.Core.Fotos;
using UICascaron.Core.Outbox;
using UICascaron.Core.Red;
using UICascaron.Shell.Bridge;
using UICascaron.Shell.Data;
using UICascaron.Core.Sync;

namespace UICascaron.Shell.Sync;

/// <summary>
/// P5 — Envía el outbox cada vez que hay red, sin depender del momento de la actualización (P13.6, P13.7). Es del
/// cascarón: sigue corriendo aunque el contenido no arranque (pantallas «sin contenido sano» o «actualizá el WebView»).
///
/// Reglas:
///   — idempotente: cada fila lleva su clave; reenviar una ya recibida no duplica;
///   — orden por entidad: una fila trabada (carta muerta) sólo frena a las siguientes de su misma entidad;
///   — backoff exponencial ante fallas de red o del servidor: 5 s, 10 s, 20 s… hasta 10 min, sin límite de intentos;
///   — nada se descarta (P13.7): una fila rechazada queda en carta muerta, visible en Diagnóstico;
///   — folio 038: envía sólo con servidor (IMonitorDeRed: EnLinea o EnLineaMedida, borrador §6) y sólo las filas cuyo
///     dueño es la identidad presente con sesión válida (ISesionDelUsuario, P4). Se despierta al volver EnLinea
///     (reconexión automática, borrador §7) y al volver la sesión a Activa;
///   — camera.capture: una respuesta con fotos manda primero la respuesta y después cada foto, y cuenta como enviada
///     sólo cuando llegaron todas; una foto que falta en el teléfono la manda a carta muerta con su motivo, y las
///     enviadas se borran del teléfono (Core/Outbox/EnvioConFotos.cs);
///   — K2-1, K2-8: si el receptor contesta con «paquete», la fila pasa a Enviada sólo con Completo o CerradoSinAdjunto;
///     con «faltan» vuelve a subir esos adjuntos; Incompleto no cuenta intento (K2-7); los archivos se guardan hasta el
///     Completo y después FcDiasDeLoEnviado días (respuesta 9 del PO). Sin «paquete», lo de antes.
/// </summary>
public sealed class SincronizadorDelOutbox(IDb db, ClienteDelReceptor receptor, EmisorDeEventos emisor, IMonitorDeRed red, ISesionDelUsuario sesion,
    AlmacenDeFotos fotos, ConfiguracionDelCascaron configuracion, AjustesDeSincronizacion ajustes, EstadoDelSegundoPlano segundoPlano)
{
    private static readonly TimeSpan EsperaEntrePasadas = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BackoffInicial = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan BackoffMaximo = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _senal = new(0, 1);
    // Una pasada a la vez: «Enviar ahora» (outbox.sendNow) y el bucle no mandan la misma fila en paralelo.
    private readonly SemaphoreSlim _unaPasada = new(1, 1);
    private int _iniciado;
    // Folio 038 — Volvió el servidor: la próxima pasada no respeta el backoff de las filas (ver Iniciar).
    private volatile bool _reconexion;
    private bool _conServidor;
    private (int, int, int, int, string) _ultimoConteo = (-1, -1, -1, -1, "");
    // 02 §2.8 — Las filas que están saliendo ahora (clave → dueño): «enviando» en outbox.items, .status y .changed.
    private readonly ConcurrentDictionary<string, string?> _enviando = new(StringComparer.Ordinal);

    /// <summary>Cambió el conteo (pendientes, en carta muerta). La pantalla de contenido muestra la carta muerta (P5).</summary>
    public event Action<int, int>? ConteoCambiado;

    /// <summary>ADR-0005, K2-2 — Terminó una pasada (ya liberada): es un punto seguro para la configuración.</summary>
    public event Action? PasadaTerminada;

    /// <summary>
    /// K3 10 — Terminó una pasada automática que envió (la red de la automática lo permitía y había servidor). La
    /// sincronización la usa para bajar las referencias con -p:FcBajada=automatica o para mirar si hay algo nuevo.
    /// </summary>
    public event Action? PasadaAutomaticaHecha;

    /// <summary>
    /// Arranca el bucle (una sola vez) y se suscribe a la red y a la sesión. El evento network.changed ya no lo emite
    /// el sincronizador: lo emite el monitor de red (Shell/Red/MonitorDeRed.cs).
    /// </summary>
    public void Iniciar()
    {
        if (Interlocked.Exchange(ref _iniciado, 1) == 1) return;

        // camera.capture — Fotos huérfanas: el contenido tiene los ids de las sueltas sólo en la memoria de la página, así
        // que las que quedaron de antes de este arranque ya no tienen quién las nombre. Las adjuntadas a una fila no se tocan.
        var arranque = DateTimeOffset.UtcNow;
        // También las carpetas de envío de antes del arranque sin una fila sin enviar (fila que no llegó a guardarse, o
        // enviada sin que se borrara su carpeta). Las de filas pendientes o en carta muerta se conservan.
        _ = Task.Run(async () =>
        {
            try
            {
                // Las que nombra un documento del contenido (un borrador con sus fotos) se conservan: el borrador
                // sobrevive al cierre de la app, también al que hace el sistema con la cámara abierta.
                var nombradas = FotosNombradas.Todas(await db.LeerConfiguracionAsync(FotosNombradas.ClaveDeConfiguracion));
                var borradas = fotos.LimpiarSueltas(arranque, nombradas);
                if (borradas > 0) Bitacora.Log($"cámara: {borradas} foto(s) sin usar de antes de este arranque, borradas");
                var sinEnviar = (await db.ListarOutboxSinEnviarAsync()).Select(f => f.ClaveIdempotencia);
                var carpetas = fotos.LimpiarEnvios(sinEnviar, arranque);
                if (carpetas > 0) Bitacora.Log($"cámara: {carpetas} carpeta(s) de envío sin fila pendiente, borradas");
                LimpiarLoEnviado();
            }
            catch (Exception ex) { Bitacora.Error("cámara: limpieza de fotos sueltas", ex); }
        });

        // Reconexión automática (borrador §7 «al volver EnLinea»): al pasar de sin servidor a con servidor, la pasada
        // sale ya y sin esperar el backoff de cada fila. Ese backoff era por una falla de red que el monitor acaba de
        // dar por resuelta con su chequeo de salud.
        _conServidor = red.Actual.ConServidor;
        red.Cambio += estado =>
        {
            var antes = _conServidor;
            _conServidor = estado.ConServidor;
            if (!estado.ConServidor) return;
            if (!antes)
            {
                _reconexion = true;
                Bitacora.Log("outbox: volvió el servidor; se envía lo pendiente");
            }
            Despertar();
        };
        sesion.Cambio += s => { if (s.Estado == EstadoDeSesion.Activa) Despertar(); };

        _ = Task.Run(BucleAsync);
    }

    /// <summary>Pide una pasada ya (se encoló algo o volvió la red).</summary>
    public void Despertar()
    {
        if (_senal.CurrentCount == 0)
        {
            try { _senal.Release(); }
            catch (SemaphoreFullException) { /* ya había una pasada pedida */ }
        }
    }

    private async Task BucleAsync()
    {
        while (true)
        {
            try
            {
                await PasadaAsync(CancellationToken.None, automatica: true);
            }
            catch (Exception ex)
            {
                Bitacora.Error("sincronizador", ex);
            }
            await _senal.WaitAsync(EsperaEntrePasadas);
        }
    }

    /// <summary>
    /// Una pasada: envía lo que toca enviar ahora y avisa al contenido si cambió el conteo. Devuelve cuántas filas
    /// salieron y el conteo visible después (lo usa outbox.sendNow, «Enviar ahora»).
    /// </summary>
    /// <param name="ignorarBackoff">«Enviar ahora» o reconexión: sale también lo que esperaba su próximo intento.</param>
    /// <param name="automatica">
    /// La del bucle o la reconexión: envía sólo si la red de la automática lo permite (K3 2, -p:FcSincronizacionAutomatica
    /// o lo que eligió la persona con sync.setAutomatic). El botón (outbox.sendNow, sync.run) no la pasa: siempre anda.
    /// </param>
    public async Task<ResultadoDePasada> PasadaAsync(CancellationToken ct, bool ignorarBackoff = false, bool automatica = false)
    {
        await _unaPasada.WaitAsync(ct);
        var envioSola = false;
        try
        {
            var enviadas = 0;
            var estado = red.Actual;
            if (estado.ConServidor && (!automatica || PoliticaDeSincronizacion.EnviaSola(ajustes.Red, estado.Estado)))
            {
                envioSola = automatica;
                if (_reconexion) { _reconexion = false; ignorarBackoff = true; }
                foreach (var fila in await ElegirParaEnviarAsync(ct, ignorarBackoff))
                    if (await EnviarAsync(fila, ct) == ResultadoDeEnvio.Aceptada) enviadas++;
            }
            var (pendientes, rechazadas) = await AvisarSiCambioAsync(ct);
            return new ResultadoDePasada(enviadas, pendientes, rechazadas);
        }
        finally
        {
            _unaPasada.Release();
            PasadaTerminada?.Invoke();
            if (envioSola) PasadaAutomaticaHecha?.Invoke();
        }
    }

    /// <summary>
    /// ADR-0004, K2-6; D1 — La pasada del trabajo de fondo (Sync/TrabajoDeFondo.cs), sin pantalla y sin la sesión de la
    /// persona. Con <paramref name="credenciales"/> null (modo Dispositivo) salen todas las filas, sin token; con cuenta,
    /// sólo las de los dueños que tienen credencial del teléfono, cada una con la suya (K3 1). La red ya la exige el
    /// sistema con la condición del trabajo; una falla cuenta el backoff como en cualquier pasada.
    /// </summary>
    public async Task<ResultadoDePasada> PasadaDeFondoAsync(IReadOnlyDictionary<string, string>? credenciales, CancellationToken ct)
    {
        await _unaPasada.WaitAsync(ct);
        try
        {
            var enviadas = 0;
            var credencialesRechazadas = new HashSet<string>(StringComparer.Ordinal);
            Func<FilaDeOutbox, bool> puede = credenciales is null ? _ => true : f => credenciales.ContainsKey(f.Dueno);
            foreach (var fila in await ElegirParaEnviarAsync(ct, ignorarBackoff: false, puede))
            {
                if (credencialesRechazadas.Contains(fila.Dueno)) continue;   // su credencial ya no sirve: espera a su dueño
                if (await EnviarAsync(fila, ct, credenciales ?? SinCredenciales, credencialesRechazadas) == ResultadoDeEnvio.Aceptada) enviadas++;
            }
            var (pendientes, rechazadas) = await AvisarSiCambioAsync(ct);
            return new ResultadoDePasada(enviadas, pendientes, rechazadas) { CredencialesRechazadas = credencialesRechazadas };
        }
        finally
        {
            _unaPasada.Release();
            PasadaTerminada?.Invoke();
        }
    }

    private static readonly IReadOnlyDictionary<string, string> SinCredenciales = new Dictionary<string, string>();

    /// <summary>La primera fila pendiente de cada entidad, si su entidad no está trabada y ya pasó su backoff.</summary>
    private async Task<IReadOnlyList<FilaDeOutbox>> ElegirParaEnviarAsync(CancellationToken ct, bool ignorarBackoff,
        Func<FilaDeOutbox, bool>? puede = null)
    {
        puede ??= f => sesion.PuedeEnviarFilaDe(f.Dueno);
        var sinEnviar = await db.ListarOutboxSinEnviarAsync(ct);   // ordenadas por Id: el orden en que se encolaron
        var ahora = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var elegidas = new List<FilaDeOutbox>();
        var vistas = new HashSet<string>(StringComparer.Ordinal);

        // P4 — Las filas de otro dueño, o sin sesión válida, ni se miran: quedan esperando a su dueño. Se filtran ANTES
        // del orden por entidad, para que una fila ajena no trabe a nadie.
        // Decisión 2 de la presidencia (el PO, 20/12/2026) — La anulación sale DESPUÉS de la original: mientras la
        // original esté pendiente, espera. En carta muerta, rechazada, enviada o fuera del teléfono, sale.
        var estadoPorClave = sinEnviar.ToDictionary(f => f.ClaveIdempotencia, f => f.Estado.ToString(), StringComparer.Ordinal);
        foreach (var fila in sinEnviar.Where(puede))
        {
            if (fila.Accion == AnulacionDeEnvio.Accion
                && !AnulacionDeEnvio.PuedeSalir(estadoPorClave.GetValueOrDefault(AnulacionDeEnvio.OriginalDe(fila.ClaveIdempotencia))))
                continue;
            // La primera fila sin enviar de cada entidad decide: si está en carta muerta, la entidad queda trabada;
            // si está pendiente, es la única de su entidad que puede salir en esta pasada.
            if (!vistas.Add(fila.Entidad)) continue;
            if (fila.Estado == EstadoDeFila.Pendiente && (ignorarBackoff || fila.ProximoIntentoEn <= ahora)) elegidas.Add(fila);
        }
        return elegidas;
    }

    /// <param name="credenciales">Sólo el trabajo de fondo: el token de la fila es la credencial del teléfono de su
    /// dueño (null en modo Dispositivo), sin pasar por la sesión.</param>
    /// <param name="credencialesRechazadas">Sólo el trabajo de fondo: los dueños cuya credencial el receptor rechazó.</param>
    private async Task<ResultadoDeEnvio?> EnviarAsync(FilaDeOutbox fila, CancellationToken ct, IReadOnlyDictionary<string, string>? credenciales = null,
        ISet<string>? credencialesRechazadas = null)
    {
        // Corrector E03 — La fila se eligió al principio de la pasada; la sesión pudo cambiar después (cierre, otra
        // cuenta). Justo antes de enviar se vuelve a validar el dueño y se toma SU token, juntos y bajo el cerrojo de la
        // sesión. Si ya no corresponde, la fila no sale ni cuenta un intento: espera a su dueño.
        string? token = null;
        if (credenciales is not null)
            token = credenciales.GetValueOrDefault(fila.Dueno);
        else if (sesion.Actual.Modo != ModoDeSesion.Dispositivo)   // con cuenta: Api u Oidc (ADR-0002)
        {
            token = await sesion.ObtenerAccessTokenParaAsync(fila.Dueno, ct);
            if (token is null)
            {
                Bitacora.Log($"outbox: {fila.ClaveIdempotencia} no sale ahora (su dueño no tiene sesión válida)");
                return null;
            }
        }

        _enviando[fila.ClaveIdempotencia] = fila.Dueno;
        await AvisarSiCambioAsync(ct, ClaveVisible(fila));
        TramoDeEnvio tramo;
        var credencialRechazada = false;
        try
        {
            // El PO, 21/12/2026, K3 1 — Con cuenta, el trabajo de fondo sube con la credencial del teléfono
            // («Authorization: Equipo …»), nunca con el token de la sesión.
            if (credenciales is not null && token is not null)
                (tramo, credencialRechazada) = await EnviarConCredencialAsync(fila, token, ct);
            else tramo = await EnviarConSusFotosAsync(fila, token, ct);
        }
        catch { _enviando.TryRemove(fila.ClaveIdempotencia, out _); throw; }
        if (credencialRechazada)
        {
            // K3 1 y K2-7 — Un 401 o un 403 a la credencial no es culpa de la fila: queda como estaba, pendiente, sin
            // contar un intento ni ir a carta muerta. El trabajo de fondo olvida la credencial y avisa.
            _enviando.TryRemove(fila.ClaveIdempotencia, out _);
            credencialesRechazadas?.Add(fila.Dueno);
            await AvisarSiCambioAsync(ct, ClaveVisible(fila));
            Bitacora.Log($"outbox: {fila.ClaveIdempotencia} no sale ahora (el receptor rechazó la credencial del teléfono: {tramo.Detalle})");
            return null;
        }
        var (resultado, detalle) = tramo;
        // K2-7 — Un paquete incompleto no es una falla: no cuenta un intento. El detalle queda a la vista (Diagnóstico).
        if (EnvioConFotos.CuentaIntento(resultado)) fila.Intentos++;
        fila.UltimoError = resultado == ResultadoDeEnvio.Aceptada ? null : detalle;

        switch (resultado)
        {
            case ResultadoDeEnvio.Aceptada:
                fila.Estado = EstadoDeFila.Enviada;
                fila.EnviadaEn = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                break;
            case ResultadoDeEnvio.Rechazada:
                fila.Estado = EstadoDeFila.Rechazada;
                break;
            case ResultadoDeEnvio.EnRevision:
                // K3 3 — Final: el servidor la tiene y decide el administrador. No se reintenta ni va a carta muerta.
                fila.Estado = EstadoDeFila.EnRevision;
                fila.EnviadaEn = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                fila.UltimoError = null;
                break;
            case ResultadoDeEnvio.Incompleto:
                // K2-8 — Sigue pendiente: la próxima pasada pregunta de nuevo y sube lo que el servidor diga que falta.
                fila.ProximoIntentoEn = DateTimeOffset.UtcNow.Add(BackoffInicial).ToUnixTimeMilliseconds();
                break;
            default:
                var espera = TimeSpan.FromTicks(Math.Min(BackoffMaximo.Ticks, BackoffInicial.Ticks << Math.Min(fila.Intentos - 1, 16)));
                fila.ProximoIntentoEn = DateTimeOffset.UtcNow.Add(espera).ToUnixTimeMilliseconds();
                break;
        }

        try { await db.ActualizarFilaAsync(fila, ct); }
        finally { _enviando.TryRemove(fila.ClaveIdempotencia, out _); }
        await AvisarSiCambioAsync(ct, ClaveVisible(fila));
        Bitacora.Log($"outbox: {fila.ClaveIdempotencia} intento {fila.Intentos} → {fila.Estado} ({detalle})");
        if (fila.Accion == AnulacionDeEnvio.Accion && resultado == ResultadoDeEnvio.Aceptada)
            Bitacora.Log($"outbox: anulación de {AnulacionDeEnvio.OriginalDe(fila.ClaveIdempotencia)} ({CuerpoDeAnulacion.Leer(fila.Payload)?.Codigo}) enviada ({string.Join(' ', detalle.Split(' ').Take(2))})");
        // camera.capture — Las fotos de una fila enviada (sus marcas) se borran DESPUÉS de guardarla: si la app se corta
        // antes, el próximo intento ve las fotos como enviadas y no la manda a carta muerta.
        // K2-1, respuesta 9 del PO — Con paquete (Completo o CerradoSinAdjunto), la carpeta se guarda los días de lo enviado
        // y después se borra; sin paquete (receptor con la pieza apagada), se borra ya, como antes.
        // K3 3 — Los de una fila en revisión se guardan como los de una enviada con paquete, con o sin paquete.
        if (fila.Estado == EstadoDeFila.EnRevision || fila.Estado == EstadoDeFila.Enviada && tramo.Paquete is not null)
        {
            try
            {
                fotos.MarcarCompleto(fila.ClaveIdempotencia, DateTimeOffset.UtcNow);
                LimpiarLoEnviado();
            }
            catch (Exception ex) { Bitacora.Error($"cámara: guardar lo enviado de {fila.ClaveIdempotencia}", ex); }
        }
        else if (fila.Estado == EstadoDeFila.Enviada)
        {
            try { fotos.BorrarEnvio(fila.ClaveIdempotencia); }
            catch (Exception ex) { Bitacora.Error($"cámara: borrar las fotos enviadas de {fila.ClaveIdempotencia}", ex); }
        }
        return resultado;
    }

    /// <summary>
    /// camera.capture — Una respuesta con fotos (envio.fotos) sale con la regla de Core/Outbox/EnvioConFotos.cs; el
    /// resto de las filas, igual que siempre.
    /// </summary>
    /// <summary>Respuesta 9 del PO — Borra lo enviado con paquete completo de hace más de FcDiasDeLoEnviado días.</summary>
    private void LimpiarLoEnviado()
    {
        var borradas = fotos.LimpiarCompletos(DateTimeOffset.UtcNow, configuracion.DiasDeLoEnviado);
        if (borradas > 0) Bitacora.Log($"cámara: {borradas} carpeta(s) enviada(s) hace más de {configuracion.DiasDeLoEnviado} día(s), borradas");
    }

    /// <summary>
    /// El PO, 21/12/2026, K3 1 — Lo mismo que <see cref="EnviarConSusFotosAsync"/>, con la credencial del teléfono en cada
    /// pedido. Si el receptor contesta 401 o 403 a cualquiera de ellos, la credencial se revocó o venció.
    /// </summary>
    private async Task<(TramoDeEnvio Tramo, bool CredencialRechazada)> EnviarConCredencialAsync(FilaDeOutbox fila, string credencial, CancellationToken ct)
    {
        var rechazada = false;
        TramoDeEnvio Mirar(TramoDeEnvio t)
        {
            if (PoliticaDelTrabajoDeFondo.CredencialRechazada(t.Codigo)) rechazada = true;
            return t;
        }
        var ids = fila.Accion == ClienteDelReceptor.AccionCrearRespuesta ? EnvioConFotos.FotosDe(fila.Payload) : [];
        if (ids.Count == 0) return (Mirar(await receptor.EnviarConCredencialAsync(fila, credencial, ct)), rechazada);
        var tramo = await EnvioConFotos.EnviarAsync(
            fila.ClaveIdempotencia, ids, fotos,
            async c => Mirar(await receptor.EnviarConCredencialAsync(fila, credencial, c)),
            async (id, jpeg, c) => Mirar(await receptor.EnviarFotoConCredencialAsync(fila.ClaveIdempotencia, id, jpeg, credencial, c)),
            ct,
            async (id, bytes, c) => await receptor.SubirReanudableConCredencialAsync(fotos, fila.ClaveIdempotencia, id,
                AlmacenDeFotos.TipoDeFoto, bytes, credencial, c) is { } t ? Mirar(t) : null,
            // Con la credencial rechazada, lo parcial no se descarta: la fila sigue pendiente.
            (id, c) => rechazada ? Task.CompletedTask : receptor.DescartarSubidaConCredencialAsync(fila.ClaveIdempotencia, id, credencial, c));
        return (tramo, rechazada);
    }

    private async Task<TramoDeEnvio> EnviarConSusFotosAsync(FilaDeOutbox fila, string? token, CancellationToken ct)
    {
        var ids = fila.Accion == ClienteDelReceptor.AccionCrearRespuesta ? EnvioConFotos.FotosDe(fila.Payload) : [];
        if (ids.Count == 0) return await receptor.EnviarAsync(fila, token, ct);

        return await EnvioConFotos.EnviarAsync(
            fila.ClaveIdempotencia, ids, fotos,
            c => receptor.EnviarAsync(fila, token, c),
            (id, jpeg, c) => receptor.EnviarFotoAsync(fila.ClaveIdempotencia, id, jpeg, token, c),
            ct,
            // ADR-0004, K2-12 — Debajo del PUT de cada adjunto: por partes si su tipo está activado y supera una parte.
            (id, bytes, c) => receptor.SubirReanudableAsync(fotos, fila.ClaveIdempotencia, id, AlmacenDeFotos.TipoDeFoto, bytes, token, c),
            (id, c) => receptor.DescartarSubidaAsync(fila.ClaveIdempotencia, id, token, c));
    }

    /// <summary>
    /// Avisa si cambió el conteo o, con <paramref name="claves"/>, siempre: esas filas cambiaron de estado (02 §2.8).
    /// </summary>
    private async Task<(int Pendientes, int Rechazadas)> AvisarSiCambioAsync(CancellationToken ct, IReadOnlyList<string>? claves = null)
    {
        // P4 — Sólo las filas del dueño visible: las de otra identidad no se muestran.
        var conteo = await db.ContarOutboxDeAsync(sesion.DuenoVisible, ct);
        var enviando = EnviandoDe(sesion.DuenoVisible);
        var (otros, fondo) = await OtrosYSegundoPlanoAsync(ct);
        if ((conteo.Pendientes, conteo.Rechazadas, enviando, otros, fondo) == _ultimoConteo && claves is null) return conteo;
        if ((conteo.Pendientes, conteo.Rechazadas) != (_ultimoConteo.Item1, _ultimoConteo.Item2))
            ConteoCambiado?.Invoke(conteo.Pendientes, conteo.Rechazadas);
        _ultimoConteo = (conteo.Pendientes, conteo.Rechazadas, enviando, otros, fondo);
        // Puente 2.5.0 — «enviando» y «claves» son campos opcionales nuevos (cambio menor). Puente 2.9.0 — «otrosDuenos»
        // (K3 4) y «segundoPlano» (K2-6), también opcionales.
        emisor.Emitir("outbox.changed", new
        {
            pendientes = conteo.Pendientes, rechazadas = conteo.Rechazadas, enviando, claves = claves ?? [], otrosDuenos = otros, segundoPlano = fondo
        });
        return conteo;
    }

    /// <summary>
    /// Puente 2.9.0 — Las filas pendientes de otros dueños (K3 4, sin datos de ellas) y lo que hace el trabajo de fondo
    /// con las del dueño visible (K2-6): los dos campos nuevos de outbox.status y outbox.changed.
    /// </summary>
    public async Task<(int OtrosDuenos, string SegundoPlano)> OtrosYSegundoPlanoAsync(CancellationToken ct)
    {
        var otros = await db.ContarPendientesDeOtrosAsync(sesion.DuenoVisible, ct);
        return (otros, PoliticaDelTrabajoDeFondo.Texto(await segundoPlano.DecisionAsync(sesion.DuenoVisible, ct)));
    }

    /// <summary>P4 — La clave de la fila va en outbox.changed sólo si la fila es del dueño visible.</summary>
    private string[]? ClaveVisible(FilaDeOutbox fila) =>
        sesion.DuenoVisible is not { } dueno || fila.Dueno == dueno ? [fila.ClaveIdempotencia] : null;

    /// <summary>02 §2.8 — Cuántas filas del dueño visible están saliendo ahora (todas, sin dueño visible).</summary>
    public int EnviandoDe(string? dueno) => _enviando.Count(e => dueno is null || e.Value == dueno);

    /// <summary>
    /// outbox.items (puente 2.5.0, 02 §2.8) — Sin <paramref name="claves"/>, las filas del dueño visible que no
    /// terminaron y las enviadas o en revisión de las últimas 24 h; con ellas, sólo esas (las que no son del dueño
    /// visible, o ya no tienen recibo, no aparecen).
    /// </summary>
    public async Task<IReadOnlyList<EstadoDeEnvio>> EstadosAsync(IReadOnlyCollection<string>? claves, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var desde = ahora.Subtract(EstadosDeEnvio.DuracionDelRecibo).ToUnixTimeMilliseconds();
        var dueno = sesion.DuenoVisible;
        var pedidas = claves is null ? null : new HashSet<string>(claves, StringComparer.Ordinal);
        var filas = await db.ListarOutboxParaEstadosAsync(desde, ct);
        // 02 §2.9 — La fila de una anulación no es un envío propio: se informa como «anulada» de su original.
        var anulaciones = filas.Where(f => f.Accion == AnulacionDeEnvio.Accion)
            .ToDictionary(f => AnulacionDeEnvio.OriginalDe(f.ClaveIdempotencia), StringComparer.Ordinal);
        return filas
            .Where(f => f.Accion != AnulacionDeEnvio.Accion)
            .Where(f => EstadosDeEnvio.Corresponde(f.Dueno, dueno, f.ClaveIdempotencia, pedidas))
            .Select(f =>
            {
                var estado = f.Estado.ToString();
                var terminada = f.Estado is EstadoDeFila.Enviada or EstadoDeFila.EnRevision;
                return EstadosDeEnvio.Desde(f.ClaveIdempotencia, estado, f.Intentos, f.EnviadaEn, f.UltimoError,
                    _enviando.ContainsKey(f.ClaveIdempotencia),
                    EstadosDeEnvio.AdjuntosDe(f.ClaveIdempotencia, EnvioConFotos.FotosDe(f.Payload), fotos, terminada))
                    with { Anulada = anulaciones.TryGetValue(f.ClaveIdempotencia, out var a)
                        ? AnulacionDeEnvio.Informar(a.Payload, a.Estado is EstadoDeFila.Enviada or EstadoDeFila.EnRevision) : null };
            })
            .ToArray();
    }

    /// <summary>
    /// outbox.anular (puente 2.7.0, 02 §2.9; el PO, 20/12/2026) — Anula el envío <paramref name="clave"/> del dueño
    /// visible: la original no se toca ni se borra; la anulación entra como una fila más, con el dueño de la original
    /// (sale con su token), y el sincronizador la manda después de ella. Repetida no cambia nada; con el mismo motivo y
    /// <paramref name="reemplazadaPor"/> nuevo se completa y vuelve a salir. El sistema no controla si la persona sigue
    /// presente: queda la traza (quién, cuándo, motivo y reemplazo).
    /// </summary>
    public async Task<AnulacionDelEnvio> AnularAsync(string clave, MotivoDeAnulacion motivo, string? reemplazadaPor, CancellationToken ct)
    {
        AnulacionDeEnvio.Validar(clave, motivo, reemplazadaPor);
        var original = await db.ObtenerFilaDeOutboxAsync(clave, ct);
        // P4 — La de otro dueño es como si no existiera, igual que en outbox.items.
        if (original is null || original.Accion == AnulacionDeEnvio.Accion
            || !EstadosDeEnvio.Corresponde(original.Dueno, sesion.DuenoVisible, clave, null))
            throw new ArgumentException($"No hay un envío con la clave «{clave}».");

        var claveDeAnulacion = AnulacionDeEnvio.ClaveDe(clave);
        var fila = await db.ObtenerFilaDeOutboxAsync(claveDeAnulacion, ct);
        var previa = CuerpoDeAnulacion.Leer(fila?.Payload);
        var decision = AnulacionDeEnvio.Decidir(previa, motivo, reemplazadaPor);
        if (decision == DecisionDeAnulacion.Repetida)
            return AnulacionDeEnvio.Informar(fila!.Payload, fila.Estado is EstadoDeFila.Enviada or EstadoDeFila.EnRevision)!;

        var cuerpo = decision == DecisionDeAnulacion.Completa
            ? previa! with { ReemplazadaPor = reemplazadaPor }
            : new CuerpoDeAnulacion(motivo.Codigo, motivo.Texto, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), reemplazadaPor,
                Firma: original.Dueno.Length == 0 ? "dispositivo" : original.Dueno);
        if (fila is null)
        {
            fila = new FilaDeOutbox
            {
                ClaveIdempotencia = claveDeAnulacion,
                Dueno = original.Dueno,
                Accion = AnulacionDeEnvio.Accion,
                Entidad = $"anulaciones/{clave}",
                VersionPayload = 1,
                VersionContenido = original.VersionContenido,
                EncuestaId = original.EncuestaId,
                VersionDefinicion = original.VersionDefinicion,
                Payload = cuerpo.Escribir(),
                Estado = EstadoDeFila.Pendiente
            };
            if (!await db.GuardarFilaDeOutboxAsync(fila, ct)) throw new InvalidOperationException("La anulación ya estaba en cola.");
        }
        else
        {
            // Completa: la misma fila, con reemplazadaPor, vuelve a salir (el receptor la toma como completado: 200).
            fila.Payload = cuerpo.Escribir();
            fila.Estado = EstadoDeFila.Pendiente;
            fila.EnviadaEn = null;
            fila.ProximoIntentoEn = 0;
            await db.ActualizarFilaAsync(fila, ct);
        }
        Bitacora.Log($"outbox: anulación de {clave} ({motivo.Codigo}) en cola");
        await AvisarSiCambioAsync(ct, [clave]);
        Despertar();
        return AnulacionDeEnvio.Informar(fila.Payload, enviada: false)!;
    }

    /// <summary>
    /// outbox.datos (02 §2.9) — La carga de la fila <paramref name="clave"/> del dueño visible, para abrir la nueva con
    /// los datos de la anulada; null si el teléfono ya no la tiene. Hoy el outbox no borra filas: la carga queda mientras
    /// la app tenga sus datos (se pierde al desinstalar o borrar los datos de la app).
    /// </summary>
    public async Task<System.Text.Json.JsonElement?> DatosAsync(string clave, CancellationToken ct)
    {
        var fila = await db.ObtenerFilaDeOutboxAsync(clave, ct);
        if (fila is null || fila.Accion == AnulacionDeEnvio.Accion || string.IsNullOrEmpty(fila.Payload)
            || !EstadosDeEnvio.Corresponde(fila.Dueno, sesion.DuenoVisible, clave, null))
            return null;
        using var documento = System.Text.Json.JsonDocument.Parse(fila.Payload);
        return documento.RootElement.Clone();
    }
}

/// <summary>Lo que dejó una pasada del sincronizador: filas aceptadas y conteo visible después.</summary>
public sealed record ResultadoDePasada(int Enviadas, int Pendientes, int Rechazadas)
{
    /// <summary>El PO, 21/12/2026, K3 1 — Los dueños cuya credencial del teléfono rechazó el receptor (401 o 403).</summary>
    public IReadOnlyCollection<string> CredencialesRechazadas { get; init; } = [];
}
