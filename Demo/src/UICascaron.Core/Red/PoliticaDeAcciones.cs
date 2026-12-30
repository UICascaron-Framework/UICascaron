using UICascaron.Core.Auth;

namespace UICascaron.Core.Red;

/// <summary>Borrador §7 — Cómo se comporta una acción del negocio según la red.</summary>
/// <remarks>
/// Se serializa por nombre (camelCase): el orden del enum no es el orden de rigor. El rigor lo da
/// <see cref="PoliticaDeAcciones.Rigor"/>, que es lo que usa «endurecer».
/// </remarks>
public enum ClaseDeAccion
{
    /// <summary>Se ejecuta siempre (con o sin red).</summary>
    SoloLocal,

    /// <summary>Se guarda en el outbox y sale cuando haya red y sesión válida (P4, P5).</summary>
    Encolable,

    /// <summary>Sin servidor se bloquea con motivo: botón deshabilitado + por qué.</summary>
    SoloEnLinea,

    /// <summary>Sólo con WiFi: con red medida también se bloquea.</summary>
    SoloWiFi,

    /// <summary>
    /// T1-6, §6.6 del plan — Encolable mientras los datos de referencia que declara (<see cref="RequisitosDeAccion.DatosVigentes"/>)
    /// se hayan bajado hace menos de su plazo; si alguno venció o falta, se bloquea con motivo.
    /// </summary>
    EncolableConDatosVigentes
}

/// <summary>Un conjunto de datos de referencia que la acción necesita vigente: bajado hace menos de <paramref name="Maxima"/>.</summary>
/// <param name="Conjunto">Id del conjunto («plan», «zonas»…), el mismo con que se baja (referencias.actualizar).</param>
public sealed record VigenciaRequerida(string Conjunto, TimeSpan Maxima);

/// <summary>
/// T1-6 — Condiciones de una acción, además de su clase. Valen para cualquier clase.
/// </summary>
/// <param name="DatosVigentes">Conjuntos de referencia que tienen que estar bajados y vigentes (faltante 2 de §6.6).
/// Sus versiones quedan registradas en lo que la acción envía (faltante 3).</param>
/// <param name="OutboxVacio">La acción sólo se permite sin envíos pendientes del usuario, como el «terminé» de una jornada
/// (faltante 4).</param>
public sealed record RequisitosDeAccion(IReadOnlyList<VigenciaRequerida>? DatosVigentes = null, bool OutboxVacio = false)
{
    public static RequisitosDeAccion Ninguno { get; } = new();

    public IReadOnlyList<VigenciaRequerida> Vigencias => DatosVigentes ?? [];
}

/// <summary>
/// Una acción del negocio declarada con su clase y los métodos del puente que la ejecutan. El cascarón evalúa la
/// acción (DISENO §4): el contenido deshabilita el botón, y el despachador del puente rechaza el método si la
/// acción no está permitida (CodigosDeError.AccionBloqueada).
/// </summary>
/// <param name="Id">Estable; dominio en español («documentos.guardar»).</param>
/// <param name="Clase">Borrador §7.</param>
/// <param name="MetodosDelPuente">Qué filas de la tabla de métodos la ejecutan. Las acciones de la app van vacías:
/// se ejecutan con <c>acciones.ejecutar</c>, que dice su id en los parámetros.</param>
/// <param name="Descripcion">Para quien lee la tabla y para el diagnóstico.</param>
/// <param name="Requiere">Condiciones además de la clase (T1-6). Null = ninguna.</param>
public sealed record AccionDeclarada(
    string Id, ClaseDeAccion Clase, IReadOnlyList<string> MetodosDelPuente, string Descripcion, RequisitosDeAccion? Requiere = null)
{
    public RequisitosDeAccion Requisitos => Requiere ?? RequisitosDeAccion.Ninguno;
}

/// <summary>
/// Las acciones que trae el framework: las de sus propios métodos del puente. Cada app suma las de su negocio
/// (<see cref="PoliticaDeAcciones"/>).
/// </summary>
public static class AccionesDelFramework
{
    /// <summary>La acción de ingresar con la cuenta: tiene reglas propias en el evaluador (DISENO §4.3).</summary>
    public const string Ingresar = "sesion.ingresar";

    /// <summary>«Enviar ahora»: fuerza una pasada del sincronizador.</summary>
    public const string EnviarAhora = "outbox.enviarAhora";

