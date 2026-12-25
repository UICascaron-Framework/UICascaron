using System.Text.Json;
using UICascaron.Core.Auth;
using UICascaron.Core.Contracts;
using UICascaron.Core.Red;
using UICascaron.Core.Sync;
using UICascaron.Shell.Bridge;
using UICascaron.Shell.Data;
using UICascaron.Shell.Red;

namespace UICascaron.Shell.Sync;

/// <summary>
/// K3 2, regla 10 — La red de la automática: la elegida por la persona (sync.setAutomatic), guardada en la base, o la
/// de la app (-p:FcSincronizacionAutomatica). Lo de la persona manda sobre el valor por defecto.
/// </summary>
public sealed class AjustesDeSincronizacion(IDb db, ConfiguracionDelCascaron configuracion)
{
    public const string ClaveDeConfiguracion = "sync.automatica";
    private RedDeLaAutomatica? _elegida;

    public RedDeLaAutomatica Red => _elegida ?? configuracion.SincronizacionAutomatica;

    public async Task CargarAsync(CancellationToken ct = default) =>
        _elegida = PoliticaDeSincronizacion.LeerRed(await db.LeerConfiguracionAsync(ClaveDeConfiguracion, ct));

    public async Task CambiarAsync(RedDeLaAutomatica red, CancellationToken ct = default)
    {
        await db.EscribirConfiguracionAsync(ClaveDeConfiguracion, PoliticaDeSincronizacion.Texto(red), ct);
        _elegida = red;
        Bitacora.Log($"sync: automática {PoliticaDeSincronizacion.Texto(red)} (elegida por la persona)");
    }
}

