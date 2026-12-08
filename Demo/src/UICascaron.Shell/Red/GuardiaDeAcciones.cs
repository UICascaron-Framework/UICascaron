using UICascaron.Core.Auth;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Contenido;
using UICascaron.Core.Red;
using UICascaron.Shell.Bridge;
using UICascaron.Shell.Data;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Red;

/// <summary>
/// Borrador §7 — El cascarón evalúa la política de acciones con la red y la sesión del momento. El despachador del
/// puente la consulta antes de ejecutar un método que sea una acción; el contenido la pide con actions.policy y
/// recibe actions.changed cuando cambia.
///
/// T1-6 (§6.6 del plan):
/// - la política es la de ESTA app (<see cref="AccionesDeLaApp"/>), con los endurecimientos del manifiesto del
///   contenido activo; lo que el manifiesto pide y no se puede aplicar (relajar, por ejemplo) queda en la bitácora;
/// - el evaluador recibe además los conjuntos de referencia bajados y los envíos pendientes del usuario. Esos datos
///   se leen de la base y se guardan acá: se refrescan cuando se baja un conjunto, cuando cambia el conteo del
///   outbox, cuando se fija el contenido y una vez por minuto (para que una vigencia que vence se note sola).
///
/// La regla vive en la función pura <see cref="EvaluadorDeAcciones.Evaluar(AccionDeclarada, EstadoDeRed, SesionInformada, ContextoDeAcciones)"/>
/// (Core, probada en Core.Tests/Red); esta clase sólo le pasa el estado del momento y avisa cuando algo cambió.
/// </summary>
public sealed class GuardiaDeAcciones : IGuardiaDeAcciones, IDisposable
{
    private readonly Lock _cerrojo = new();
    private readonly PoliticaDeAcciones _deLaApp;
    private readonly AlmacenDeReferencias _referencias;
    private readonly IDb _db;
    private readonly TimeProvider _reloj;
    private readonly ITimer _cadaMinuto;
    private PoliticaDeAcciones _politica;
    private IReadOnlyDictionary<string, EstadoDeConjunto> _conjuntos = new Dictionary<string, EstadoDeConjunto>();
    private int _pendientes;
    private IReadOnlyList<EvaluacionDeAccion> _ultima = [];

    public GuardiaDeAcciones(
        IMonitorDeRed red, ISesionDelUsuario sesion, EmisorDeEventos emisor, AccionesDeLaApp app,
        ContenidoActivo contenido, AlmacenDeReferencias referencias, SincronizadorDelOutbox sincronizador, IDb db, TimeProvider reloj)
    {
        Red = red;
        Sesion = sesion;
        Emisor = emisor;
        var (politica, ignorados) = new PoliticaDeAcciones(app.Acciones).Endurecer(app.Endurecidas);
        _deLaApp = politica;
        foreach (var i in ignorados) Bitacora.Log("acciones: la app pidió y no se aplicó — " + i);
        _politica = _deLaApp;
        _referencias = referencias;
        _db = db;
        _reloj = reloj;
        _ultima = EvaluarTodas();

        // Cambia la red o la sesión: se reevalúa todo y, si algo cambió, se avisa (al contenido, por actions.changed).
        red.Cambio += _ => Avisar();
        sesion.Cambio += s => RefrescarEnSegundoPlano();   // el dueño visible cambia los pendientes que cuentan
        referencias.Cambio += c => RefrescarEnSegundoPlano();
        sincronizador.ConteoCambiado += (pendientes, _) => { lock (_cerrojo) _pendientes = pendientes; Avisar(); };
        contenido.Fijado += AplicarManifiesto;
        if (contenido.Directorio is not null) AplicarManifiesto();
        _cadaMinuto = reloj.CreateTimer(_ => Avisar(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        RefrescarEnSegundoPlano();

        void AplicarManifiesto()
        {
            var manifiesto = LeerManifiesto(contenido.Directorio);
            var (endurecida, ignoradosDelManifiesto) = _deLaApp.Endurecer(manifiesto?.Acciones);
            foreach (var i in ignoradosDelManifiesto) Bitacora.Log("acciones: el manifiesto pidió y no se aplicó — " + i);
            lock (_cerrojo) _politica = endurecida;
            Avisar();
        }
    }

    public IMonitorDeRed Red { get; }
    public ISesionDelUsuario Sesion { get; }
    public EmisorDeEventos Emisor { get; }

    public PoliticaDeAcciones Politica { get { lock (_cerrojo) return _politica; } }

    public event Action<IReadOnlyList<EvaluacionDeAccion>>? Cambio;

    public IReadOnlyList<EvaluacionDeAccion> EvaluarTodas()
    {
        // Una sola lectura del estado para todas: así la lista es coherente consigo misma.
        var (politica, contexto) = Instantanea();
        var red = Red.Actual.Estado;
        var sesion = Sesion.Actual;
        return [.. politica.Acciones.Select(a => EvaluadorDeAcciones.Evaluar(a, red, sesion, contexto))];
    }

    public EvaluacionDeAccion Evaluar(string accion)
    {
        var (politica, contexto) = Instantanea();
        return EvaluadorDeAcciones.Evaluar(
            politica.Buscar(accion) ?? throw new KeyNotFoundException($"La acción «{accion}» no está declarada."),
            Red.Actual.Estado, Sesion.Actual, contexto);
    }

    /// <summary>Lee de la base los conjuntos de referencia y los pendientes del usuario, y reevalúa.</summary>
    public async Task RefrescarAsync()
    {
        try
        {
            var conjuntos = await _referencias.EstadosAsync();
            var (pendientes, _) = await _db.ContarOutboxDeAsync(Sesion.DuenoVisible);
            lock (_cerrojo)
            {
                _conjuntos = conjuntos;
                _pendientes = pendientes;
            }
            Avisar();
        }
        catch (Exception ex)
        {
            Bitacora.Error("acciones: refrescar el contexto", ex);
        }
    }

    public void Dispose() => _cadaMinuto.Dispose();

    // RefrescarAsync captura sus errores: no hace falta esperarla.
    private void RefrescarEnSegundoPlano() => _ = RefrescarAsync();

    private (PoliticaDeAcciones, ContextoDeAcciones) Instantanea()
    {
        lock (_cerrojo) return (_politica, new ContextoDeAcciones(_reloj.GetUtcNow(), _conjuntos, _pendientes));
    }

    private void Avisar()
    {
        var ahora = EvaluarTodas();
        lock (_cerrojo)
        {
            if (ahora.SequenceEqual(_ultima)) return;   // records: compara por valor
            _ultima = ahora;
        }
        Bitacora.Log("acciones: " + string.Join(", ", ahora.Select(e => $"{e.Accion}={(e.Permitida ? e.QuedaPendiente ? "pendiente" : "sí" : "no")}")));
        Cambio?.Invoke(ahora);
        Emisor.Emitir("actions.changed", new { acciones = ahora });
    }

    private static ManifiestoContenido? LeerManifiesto(string? directorio)
    {
        if (directorio is null) return null;
        var archivo = Path.Combine(directorio, ManifiestoContenido.NombreDeArchivo);
        try
        {
            return File.Exists(archivo) ? JsonDelContrato.Leer<ManifiestoContenido>(File.ReadAllText(archivo)) : null;
        }
        catch (Exception ex)
        {
            Bitacora.Error("acciones: leer el manifiesto del contenido activo", ex);
            return null;
        }
    }
}