    /// <summary>ADR-0004 — «Sincronizar»: sube y baja con comprobante (sync.run).</summary>
    public const string Sincronizar = "sync.sincronizar";

    /// <summary>Guardar o borrar documentos del teléfono.</summary>
    public const string GuardarDocumentos = "documentos.guardar";

    /// <summary>Registrar una respuesta de formulario: se encola.</summary>
    public const string EnviarFormulario = "formulario.enviar";

    /// <summary>T1-6 — Bajar un conjunto de datos de referencia del servidor (referencias.actualizar).</summary>
    public const string ActualizarReferencias = "referencias.actualizar";

    /// <summary>ADR-0005 — Elegir un ajuste (config.set): se guarda en el teléfono, no necesita red.</summary>
    public const string AjustarConfiguracion = "configuracion.ajustar";

    /// <summary>El método del puente con que el contenido ejecuta una acción de la app (T1-6).</summary>
    public const string MetodoEjecutar = "acciones.ejecutar";

    public static IReadOnlyList<AccionDeclarada> Todas { get; } =
    [
        new(GuardarDocumentos, ClaseDeAccion.SoloLocal, ["documents.put", "documents.delete"],
            "Alta, modificación y baja de documentos del teléfono: no necesita red."),
        new(EnviarFormulario, ClaseDeAccion.Encolable, ["encuestas.enqueueRespuesta"],
            "Registrar un formulario: se guarda con su fila del outbox y sale cuando haya red y sesión (P5)."),
        new(EnviarAhora, ClaseDeAccion.SoloEnLinea, ["outbox.sendNow"],
            "«Enviar ahora»: fuerza una pasada del sincronizador. Sin servidor no tiene sentido: se bloquea con motivo."),
        new(Sincronizar, ClaseDeAccion.SoloEnLinea, ["sync.run"],
            "«Sincronizar»: sube lo pendiente y baja las referencias, con comprobante. Sin servidor, se bloquea con motivo."),
        new(Ingresar, ClaseDeAccion.SoloEnLinea, ["auth.signIn", "auth.signInWithPassword", "auth.signInWithCode"],
            "Ingresar con la cuenta (formulario propio o navegador del sistema): necesita llegar al emisor."),
        new(ActualizarReferencias, ClaseDeAccion.SoloEnLinea, ["referencias.actualizar"],
            "Bajar un conjunto de datos de referencia (el plan del día, las zonas): necesita el servidor."),
        new(AjustarConfiguracion, ClaseDeAccion.SoloLocal, ["config.set"],
            "Elegir un ajuste de la configuración en dos capas: se guarda en el teléfono (el fijo y el acceso cerrado los niega el servicio, no la política).")
    ];
}

/// <summary>
/// T1-6, faltante 1 de §6.6 — La política de acciones de UNA app: las del framework más las que declara la app,
/// con los endurecimientos que pidan la app o el manifiesto del contenido. Endurecer sube el rigor de una clase
/// (de Encolable a SoloEnLinea, por ejemplo); relajarlo no se acepta.
/// </summary>
public sealed class PoliticaDeAcciones
{
    private readonly Dictionary<string, AccionDeclarada> _porId;
    private readonly Dictionary<string, AccionDeclarada> _porMetodo;

    /// <summary>Arma la política: las del framework más <paramref name="deLaApp"/>. Valida que esté bien formada.</summary>
    /// <exception cref="ArgumentException">Ids repetidos, una acción de la app que usa un método del puente, un método en
    /// dos acciones, o una EncolableConDatosVigentes sin datos que vigilar.</exception>
    public PoliticaDeAcciones(IEnumerable<AccionDeclarada> deLaApp) : this(AccionesDelFramework.Todas.Concat(deLaApp), validarApp: true)
    {
    }

