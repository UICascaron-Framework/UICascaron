using UICascaron.Core.Auth;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Red;

namespace UICascaron.Core.Tests.Red;

/// <summary>
/// La política de acciones (DISENO §4.4): la del framework, bien formada y atada a la tabla de métodos del puente; y,
/// desde la T1-6 (§6.6 del plan), la que declara cada app, con endurecimientos y requisitos.
/// </summary>
[TestFixture]
public class PoliticaDeAccionesTests
{
    private static readonly PoliticaDeAcciones DelFramework = new([]);

    private static readonly DateTimeOffset Ahora = new(2026, 12, 8, 20, 0, 0, TimeSpan.FromHours(-3));

    private static AccionDeclarada DeLaApp(string id, ClaseDeAccion clase, RequisitosDeAccion? requiere = null) =>
        new(id, clase, [], "acción de la app", requiere);

    private static readonly AccionDeclarada ConPlan = DeLaApp("actas.altaConPlan", ClaseDeAccion.EncolableConDatosVigentes,
        new RequisitosDeAccion([new VigenciaRequerida("plan", TimeSpan.FromMinutes(5))]));

    private static readonly AccionDeclarada Terminar = DeLaApp("jornada.terminar", ClaseDeAccion.SoloEnLinea, new RequisitosDeAccion(OutboxVacio: true));

    private static ContextoDeAcciones Contexto(TimeSpan? planBajadoHace = null, int? pendientes = 0) =>
        new(Ahora,
            planBajadoHace is { } hace
                ? new Dictionary<string, EstadoDeConjunto> { ["plan"] = new("plan", 3, Ahora - hace) }
                : new Dictionary<string, EstadoDeConjunto>(),
            pendientes);

    // --- La del framework ----------------------------------------------------------------------------------

    [Test]
    public void LosIdsSonUnicos() =>
        Assert.That(DelFramework.Acciones.Select(a => a.Id), Is.Unique);

    [Test]
    [Description("Cada método que ejecuta una acción existe en el contrato del puente")]
    public void CadaMetodoExisteEnLaTablaDeMetodos()
    {
        foreach (var accion in DelFramework.Acciones)
            foreach (var metodo in accion.MetodosDelPuente)
                Assert.That(TablaDeMetodos.Buscar(metodo), Is.Not.Null, $"{accion.Id}: «{metodo}»");
        Assert.That(TablaDeMetodos.Buscar(AccionesDelFramework.MetodoEjecutar), Is.Not.Null);
    }

    [Test]
    [Description("Un método es de UNA acción a lo sumo: si no, el despachador no sabría cuál evaluar")]
    public void NingunMetodoEnDosAcciones() =>
        Assert.That(DelFramework.Acciones.SelectMany(a => a.MetodosDelPuente), Is.Unique);

    [TestCase("documentos.guardar", ClaseDeAccion.SoloLocal, "documents.put")]
    [TestCase("documentos.guardar", ClaseDeAccion.SoloLocal, "documents.delete")]
    [TestCase("formulario.enviar", ClaseDeAccion.Encolable, "encuestas.enqueueRespuesta")]
    [TestCase("outbox.enviarAhora", ClaseDeAccion.SoloEnLinea, "outbox.sendNow")]
    [TestCase("sesion.ingresar", ClaseDeAccion.SoloEnLinea, "auth.signIn")]
    [TestCase("sesion.ingresar", ClaseDeAccion.SoloEnLinea, "auth.signInWithPassword")]
    [TestCase("sesion.ingresar", ClaseDeAccion.SoloEnLinea, "auth.signInWithCode")]
    [TestCase("referencias.actualizar", ClaseDeAccion.SoloEnLinea, "referencias.actualizar")]
    public void LasAccionesDelFramework(string id, ClaseDeAccion clase, string metodo)
    {
        var accion = DelFramework.Buscar(id);
        Assert.That(accion, Is.Not.Null);
        Assert.That(accion!.Clase, Is.EqualTo(clase));
        Assert.That(DelFramework.DelMetodo(metodo), Is.SameAs(accion));
    }