/// <summary>
/// Propuesta del expediente 0003, §3.2 — La sincronización con comprobante: sync.run, sync.status, sync.setAutomatic y
/// el evento sync.changed. Sube con la pasada de «Enviar ahora» y baja con la de referencias.actualizar, que no cambian;
/// deja el último comprobante por dueño, en la hora del servidor (regla 5), y guarda el desfase entre arranques.
/// </summary>
public sealed class ServicioDeSincronizacion(
    IDb db,
    SincronizadorDelOutbox sincronizador,
    ClienteDelReceptor receptor,
    AlmacenDeReferencias referencias,
    ISesionDelUsuario sesion,
    IMonitorDeRed red,
    EmisorDeEventos emisor,
    RelojDelServidor reloj,
    AjustesDeSincronizacion ajustes,
    ConfiguracionDelCascaron configuracion,
    TimeProvider telefono)
{
    public const string ClaveDelReloj = "sync.reloj";
    public const string PrefijoDelComprobante = "sync.comprobante.";

    /// <summary>
    /// K3 10 — Cada cuánto, como mucho, una pasada automática baja las referencias (bajada automática) o pregunta si
    /// el servidor tiene algo más nuevo (manual). Valor inicial sin medir: el receptor no tiene una consulta sólo por
    /// versión ni ETag en referencias, así que preguntar es bajar el conjunto entero.
    /// </summary>
    public static readonly TimeSpan EsperaEntreBajadasAutomaticas = TimeSpan.FromMinutes(15);

    private readonly SemaphoreSlim _unaSincronizacion = new(1, 1);
    private int _iniciado;
    private DateTimeOffset _ultimaBajadaAutomatica = DateTimeOffset.MinValue;
    private IReadOnlyList<string> _novedades = [];
    private (int? Desfase, DateTimeOffset? Ultima) _guardado;
    private bool _avisoDeHora;

    /// <summary>Antes que el sincronizador: carga la red elegida y el desfase del arranque anterior.</summary>
    public async Task IniciarAsync()
    {
        if (Interlocked.Exchange(ref _iniciado, 1) == 1) return;
        await ajustes.CargarAsync();
        try
        {
            if (await db.LeerConfiguracionAsync(ClaveDelReloj) is { } json)
            {
                var g = JsonSerializer.Deserialize<RelojGuardado>(json);
                if (g is not null)
                    reloj.Restaurar(g.DesfaseMs is { } d ? TimeSpan.FromMilliseconds(d) : null,
                        g.UltimaMs is { } u ? DateTimeOffset.FromUnixTimeMilliseconds(u) : null);
            }
        }
        catch (JsonException ex) { Bitacora.Error("sync: el reloj guardado no se pudo leer", ex); }
        _guardado = (reloj.DesfaseSeg, reloj.UltimaRespuesta);
        _avisoDeHora = reloj.FueraDeUmbral(configuracion.UmbralDeDesfaseSeg);
        reloj.Cambio += AlCambiarElReloj;
        sincronizador.PasadaAutomaticaHecha += () => _ = Task.Run(AlTerminarUnaPasadaAutomaticaAsync);
        Bitacora.Log($"sync: automática {PoliticaDeSincronizacion.Texto(ajustes.Red)}, bajada {configuracion.Bajada}, "
                     + $"desfase {(reloj.DesfaseSeg is { } s ? $"{s} s" : "sin medir")}");
    }

    /// <summary>sync.run — Sube, baja y deja el comprobante. El despachador ya la evaluó como SoloEnLinea.</summary>
    public async Task<Comprobante> EjecutarAsync(bool subir, bool bajar, CancellationToken ct)
    {
        await _unaSincronizacion.WaitAsync(ct);
        try
        {
            var dueno = sesion.DuenoVisible;
            emisor.Emitir("sync.changed", new { enCurso = true, comprobante = await UltimoAsync(dueno, ct) });
            var conServidor = red.Actual.ConServidor;
            var subidas = subir ? (await sincronizador.PasadaAsync(ct, ignorarBackoff: true)).Enviadas : 0;
            List<BajadaDelComprobante> bajadas = [];
            List<string> noBajados = [];
            if (bajar && conServidor)
            {
                var token = await sesion.ObtenerAccessTokenAsync(ct);
                foreach (var conjunto in (await referencias.EstadosAsync(ct)).Keys.Order(StringComparer.Ordinal))
                {
                    var (delServidor, detalle) = await receptor.BajarReferenciaAsync(conjunto, token, ct);
                    if (delServidor is null)
                    {
                        Bitacora.Log($"sync: «{conjunto}» no se bajó ({detalle})");
                        noBajados.Add(conjunto);
                        continue;
                    }
                    var guardado = await referencias.GuardarAsync(conjunto, delServidor, ct);
                    bajadas.Add(new BajadaDelComprobante(conjunto, guardado.Version));
                }
                if (noBajados.Count == 0) _novedades = [];
            }
            var (pendientes, enRevision, otros) = await db.ContarParaComprobanteAsync(dueno, ct);
            var comprobante = Comprobante.Armar(conServidor, subidas, bajadas, noBajados, pendientes, otros, enRevision, reloj.Ahora);
            await db.EscribirConfiguracionAsync(PrefijoDelComprobante + (dueno ?? "dispositivo"), JsonDelContrato.Escribir(comprobante), ct);
            Bitacora.Log($"sync: comprobante {comprobante.Resultado} — subidas {subidas}, bajadas "
                         + $"[{string.Join(", ", bajadas.Select(b => $"{b.Conjunto} v{b.Version}"))}], pendientes {pendientes}, "
                         + $"otros dueños {otros}, en revisión {enRevision}, fin {DateTimeOffset.FromUnixTimeMilliseconds(comprobante.Fin):o} "
                         + $"(hora del servidor){(comprobante.Motivo is { } m ? $": {m}" : "")}");
            emisor.Emitir("sync.changed", new { enCurso = false, comprobante, novedades = NovedadesOVacio() });
            return comprobante;
        }
        finally
        {
            _unaSincronizacion.Release();
        }
    }

    /// <summary>sync.status — Último comprobante del dueño visible, red de la automática y desfase.</summary>
    /// <summary>Para Diagnóstico — El desfase con el servidor en segundos (null sin medir) y la hora de su última respuesta.</summary>
    public (int? DesfaseSeg, DateTimeOffset? UltimaRespuesta, bool FueraDeUmbral) Reloj =>
        (reloj.DesfaseSeg, reloj.UltimaRespuesta, reloj.FueraDeUmbral(configuracion.UmbralDeDesfaseSeg));

    public async Task<object> EstadoAsync(CancellationToken ct) => new
    {
        ultimo = await UltimoAsync(sesion.DuenoVisible, ct),
        automatica = PoliticaDeSincronizacion.Texto(ajustes.Red),
        desfaseSeg = reloj.DesfaseSeg,
        avisoDeHora = reloj.FueraDeUmbral(configuracion.UmbralDeDesfaseSeg) ? "Revisá la hora del teléfono" : null,
        novedades = NovedadesOVacio()
    };

    /// <summary>sync.setAutomatic — "apagada", "wifi" o "wifiYDatos"; otro valor es un error del contenido.</summary>
    public async Task<object> CambiarAutomaticaAsync(string? texto, CancellationToken ct)
    {
        var elegida = PoliticaDeSincronizacion.LeerRed(texto)
                      ?? throw new ArgumentException($"«{texto}» no es una red de la automática: apagada, wifi o wifiYDatos.");
        await ajustes.CambiarAsync(elegida, ct);
        if (elegida != RedDeLaAutomatica.Apagada) sincronizador.Despertar();
        return new { automatica = PoliticaDeSincronizacion.Texto(elegida) };
    }

    private async Task<Comprobante?> UltimoAsync(string? dueno, CancellationToken ct) =>
        await db.LeerConfiguracionAsync(PrefijoDelComprobante + (dueno ?? "dispositivo"), ct) is { } json
            ? JsonDelContrato.Leer<Comprobante>(json)
            : null;

    private IReadOnlyList<string>? NovedadesOVacio() => _novedades.Count > 0 ? _novedades : null;

    /// <summary>
    /// K3 10 — Después de una pasada automática que envió: con -p:FcBajada=automatica, una sincronización entera (con
    /// comprobante); con manual, sólo se pregunta qué versión tiene el servidor y se avisa. Como mucho cada
    /// <see cref="EsperaEntreBajadasAutomaticas"/>.
    /// </summary>
    private async Task AlTerminarUnaPasadaAutomaticaAsync()
    {
        try
        {
            var ahora = telefono.GetUtcNow();
            if (ahora - _ultimaBajadaAutomatica < EsperaEntreBajadasAutomaticas) return;
            _ultimaBajadaAutomatica = ahora;
            if (configuracion.Bajada == ModoDeBajada.Automatica)
            {
                await EjecutarAsync(subir: false, bajar: true, CancellationToken.None);
                return;
            }
            var delTelefono = (await referencias.EstadosAsync()).ToDictionary(e => e.Key, e => e.Value.Version, StringComparer.Ordinal);
            var token = await sesion.ObtenerAccessTokenAsync(CancellationToken.None);
            Dictionary<string, int> delServidor = new(StringComparer.Ordinal);
            foreach (var conjunto in delTelefono.Keys)
                if ((await receptor.BajarReferenciaAsync(conjunto, token, CancellationToken.None)).Conjunto is { } c)
                    delServidor[conjunto] = c.Version;
            var novedades = PoliticaDeSincronizacion.Novedades(delTelefono, delServidor);
            if (novedades.SequenceEqual(_novedades)) return;
            _novedades = novedades;
            if (novedades.Count > 0) Bitacora.Log($"sync: el servidor tiene datos más nuevos de {string.Join(", ", novedades)} (bajada manual)");
            emisor.Emitir("sync.changed", new { enCurso = false, comprobante = await UltimoAsync(sesion.DuenoVisible, CancellationToken.None), novedades = NovedadesOVacio() });
        }
        catch (Exception ex) { Bitacora.Error("sync: bajada automática", ex); }
    }

    /// <summary>
    /// Regla 5 — Guarda el desfase entre arranques (cuando cambia un segundo o más, o cada 5 minutos de respuestas) y
    /// anota en la bitácora cuando pasa el umbral del aviso o vuelve por debajo. Nunca bloquea nada.
    /// </summary>
    private void AlCambiarElReloj()
    {
        var (desfase, ultima) = (reloj.DesfaseSeg, reloj.UltimaRespuesta);
        var fuera = reloj.FueraDeUmbral(configuracion.UmbralDeDesfaseSeg);
        if (fuera != _avisoDeHora)
        {
            _avisoDeHora = fuera;
            Bitacora.Log(fuera
                ? $"reloj: desfase {desfase} s con el servidor, sobre el umbral de {configuracion.UmbralDeDesfaseSeg} s: «Revisá la hora del teléfono»"
                : $"reloj: desfase {desfase} s, de nuevo bajo el umbral");
        }
        if (desfase == _guardado.Desfase && ultima - _guardado.Ultima < TimeSpan.FromMinutes(5)) return;
        if (desfase != _guardado.Desfase) Bitacora.Log($"reloj: desfase con el servidor {desfase} s (última respuesta {ultima:o})");
        _guardado = (desfase, ultima);
        var json = JsonSerializer.Serialize(new RelojGuardado((long?)reloj.Desfase?.TotalMilliseconds, ultima?.ToUnixTimeMilliseconds()));
        _ = Task.Run(async () =>
        {
            try { await db.EscribirConfiguracionAsync(ClaveDelReloj, json); }
            catch (Exception ex) { Bitacora.Error("sync: guardar el reloj", ex); }
        });
    }

    private sealed record RelojGuardado(long? DesfaseMs, long? UltimaMs);
}
