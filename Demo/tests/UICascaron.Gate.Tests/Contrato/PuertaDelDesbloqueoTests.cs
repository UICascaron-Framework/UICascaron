using UICascaron.Core.Auth;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Gate.Tests.Infraestructura;

namespace UICascaron.Gate.Tests.Contrato;

/// <summary>
/// ADR-0002, pieza A — Lo que el despachador del puente deja pasar con la app bloqueada (Core/Auth/PuertaDelDesbloqueo,
/// que usa Shell/Bridge/DespachadorDelPuente.cs), contra la tabla de métodos del contrato: cada método de la tabla queda
/// clasificado, la lista no nombra métodos que no existen, y el catálogo dice auth.session 2.1.0.
/// </summary>
[TestFixture]
public class PuertaDelDesbloqueoTests
{
    private static readonly SesionInformada Bloqueada = new(ModoDeSesion.Dispositivo, EstadoDeSesion.Bloqueada, null, DesbloqueoLocal.Activado);
    private static readonly SesionInformada Activa = new(ModoDeSesion.Dispositivo, EstadoDeSesion.Activa, null, DesbloqueoLocal.Activado);

    /// <summary>Lo permitido con la app bloqueada, escrito a mano: si cambia la tabla, esta prueba obliga a decidir.</summary>
    private static readonly string[] PermitidosEsperados =
    [
        "bridge.handshake", "bridge.ready", "device.info", "network.status", "outbox.status", "actions.policy",
        "auth.status", "auth.signIn", "auth.signInWithPassword", "auth.signInWithCode", "auth.takeSignupCode", "auth.lock", "auth.enableUnlock", "auth.unlock", "auth.signOut"
        // auth.takeSignupCode (2.8.0) también: con el desbloqueo activado, el enlace de alta abre la app bloqueada y el
        // contenido pide el código al montarse; si se negara, el código quedaría en el cascarón sin otro aviso.
    ];

    [Test]
    [Description("Bloqueada: pasan auth.*, el saludo, el aviso de listo, device.info, network.status, outbox.status y actions.policy; lo demás, -32005")]
    public void CadaMetodoDeLaTablaQuedaClasificado()
    {
        var permitidos = TablaDeMetodos.Metodos.Where(m => !PuertaDelDesbloqueo.Rechaza(m.Nombre, Bloqueada)).Select(m => m.Nombre);
        Assert.That(permitidos, Is.EquivalentTo(PermitidosEsperados));
    }

    [TestCase("documents.get")]
    [TestCase("documents.list")]
    [TestCase("referencias.get")]
    [TestCase("acciones.ejecutar")]
    [TestCase("encuestas.enqueueRespuesta")]
    [TestCase("camera.capture")]
    [TestCase("camera.discard")]
    [TestCase("diagnostics.open")]
    [TestCase("diagnostics.lastExit")]
    [TestCase("diagnostics.reportFault")]
    [TestCase("camera.pending")]
    [Description("Las lecturas también se rechazan (ADR-0002 §2): con la app bloqueada el contenido no ve datos")]
    public void LasLecturasSeRechazan(string metodo) =>
        Assert.That(PuertaDelDesbloqueo.Rechaza(metodo, Bloqueada), Is.True);

    [Test]
    [Description("Desbloqueada, la puerta no rechaza nada (lo demás lo decide la guardia de acciones)")]
    public void DesbloqueadaNoRechaza() =>
        Assert.That(TablaDeMetodos.Metodos.Where(m => PuertaDelDesbloqueo.Rechaza(m.Nombre, Activa)), Is.Empty);

    [Test]
    [Description("La lista de permitidos sólo nombra métodos de la tabla")]
    public void LaListaNombraMetodosQueExisten() =>
        Assert.That(PuertaDelDesbloqueo.Permitidos.Where(m => TablaDeMetodos.Buscar(m) is null), Is.Empty);