    [TestCase("bridge.handshake")]
    [TestCase("documents.get")]
    [TestCase("network.status")]
    [TestCase("actions.policy")]
    [TestCase("referencias.get")]
    [TestCase("acciones.ejecutar")]
    [Description("Leer no es una acción del negocio: nunca se bloquea. acciones.ejecutar dice su acción en los parámetros")]
    public void LosMetodosSinAccionPropia(string metodo) =>
        Assert.That(DelFramework.DelMetodo(metodo), Is.Null);

    // --- Faltante 1: la declara cada app ------------------------------------------------------------------

    [Test]
    public void LaAppSumaLasSuyasALasDelFramework()
    {
        var politica = new PoliticaDeAcciones([ConPlan, Terminar]);
        Assert.That(politica.Buscar("actas.altaConPlan"), Is.SameAs(ConPlan));
        Assert.That(politica.Buscar(AccionesDelFramework.Ingresar), Is.Not.Null);
        Assert.That(politica.DeLaApp.Select(a => a.Id), Is.EqualTo(new[] { "actas.altaConPlan", "jornada.terminar" }));
    }

    [Test]
    public void LaAppNoRedeclaraUnaDelFramework() =>
        Assert.Throws<ArgumentException>(() => new PoliticaDeAcciones([DeLaApp(AccionesDelFramework.EnviarAhora, ClaseDeAccion.SoloLocal)]));

    [Test]
    public void LaAppNoTomaMetodosDelPuente() =>
        Assert.Throws<ArgumentException>(() => new PoliticaDeAcciones([new("actas.alta", ClaseDeAccion.SoloEnLinea, ["documents.put"], "x")]));

    [Test]
    public void UnaConDatosVigentesTieneQueDecirQueDatos() =>
        Assert.Throws<ArgumentException>(() => new PoliticaDeAcciones([DeLaApp("actas.altaConPlan", ClaseDeAccion.EncolableConDatosVigentes)]));

    [Test]
    public void UnaVigenciaSinPlazoNoSeAcepta() =>
        Assert.Throws<ArgumentException>(() => new PoliticaDeAcciones([DeLaApp("x", ClaseDeAccion.Encolable,
            new RequisitosDeAccion([new VigenciaRequerida("plan", TimeSpan.Zero)]))]));

    // --- Endurecer, nunca relajar -------------------------------------------------------------------------

    [Test]
    public void ElManifiestoEndurece()
    {
        var (politica, ignorados) = DelFramework.Endurecer(new Dictionary<string, ClaseDeAccion>
        {
            [AccionesDelFramework.EnviarFormulario] = ClaseDeAccion.SoloEnLinea
        });
        Assert.That(politica.Buscar(AccionesDelFramework.EnviarFormulario)!.Clase, Is.EqualTo(ClaseDeAccion.SoloEnLinea));
        Assert.That(politica.DelMetodo("encuestas.enqueueRespuesta")!.Clase, Is.EqualTo(ClaseDeAccion.SoloEnLinea));
        Assert.That(ignorados, Is.Empty);
    }

    [Test]
    public void RelajarNoSeAplicaYQuedaDicho()
    {
        var (politica, ignorados) = DelFramework.Endurecer(new Dictionary<string, ClaseDeAccion>
        {
            [AccionesDelFramework.EnviarAhora] = ClaseDeAccion.Encolable,
            ["no.existe"] = ClaseDeAccion.SoloEnLinea,
            [AccionesDelFramework.EnviarFormulario] = ClaseDeAccion.EncolableConDatosVigentes
        });
        Assert.That(politica.Buscar(AccionesDelFramework.EnviarAhora)!.Clase, Is.EqualTo(ClaseDeAccion.SoloEnLinea));
        Assert.That(politica.Buscar(AccionesDelFramework.EnviarFormulario)!.Clase, Is.EqualTo(ClaseDeAccion.Encolable));
        Assert.That(ignorados, Has.Count.EqualTo(3));
        Assert.That(ignorados, Has.Some.Contains("relaja"));
    }

