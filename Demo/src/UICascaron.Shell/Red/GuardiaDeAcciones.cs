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
///   contenido activo; lo que el manifiesto pide y no se puede aplicar (relajar, una clase desconocida) queda en la bitácora;
/// - el evaluador recibe además los conjuntos de referencia bajados y los envíos pendientes del usuario. Se leen de la
///   base y se guardan acá: se refrescan al bajar un conjunto, al encolar, cuando cambia el conteo del outbox o la
///   sesión, y una vez por minuto (así una vigencia que vence se nota sola). Mientras no se contaron los pendientes,
///   una acción con OutboxVacio queda bloqueada;
/// - antes de EJECUTAR una acción con OutboxVacio, los pendientes se vuelven a contar en la base
///   (<see cref="EvaluarAlEjecutarAsync"/>): el doble cerrojo no decide con un conteo viejo.
///
/// Los avisos se serializan (<c>_emision</c>): calcular, comparar con lo último emitido y emitir van juntos, para que
/// una evaluación vieja nunca salga después de una nueva.
///
/// La regla vive en la función pura <see cref="EvaluadorDeAcciones.Evaluar(AccionDeclarada, EstadoDeRed, SesionInformada, ContextoDeAcciones)"/>
/// (Core, probada en Core.Tests/Red); esta clase sólo le pasa el estado del momento y avisa cuando algo cambió.
/// </summary>
public sealed class GuardiaDeAcciones : IGuardiaDeAcciones, IDisposable
{
    private readonly Lock _cerrojo = new();
    private readonly Lock _emision = new();
    private readonly PoliticaDeAcciones _deLaApp;
    private readonly AlmacenDeReferencias _referencias;
    private readonly IDb _db;
    private readonly TimeProvider _reloj;
    private readonly ITimer _cadaMinuto;
    private PoliticaDeAcciones _politica;
    private IReadOnlyDictionary<string, EstadoDeConjunto> _conjuntos = new Dictionary<string, EstadoDeConjunto>();
    private int? _pendientes;   // null = todavía no se contaron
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

        // Cambia la red o la sesión: se reevalúa ya y, si algo cambió, se avisa (al contenido, por actions.changed).
        red.Cambio += _ => Avisar();
        sesion.Cambio += _ => { Avisar(); RefrescarEnSegundoPlano(); };   // el dueño visible cambia qué pendientes cuentan
        referencias.Cambio += _ => RefrescarEnSegundoPlano();
        sincronizador.ConteoCambiado += (pendientes, _) => { lock (_cerrojo) _pendientes = pendientes; Avisar(); };
        contenido.Fijado += AplicarManifiesto;
        if (contenido.Directorio is not null) AplicarManifiesto();
        // Cada minuto: relee la base (si una lectura anterior falló, se recupera) y reevalúa las vigencias.
        _cadaMinuto = reloj.CreateTimer(_ => RefrescarEnSegundoPlano(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        RefrescarEnSegundoPlano();

        void AplicarManifiesto()
        {
            var manifiesto = LeerManifiesto(contenido.Directorio);
            var (endurecida, ignoradosDelManifiesto) = _deLaApp.EndurecerDesdeTexto(manifiesto?.Acciones);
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

    public async Task<EvaluacionDeAccion> EvaluarAlEjecutarAsync(string accion)
    {
        var (politica, contexto) = Instantanea();
        var declarada = politica.Buscar(accion) ?? throw new KeyNotFoundException($"La acción «{accion}» no está declarada.");
        if (declarada.Requisitos.OutboxVacio)
        {
            var (pendientes, _) = await _db.ContarOutboxDeAsync(Sesion.DuenoVisible);
            lock (_cerrojo) _pendientes = pendientes;
            contexto = contexto with { PendientesDelOutbox = pendientes };
        }
        return EvaluadorDeAcciones.Evaluar(declarada, Red.Actual.Estado, Sesion.Actual, contexto);
    }

    /// <summary>Lee de la base los conjuntos de referencia y los pendientes del usuario, y reevalúa.</summary>
    public async Task RefrescarAsync()
    {
        try
        {
            var conjuntos = await _referencias.EstadosAsync();
            lock (_cerrojo) _conjuntos = conjuntos;
        }
        catch (Exception ex)
        {
            Bitacora.Error("acciones: leer los conjuntos de referencia", ex);
        }
        try
        {
            var (pendientes, _) = await _db.ContarOutboxDeAsync(Sesion.DuenoVisible);
            lock (_cerrojo) _pendientes = pendientes;
        }
        catch (Exception ex)
        {
            Bitacora.Error("acciones: contar los pendientes", ex);
        }
        Avisar();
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
        // Calcular, comparar y emitir bajo el mismo cerrojo de emisión: el orden de lo emitido es el de lo calculado.
        // Emitir sólo encola en el hilo principal, así que sostener el cerrojo es corto.
        lock (_emision)
        {
            var ahora = EvaluarTodas();
            if (ahora.SequenceEqual(_ultima)) return;   // records: compara por valor
            _ultima = ahora;
            Bitacora.Log("acciones: " + string.Join(", ", ahora.Select(e => $"{e.Accion}={(e.Permitida ? e.QuedaPendiente ? "pendiente" : "sí" : "no")}")));
            Cambio?.Invoke(ahora);
            Emisor.Emitir("actions.changed", new { acciones = ahora });
        }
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