    private PoliticaDeAcciones(IEnumerable<AccionDeclarada> acciones, bool validarApp)
    {
        var lista = acciones.ToList();
        var delFramework = AccionesDelFramework.Todas.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        _porId = new Dictionary<string, AccionDeclarada>(StringComparer.Ordinal);
        _porMetodo = new Dictionary<string, AccionDeclarada>(StringComparer.Ordinal);
        foreach (var a in lista)
        {
            if (string.IsNullOrWhiteSpace(a.Id)) throw new ArgumentException("Una acción sin id.");
            if (!_porId.TryAdd(a.Id, a)) throw new ArgumentException($"La acción «{a.Id}» está declarada dos veces.");
            if (validarApp && !delFramework.Contains(a.Id) && a.MetodosDelPuente.Count > 0)
                throw new ArgumentException($"La acción de la app «{a.Id}» no puede tomar métodos del puente: se ejecuta con {AccionesDelFramework.MetodoEjecutar}.");
            if (a.Clase == ClaseDeAccion.EncolableConDatosVigentes && a.Requisitos.Vigencias.Count == 0)
                throw new ArgumentException($"La acción «{a.Id}» es EncolableConDatosVigentes pero no declara qué datos tienen que estar vigentes.");
            foreach (var v in a.Requisitos.Vigencias)
                if (string.IsNullOrWhiteSpace(v.Conjunto) || v.Maxima <= TimeSpan.Zero)
                    throw new ArgumentException($"La acción «{a.Id}» tiene una vigencia mal formada.");
            foreach (var m in a.MetodosDelPuente)
                if (!_porMetodo.TryAdd(m, a)) throw new ArgumentException($"El método «{m}» está en dos acciones.");
        }
        Acciones = lista;
    }

    /// <summary>Todas, en el orden en que se declararon (primero las del framework).</summary>
    public IReadOnlyList<AccionDeclarada> Acciones { get; }

    /// <summary>Las ids de la app (las que no trae el framework).</summary>
    public IEnumerable<AccionDeclarada> DeLaApp =>
        Acciones.Where(a => AccionesDelFramework.Todas.All(f => !string.Equals(f.Id, a.Id, StringComparison.Ordinal)));

    public AccionDeclarada? Buscar(string id) => _porId.GetValueOrDefault(id);

    /// <summary>La acción que ejecuta un método del puente, o null si el método no es una acción (las lecturas, y
    /// <c>acciones.ejecutar</c>, cuya acción viene en los parámetros).</summary>
    public AccionDeclarada? DelMetodo(string metodo) => _porMetodo.GetValueOrDefault(metodo);

    /// <summary>Cuánto restringe una clase. Endurecer es subir este número.</summary>
    public static int Rigor(ClaseDeAccion clase) => clase switch
    {
        ClaseDeAccion.SoloLocal => 0,
        ClaseDeAccion.Encolable => 1,
        ClaseDeAccion.EncolableConDatosVigentes => 2,
        ClaseDeAccion.SoloEnLinea => 3,
        ClaseDeAccion.SoloWiFi => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(clase))
    };

    /// <summary>
    /// Endurecimientos escritos como texto (el campo «acciones» del manifiesto): un nombre de clase que este cascarón no
    /// conoce no rompe la lectura del manifiesto; se ignora y queda en los ignorados.
    /// </summary>
    public (PoliticaDeAcciones Politica, IReadOnlyList<string> Ignorados) EndurecerDesdeTexto(IReadOnlyDictionary<string, string>? pedidos)
    {
        if (pedidos is null || pedidos.Count == 0) return (this, []);
        var reconocidos = new Dictionary<string, ClaseDeAccion>(StringComparer.Ordinal);
        var desconocidos = new List<string>();
        foreach (var (id, texto) in pedidos)
        {
            if (Enum.TryParse<ClaseDeAccion>(texto, ignoreCase: true, out var clase) && Enum.IsDefined(clase) && !int.TryParse(texto, out _))
                reconocidos[id] = clase;
            else
                desconocidos.Add($"{id}: «{texto}» no es una clase que este cascarón conozca");
        }
        var (politica, ignorados) = Endurecer(reconocidos);
        return (politica, [.. desconocidos, .. ignorados]);
    }

    /// <summary>
    /// Aplica endurecimientos (de la app o del manifiesto del contenido). Devuelve la política nueva y lo que no se
    /// aplicó, con el motivo: una acción que no existe, una relajación, o un pase a EncolableConDatosVigentes (no se
    /// puede: la clase necesita saber qué datos vigilar, y eso sólo lo declara la acción).
    /// </summary>
    public (PoliticaDeAcciones Politica, IReadOnlyList<string> Ignorados) Endurecer(IReadOnlyDictionary<string, ClaseDeAccion>? pedidos)
    {
        if (pedidos is null || pedidos.Count == 0) return (this, []);
        var ignorados = new List<string>();
        var nuevas = Acciones.Select(a =>
        {
            if (!pedidos.TryGetValue(a.Id, out var pedida) || pedida == a.Clase) return a;
            if (pedida == ClaseDeAccion.EncolableConDatosVigentes)
            {
                ignorados.Add($"{a.Id}: no se puede pasar a EncolableConDatosVigentes por endurecimiento");
                return a;
            }
            if (Rigor(pedida) < Rigor(a.Clase))
            {
                ignorados.Add($"{a.Id}: {a.Clase} → {pedida} relaja la clase; sólo se puede endurecer");
                return a;
            }
            return a with { Clase = pedida };
        }).ToList();
        foreach (var id in pedidos.Keys.Where(k => !_porId.ContainsKey(k)))
            ignorados.Add($"{id}: no es una acción declarada");
        return (new PoliticaDeAcciones(nuevas, validarApp: false), ignorados);
    }
}