    [Test]
    [Description("El manifiesto trae texto: una clase que este cascarón no conoce no rompe nada; se ignora y se dice")]
    public void ElManifiestoConUnaClaseDesconocidaSeIgnoraSinRomper()
    {
        var (politica, ignorados) = DelFramework.EndurecerDesdeTexto(new Dictionary<string, string>
        {
            [AccionesDelFramework.EnviarFormulario] = "soloEnLinea",
            [AccionesDelFramework.GuardarDocumentos] = "soloConSatelite",
            [AccionesDelFramework.EnviarAhora] = "3"
        });
        Assert.That(politica.Buscar(AccionesDelFramework.EnviarFormulario)!.Clase, Is.EqualTo(ClaseDeAccion.SoloEnLinea));
        Assert.That(politica.Buscar(AccionesDelFramework.GuardarDocumentos)!.Clase, Is.EqualTo(ClaseDeAccion.SoloLocal));
        Assert.That(ignorados, Has.Count.EqualTo(2));
    }

    [Test]
    public void ElRigorVaDeLocalAWiFi()
    {
        var orden = new[] { ClaseDeAccion.SoloLocal, ClaseDeAccion.Encolable, ClaseDeAccion.EncolableConDatosVigentes, ClaseDeAccion.SoloEnLinea, ClaseDeAccion.SoloWiFi };
        Assert.That(orden.Select(PoliticaDeAcciones.Rigor), Is.Ordered.Ascending);
        Assert.That(Enum.GetValues<ClaseDeAccion>(), Is.EquivalentTo(orden));
    }

    // --- Faltante 2: datos de referencia vigentes ---------------------------------------------------------

    [Test]
    public void ConElPlanVigenteSinRedSeEncola()
    {
        var e = EvaluadorDeAcciones.Evaluar(ConPlan, EstadoDeRed.SinRed, SesionInformada.PorDispositivo, Contexto(TimeSpan.FromMinutes(2)));
        Assert.That((e.Permitida, e.QuedaPendiente), Is.EqualTo((true, true)));
    }

    [Test]
    public void ConElPlanVencidoSeBloqueaConMotivo()
    {
        var e = EvaluadorDeAcciones.Evaluar(ConPlan, EstadoDeRed.SinRed, SesionInformada.PorDispositivo, Contexto(TimeSpan.FromMinutes(6)));
        Assert.That(e.Permitida, Is.False);
        Assert.That(e.Motivo, Does.Contain("vencieron"));
    }

    [Test]
    [Description("La vigencia vale también con red: datos vencidos son datos vencidos")]
    public void ConElPlanVencidoTambienSeBloqueaEnLinea() =>
        Assert.That(EvaluadorDeAcciones.Evaluar(ConPlan, EstadoDeRed.EnLinea, SesionInformada.PorDispositivo, Contexto(TimeSpan.FromHours(1))).Permitida, Is.False);

    [Test]
    public void SinElPlanBajadoSeBloquea()
    {
        var e = EvaluadorDeAcciones.Evaluar(ConPlan, EstadoDeRed.EnLinea, SesionInformada.PorDispositivo, Contexto());
        Assert.That(e.Permitida, Is.False);
        Assert.That(e.Motivo, Does.StartWith("Faltan los datos"));
    }

    [Test]
    public void ConElPlanVigenteYRedSePermite() =>
        Assert.That(EvaluadorDeAcciones.Evaluar(ConPlan, EstadoDeRed.EnLinea, SesionInformada.PorDispositivo, Contexto(TimeSpan.FromMinutes(1))),
            Is.EqualTo(new EvaluacionDeAccion("actas.altaConPlan", ClaseDeAccion.Encolable, true, false)));