    [Test]
    [Description("El mensaje del rechazo es el del contrato, y el código es AccionBloqueada (-32005)")]
    public void ElMensajeYElCodigo()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PuertaDelDesbloqueo.Mensaje, Is.EqualTo("La app está bloqueada: desbloqueala con la seguridad del teléfono."));
            Assert.That(CodigosDeError.AccionBloqueada, Is.EqualTo(-32005));
        });
    }

    [Test]
    [Description("El despachador aplica la puerta después de validar el sobre y antes de la guardia de acciones")]
    public void ElDespachadorLaAplicaEnOrden()
    {
        var codigo = File.ReadAllText(Repositorio.Ruta("src/UICascaron.Shell/Bridge/DespachadorDelPuente.cs"));
        var validar = codigo.IndexOf("var error = Validar(pedido);", StringComparison.Ordinal);
        var puerta = codigo.IndexOf("PuertaDelDesbloqueo.Rechaza(pedido.Method, sesion.Actual)", StringComparison.Ordinal);
        var guardia = codigo.IndexOf("guardia.EvaluarAlEjecutarAsync", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(validar, Is.GreaterThan(0));
            Assert.That(puerta, Is.GreaterThan(validar), "la puerta va después de Validar (versión, método, capacidad, parámetros)");
            Assert.That(guardia, Is.GreaterThan(puerta), "y antes de la guardia de acciones");
        });
    }

    [Test]
    [Description("auth.session 2.1.0 (menor: semántica nueva sin valores nuevos); el puente 2.2.0 por camera.capture, entrada nueva, 2.3.0 por diagnostics.open y 2.4.0 por diagnostics.lastExit, diagnostics.reportFault y camera.pending, métodos nuevos, y 2.5.0 por sync.run, sync.status, sync.setAutomatic, sync.changed, config.managed, config.get, config.set y config.changed (ADR-0004, P3, P7)")]
    public void LasVersiones()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CatalogoDeCapacidades.Buscar("auth.session")!.Version.ToString(), Is.EqualTo("2.1.0"));
            Assert.That(ContratoDelPuente.Version.ToString(), Is.EqualTo("2.9.0"));
            Assert.That(PiezasDeAutenticacion.SesionPorPiezas.ToString(), Is.EqualTo("2.0.0"));
        });
    }

    // ADR-0002 §2, enmienda 1 — La tabla Sistema × {con credencial, sin credencial} × {Api, Oidc, Ninguno}, escrita a mano.
    [TestCase(true, true, ModoDeSesion.Api, EntradaDeLaApp.DesbloqueoDelSistema)]
    [TestCase(true, true, ModoDeSesion.Oidc, EntradaDeLaApp.DesbloqueoDelSistema)]
    [TestCase(true, true, ModoDeSesion.Dispositivo, EntradaDeLaApp.DesbloqueoDelSistema)]
    [TestCase(true, false, ModoDeSesion.Api, EntradaDeLaApp.IngresoEnCadaApertura)]
    [TestCase(true, false, ModoDeSesion.Oidc, EntradaDeLaApp.IngresoEnCadaApertura)]
    [TestCase(true, false, ModoDeSesion.Dispositivo, EntradaDeLaApp.NoAbre)]
    [TestCase(false, false, ModoDeSesion.Api, EntradaDeLaApp.SinPuerta)]
    [TestCase(false, false, ModoDeSesion.Dispositivo, EntradaDeLaApp.SinPuerta)]
    [TestCase(false, true, ModoDeSesion.Api, EntradaDeLaApp.SinPuerta)]
    [Description("Sin credencial del teléfono: con ingreso, el ingreso en cada apertura; sin ingreso, la app no abre")]
    public void LaEntradaSegunLaCredencialYElIngreso(bool conDesbloqueo, bool conCredencial, ModoDeSesion modo, EntradaDeLaApp esperada) =>
        Assert.That(SinCredencialDelDispositivo.Entrada(conDesbloqueo, conCredencial, modo), Is.EqualTo(esperada));

    [Test]
    [Description("Sólo el desbloqueo del sistema guarda la renovación: sin credencial nada queda atado a la autenticación")]
    public void SoloElDesbloqueoDelSistemaGuardaLaRenovacion()
    {
        var guardan = Enum.GetValues<EntradaDeLaApp>().Where(SinCredencialDelDispositivo.GuardaLaRenovacion);
        Assert.That(guardan, Is.EquivalentTo(new[] { EntradaDeLaApp.DesbloqueoDelSistema }));
    }

    [Test]
    [Description("La regla del teléfono alimenta la entrada: sin bloqueo de pantalla o con Android 10, sin credencial")]
    public void LaReglaDelTelefonoAlimentaLaEntrada()
    {
        static bool Admite(int api, bool seguro) =>
            ReglaDelDesbloqueo.Evaluar(api, seguro, activado: true).Desbloqueo != DesbloqueoLocal.NoDisponible;
        Assert.Multiple(() =>
        {
            Assert.That(SinCredencialDelDispositivo.Entrada(true, Admite(33, seguro: false), ModoDeSesion.Api), Is.EqualTo(EntradaDeLaApp.IngresoEnCadaApertura));
            Assert.That(SinCredencialDelDispositivo.Entrada(true, Admite(33, seguro: true), ModoDeSesion.Api), Is.EqualTo(EntradaDeLaApp.DesbloqueoDelSistema));
            Assert.That(SinCredencialDelDispositivo.Entrada(true, Admite(29, seguro: true), ModoDeSesion.Dispositivo), Is.EqualTo(EntradaDeLaApp.NoAbre));
        });
    }
}