/// <summary>
/// Resultado de evaluar una acción ahora. Es la forma de «EvaluacionDeAccion» en el puente (actions.policy,
/// actions.check, evento actions.changed).
/// </summary>
/// <param name="Accion">Id de la acción.</param>
/// <param name="Clase">Su clase.</param>
/// <param name="Permitida">false = botón deshabilitado y el puente rechaza el método.</param>
/// <param name="QuedaPendiente">Encolable sin servidor o sin sesión válida: se acepta y queda en el outbox.</param>
/// <param name="Motivo">Por qué no está permitida, o por qué queda pendiente. Texto para la persona.</param>
public sealed record EvaluacionDeAccion(string Accion, ClaseDeAccion Clase, bool Permitida, bool QuedaPendiente, string? Motivo = null);

/// <summary>Un conjunto de datos de referencia tal como está en el teléfono: qué versión y cuándo se bajó.</summary>
public sealed record EstadoDeConjunto(string Id, int Version, DateTimeOffset BajadoEl);

/// <summary>
/// T1-6 — Lo que el evaluador necesita además de la red y la sesión: la hora, los conjuntos de referencia bajados y
/// cuántos envíos del usuario quedan pendientes.
/// </summary>
/// <param name="PendientesDelOutbox">Envíos pendientes del usuario; null mientras no se contaron (una acción con OutboxVacio
/// queda bloqueada hasta saberlo).</param>
public sealed record ContextoDeAcciones(DateTimeOffset Ahora, IReadOnlyDictionary<string, EstadoDeConjunto> Conjuntos, int? PendientesDelOutbox)
{
    /// <summary>Sin conjuntos bajados ni pendientes: una acción que exige datos vigentes queda bloqueada.</summary>
    public static ContextoDeAcciones Vacio { get; } = new(DateTimeOffset.UnixEpoch, new Dictionary<string, EstadoDeConjunto>(), 0);
}

/// <summary>
/// Evalúa una acción con el estado de red y de sesión del momento (borrador §7 y P4), y con sus requisitos (T1-6).
/// Función pura; las reglas están en DISENO §4.3.
/// </summary>
public static class EvaluadorDeAcciones
{
    public static EvaluacionDeAccion Evaluar(AccionDeclarada accion, EstadoDeRed red, SesionInformada sesion) =>
        Evaluar(accion, red, sesion, ContextoDeAcciones.Vacio);