    [Test]
    [Description("Compatibilidad: un contenido anterior a la 1.4 no conoce la clase nueva; en el puente viaja como Encolable")]
    public void LaClaseNuevaViajaComoEncolable()
    {
        foreach (var red in Enum.GetValues<EstadoDeRed>())
            foreach (var hace in new TimeSpan?[] { null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1) })
                Assert.That(EvaluadorDeAcciones.Evaluar(ConPlan, red, SesionInformada.PorDispositivo, Contexto(hace)).Clase,
                    Is.EqualTo(ClaseDeAccion.Encolable), $"{red} / {hace}");
    }

    [Test]
    [Description("Un reloj atrasado después de bajar daría una edad negativa, que nunca vence")]
    public void ConLaHoraDelTelefonoAtrasadaElPlanSeTomaPorVencido()
    {
        var e = EvaluadorDeAcciones.Evaluar(ConPlan, EstadoDeRed.SinRed, SesionInformada.PorDispositivo, Contexto(TimeSpan.FromHours(-2)));
        Assert.That(e.Permitida, Is.False);
        Assert.That(e.Motivo, Does.Contain("hora del teléfono"));
    }

    [Test]
    public void UnaDiferenciaDeRelojChicaSeTolera() =>
        Assert.That(EvaluadorDeAcciones.Evaluar(ConPlan, EstadoDeRed.SinRed, SesionInformada.PorDispositivo, Contexto(TimeSpan.FromSeconds(-30))).Permitida, Is.True);

    // --- Faltante 4: condición sobre el outbox ------------------------------------------------------------

    [TestCase(1, "Queda 1 envío pendiente")]
    [TestCase(3, "Quedan 3 envíos pendientes")]
    public void TerminarConPendientesSeBloquea(int pendientes, string motivo)
    {
        var e = EvaluadorDeAcciones.Evaluar(Terminar, EstadoDeRed.EnLinea, SesionInformada.PorDispositivo, Contexto(pendientes: pendientes));
        Assert.That(e.Permitida, Is.False);
        Assert.That(e.Motivo, Is.EqualTo(motivo));
    }

    [Test]
    [Description("Mientras no se contaron los pendientes, el «terminé» falla cerrado")]
    public void SinConteoTodaviaTerminarSeBloquea()
    {
        var e = EvaluadorDeAcciones.Evaluar(Terminar, EstadoDeRed.EnLinea, SesionInformada.PorDispositivo, Contexto(pendientes: null));
        Assert.That(e.Permitida, Is.False);
        Assert.That(e.Motivo, Does.StartWith("Contando"));
    }

    [Test]
    public void TerminarSinPendientesYConRedSePermite() =>
        Assert.That(EvaluadorDeAcciones.Evaluar(Terminar, EstadoDeRed.EnLinea, SesionInformada.PorDispositivo, Contexto()).Permitida, Is.True);

    [Test]
    public void TerminarSinPendientesPeroSinRedSigueBloqueada() =>
        Assert.That(EvaluadorDeAcciones.Evaluar(Terminar, EstadoDeRed.SinRed, SesionInformada.PorDispositivo, Contexto()).Motivo, Is.EqualTo("Sin conexión"));

    [Test]
    [Description("Sin la entrada abierta no se hace nada: el motivo es la sesión, no los requisitos")]
    public void LaSesionVaAntesQueLosRequisitos()
    {
        var bloqueada = new SesionInformada(ModoDeSesion.Oidc, EstadoDeSesion.Bloqueada, "x", DesbloqueoLocal.Disponible);
        Assert.That(EvaluadorDeAcciones.Evaluar(Terminar, EstadoDeRed.EnLinea, bloqueada, Contexto(pendientes: 2)).Motivo, Is.EqualTo("Desbloqueá la app"));
    }
}