    public static EvaluacionDeAccion Evaluar(AccionDeclarada accion, EstadoDeRed red, SesionInformada sesion, ContextoDeAcciones contexto)
    {
        var dispositivo = sesion.Modo == ModoDeSesion.Dispositivo;
        // Entrada abierta: se puede usar la app (local). Sesión válida: lo que se envía sale con identidad (P4).
        // ADR-0002, pieza A — Sin cuenta la entrada depende de la puerta: bloqueada (-p:FcDesbloqueo=Sistema), las
        // acciones del contenido quedan bloqueadas. La sesión sigue válida: lo pendiente sale igual (PropiedadDelOutbox).
        var entradaAbierta = dispositivo
            ? sesion.Estado != EstadoDeSesion.Bloqueada
            : sesion.Estado is EstadoDeSesion.Activa or EstadoDeSesion.Vencida or EstadoDeSesion.Revocada;
        var sesionValida = dispositivo || sesion.Estado == EstadoDeSesion.Activa;
        var conServidor = red is EstadoDeRed.EnLinea or EstadoDeRed.EnLineaMedida;

        // Compatibilidad del puente: EncolableConDatosVigentes es de la 1.4 y un contenido anterior no la puede leer
        // (enum estricto). En la evaluación viaja como Encolable: permitida, pendiente y motivo ya dicen todo lo demás.
        var clase = accion.Clase == ClaseDeAccion.EncolableConDatosVigentes ? ClaseDeAccion.Encolable : accion.Clase;
        EvaluacionDeAccion Permitida() => new(accion.Id, clase, true, false);
        EvaluacionDeAccion Pendiente(string motivo) => new(accion.Id, clase, true, true, motivo);
        EvaluacionDeAccion Bloqueada(string motivo) => new(accion.Id, clase, false, false, motivo);

        // Ingresar es la puerta de la entrada: sus reglas son al revés (sólo sin sesión válida).
        if (accion.Id == AccionesDelFramework.Ingresar)
        {
            if (dispositivo) return Bloqueada("Esta app no usa cuenta");
            if (sesion.Estado == EstadoDeSesion.Activa) return Bloqueada("Ya ingresaste");
            if (!entradaAbierta && sesion.Estado != EstadoDeSesion.SinCuenta) return Bloqueada(MotivoSinEntrada(sesion.Estado));
            return conServidor ? Permitida() : Bloqueada(MotivoSinServidor(red));
        }

        // Sin entrada abierta no se hace nada, sea cual sea la clase.
        if (!entradaAbierta) return Bloqueada(MotivoSinEntrada(sesion.Estado));

        // T1-6 — Requisitos de la acción, para cualquier clase: datos de referencia vigentes y outbox vacío.
        foreach (var v in accion.Requisitos.Vigencias)
        {
            if (!contexto.Conjuntos.TryGetValue(v.Conjunto, out var conjunto))
                return Bloqueada($"Faltan los datos de «{v.Conjunto}»: bajalos con conexión");
            // Un reloj atrasado después de bajar daría una edad negativa, que nunca vence: se toma por vencido.
            if (conjunto.BajadoEl - contexto.Ahora > ToleranciaDelReloj)
                return Bloqueada("La hora del teléfono cambió: actualizá los datos con conexión");
            if (contexto.Ahora - conjunto.BajadoEl > v.Maxima)
                return Bloqueada($"Los datos de «{v.Conjunto}» vencieron: actualizalos con conexión");
        }
        if (accion.Requisitos.OutboxVacio)
        {
            // Sin conteo todavía, no se sabe: se bloquea (falla cerrado, como los datos sin bajar).
            if (contexto.PendientesDelOutbox is not { } pendientes) return Bloqueada("Contando los envíos pendientes…");
            if (pendientes > 0) return Bloqueada(pendientes == 1 ? "Queda 1 envío pendiente" : $"Quedan {pendientes} envíos pendientes");
        }

        switch (accion.Clase)
        {
            case ClaseDeAccion.SoloLocal:
                return Permitida();

            case ClaseDeAccion.Encolable:
            case ClaseDeAccion.EncolableConDatosVigentes:
                // P5 — Nunca se bloquea por la red: se guarda con su fila del outbox y sale cuando haya servidor y sesión.
                if (red == EstadoDeRed.SinRed) return Pendiente("Sin conexión: se guarda y se envía cuando vuelva");
                if (red == EstadoDeRed.RedSinServidor) return Pendiente("El servidor no responde: se guarda y se envía cuando responda");
                if (!sesionValida) return Pendiente("Se guarda; se envía cuando vuelvas a ingresar");
                return Permitida();

            default:   // SoloEnLinea y SoloWiFi
                if (!conServidor) return Bloqueada(MotivoSinServidor(red));
                if (!sesionValida) return Bloqueada("Tu sesión venció: ingresá de nuevo");
                if (accion.Clase == ClaseDeAccion.SoloWiFi && red == EstadoDeRed.EnLineaMedida) return Bloqueada("Sólo con WiFi");
                return Permitida();
        }
    }

    /// <summary>Cuánto puede estar la hora de bajada en el futuro sin que se tome como un cambio de reloj.</summary>
    public static readonly TimeSpan ToleranciaDelReloj = TimeSpan.FromMinutes(1);

    private static string MotivoSinServidor(EstadoDeRed red) =>
        red == EstadoDeRed.SinRed ? "Sin conexión" : "El servidor no responde";

    private static string MotivoSinEntrada(EstadoDeSesion estado) => estado switch
    {
        EstadoDeSesion.Bloqueada => "Desbloqueá la app",
        EstadoDeSesion.Ingresando => "Completá el ingreso en el navegador",
        _ => "Ingresá con tu cuenta"
    };
}
