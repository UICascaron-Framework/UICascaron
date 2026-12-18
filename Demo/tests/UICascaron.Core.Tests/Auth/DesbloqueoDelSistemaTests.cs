using UICascaron.Core.Auth;
using UICascaron.Core.Red;

namespace UICascaron.Core.Tests.Auth;

/// <summary>
/// ADR-0002, pieza A — -p:FcDesbloqueo: la propiedad, lo que exige al contenido, la máquina sin cuenta, la regla según
/// la pieza, el dueño de lo pendiente con la app bloqueada, la entrada de la política y la pantalla que tapa el contenido.
/// </summary>
[TestFixture]
public class DesbloqueoDelSistemaTests
{
    private static readonly SesionInformada SinCuentaBloqueada =
        new(ModoDeSesion.Dispositivo, EstadoDeSesion.Bloqueada, null, DesbloqueoLocal.Activado);

    private static readonly SesionInformada SinCuentaActiva =
        new(ModoDeSesion.Dispositivo, EstadoDeSesion.Activa, null, DesbloqueoLocal.Activado);

    // --- La propiedad ---------------------------------------------------------------------------------------------

    [TestCase("", PiezaDeDesbloqueo.Ninguno)]
    [TestCase(null, PiezaDeDesbloqueo.Ninguno)]
    [TestCase("Ninguno", PiezaDeDesbloqueo.Ninguno)]
    [TestCase("Sistema", PiezaDeDesbloqueo.Sistema)]
    [TestCase(" sistema ", PiezaDeDesbloqueo.Sistema)]
    [TestCase("SISTEMA", PiezaDeDesbloqueo.Sistema)]
    public void LeeLosValoresDeFcDesbloqueo(string? valor, PiezaDeDesbloqueo esperado) =>
        Assert.That(PiezasDeAutenticacion.LeerDesbloqueo(valor), Is.EqualTo(esperado));

    [TestCase("Biometria")]
    [TestCase("Opcional")]
    [TestCase("true")]
    [Description("Un valor desconocido no se adivina")]
    public void UnValorDesconocidoEsError(string valor) =>
        Assert.Throws<FormatException>(() => PiezasDeAutenticacion.LeerDesbloqueo(valor));

    [Test]
    [Description("Por defecto, sin desbloqueo: los valores por defecto son los mínimos (ADR-0002 §2)")]
    public void PorDefectoNinguno() =>
        Assert.That(new PiezasDeAutenticacion(ModoDeSesion.Dispositivo).ConDesbloqueo, Is.False);

    // --- Lo que el cascarón exige al contenido --------------------------------------------------------------------

    [TestCase(ModoDeSesion.Dispositivo, PiezaDeDesbloqueo.Ninguno, null)]
    [TestCase(ModoDeSesion.Oidc, PiezaDeDesbloqueo.Ninguno, null)]
    [TestCase(ModoDeSesion.Dispositivo, PiezaDeDesbloqueo.Sistema, "el desbloqueo con la seguridad del teléfono")]
    [TestCase(ModoDeSesion.Oidc, PiezaDeDesbloqueo.Sistema, "el desbloqueo con la seguridad del teléfono")]
    [TestCase(ModoDeSesion.Api, PiezaDeDesbloqueo.Ninguno, "el ingreso con cuenta contra la API del producto")]
    [TestCase(ModoDeSesion.Api, PiezaDeDesbloqueo.Sistema, "el ingreso con cuenta contra la API del producto y el desbloqueo con la seguridad del teléfono")]
    [Description("Con Sistema, auth.session ≥2.0.0 en requires; con Api y Sistema, un solo requisito que nombra las dos")]
    public void RequisitosSegunLasPiezas(ModoDeSesion ingreso, PiezaDeDesbloqueo desbloqueo, string? motivo)
    {
        var requisitos = new PiezasDeAutenticacion(ingreso, desbloqueo).RequisitosDelContenido;
        if (motivo is null)
        {
            Assert.That(requisitos, Is.Empty);
            return;
        }
        Assert.Multiple(() =>
        {
            Assert.That(requisitos, Has.Count.EqualTo(1));
            Assert.That(requisitos[0].Id, Is.EqualTo("auth.session"));
            Assert.That(requisitos[0].Minima.ToString(), Is.EqualTo("2.0.0"));
            Assert.That(requisitos[0].Motivo, Is.EqualTo(motivo));
        });
    }

    // --- La máquina sin cuenta ------------------------------------------------------------------------------------

    [TestCase(false, EstadoDeSesion.Activa)]
    [TestCase(true, EstadoDeSesion.Bloqueada)]
    [Description("Sin cuenta: Ninguno arranca Activa (como el caso base); Sistema arranca Bloqueada siempre")]
    public void AlArrancarSinCuenta(bool conDesbloqueo, EstadoDeSesion esperado) =>
        Assert.That(TransicionesDeSesion.AlArrancarSinCuenta(conDesbloqueo), Is.EqualTo(esperado));

    [TestCase(EstadoDeSesion.Activa, EventoDeSesion.Bloquear, EstadoDeSesion.Bloqueada)]
    [TestCase(EstadoDeSesion.Bloqueada, EventoDeSesion.DesbloqueoExitoso, EstadoDeSesion.Activa)]
    [TestCase(EstadoDeSesion.Bloqueada, EventoDeSesion.DesbloqueoCancelado, EstadoDeSesion.Bloqueada)]
    [TestCase(EstadoDeSesion.Bloqueada, EventoDeSesion.Bloquear, EstadoDeSesion.Bloqueada)]
    [TestCase(EstadoDeSesion.Activa, EventoDeSesion.DesbloqueoExitoso, EstadoDeSesion.Activa)]
    // Clave invalidada: sin cuenta no va a SinCuenta (no hay cuenta que pedir); sigue Bloqueada hasta reconfigurar.
    [TestCase(EstadoDeSesion.Bloqueada, EventoDeSesion.ClaveInvalidada, EstadoDeSesion.Bloqueada)]
    // Los eventos de la cuenta no mueven la máquina sin cuenta.
    [TestCase(EstadoDeSesion.Activa, EventoDeSesion.Cierre, EstadoDeSesion.Activa)]
    [TestCase(EstadoDeSesion.Activa, EventoDeSesion.SesionVencida, EstadoDeSesion.Activa)]
    [TestCase(EstadoDeSesion.Activa, EventoDeSesion.RenovacionRechazada, EstadoDeSesion.Activa)]
    [TestCase(EstadoDeSesion.Activa, EventoDeSesion.IngresoIniciado, EstadoDeSesion.Activa)]
    [TestCase(EstadoDeSesion.Bloqueada, EventoDeSesion.Cierre, EstadoDeSesion.Bloqueada)]
    public void SiguienteSinCuenta(EstadoDeSesion actual, EventoDeSesion evento, EstadoDeSesion esperado) =>
        Assert.That(TransicionesDeSesion.SiguienteSinCuenta(actual, evento), Is.EqualTo(esperado));

    [Test]
    [Description("Con cuenta, la clave invalidada desde Bloqueada sigue yendo a SinCuenta (rige lo de antes)")]
    public void ConCuentaLaClaveInvalidadaSigueComoAntes() =>
        Assert.That(TransicionesDeSesion.Siguiente(EstadoDeSesion.Bloqueada, EventoDeSesion.ClaveInvalidada), Is.EqualTo(EstadoDeSesion.SinCuenta));

    [Test]
    [Description("El bloqueo al volver de segundo plano vale igual sin cuenta: Activa, activado y pasado el umbral")]
    public void BloqueoAlVolverSinCuenta()
    {
        var ahora = DateTimeOffset.UtcNow;
        var umbral = ParametrosDeSesion.BloqueoTrasSegundoPlano;
        Assert.Multiple(() =>
        {
            Assert.That(TransicionesDeSesion.DebeBloquearAlVolver(EstadoDeSesion.Activa, true, ahora - umbral, ahora, umbral), Is.True);
            Assert.That(TransicionesDeSesion.DebeBloquearAlVolver(EstadoDeSesion.Activa, true, ahora - umbral + TimeSpan.FromSeconds(1), ahora, umbral), Is.False);
            // Ninguno: nunca activado, nunca bloquea.
            Assert.That(TransicionesDeSesion.DebeBloquearAlVolver(EstadoDeSesion.Activa, false, ahora - TimeSpan.FromHours(1), ahora, umbral), Is.False);
        });
    }

    // --- La regla según la pieza ----------------------------------------------------------------------------------

    [TestCase(29, true)]
    [TestCase(34, false)]
    [TestCase(34, true)]
    [Description("Con Ninguno, NoDisponible y sin motivo, cumpla o no el teléfono")]
    public void ReglaConNinguno(int api, bool seguro) =>
        Assert.That(ReglaDelDesbloqueo.Evaluar(PiezaDeDesbloqueo.Ninguno, api, seguro, activado: true),
            Is.EqualTo((DesbloqueoLocal.NoDisponible, (string?)null)));

    [TestCase(29, true, DesbloqueoLocal.NoDisponible, ReglaDelDesbloqueo.MotivoApiVieja)]
    [TestCase(30, false, DesbloqueoLocal.NoDisponible, ReglaDelDesbloqueo.MotivoSinBloqueo)]
    [TestCase(30, true, DesbloqueoLocal.Activado, null)]
    [Description("Con Sistema, la regla de siempre: Android 11 (API 30) o más y bloqueo de pantalla")]
    public void ReglaConSistema(int api, bool seguro, DesbloqueoLocal esperado, string? motivo) =>
        Assert.That(ReglaDelDesbloqueo.Evaluar(PiezaDeDesbloqueo.Sistema, api, seguro, activado: true), Is.EqualTo((esperado, motivo)));

    // --- El dueño de lo pendiente ---------------------------------------------------------------------------------

    [Test]
    [Description("Sin cuenta, lo pendiente sigue saliendo con la app bloqueada (ADR-0002 §2)")]
    public void SinCuentaBloqueadaLoPendienteSale() =>
        Assert.That(PropiedadDelOutbox.PuedeEnviarse("disp:1", "disp:1", SinCuentaBloqueada), Is.True);

    [Test]
    [Description("Con cuenta y bloqueada, no sale (la regla de antes: sólo con la sesión Activa)")]
    public void ConCuentaBloqueadaNoSale() =>
        Assert.That(PropiedadDelOutbox.PuedeEnviarse("api:7", "api:7",
            new SesionInformada(ModoDeSesion.Api, EstadoDeSesion.Bloqueada, "ana", DesbloqueoLocal.Activado)), Is.False);

    [Test]
    [Description("Bloqueada o no, una fila de otro dueño nunca sale")]
    public void SinCuentaOtroDuenoNoSale() =>
        Assert.That(PropiedadDelOutbox.PuedeEnviarse("disp:otro", "disp:1", SinCuentaBloqueada), Is.False);

    // --- La entrada de la política --------------------------------------------------------------------------------

    private static readonly AccionDeclarada Local = new("notas.ver", ClaseDeAccion.SoloLocal, ["notas.ver"], "Ver notas");
    private static readonly AccionDeclarada Encolable = new("actas.alta", ClaseDeAccion.Encolable, ["actas.alta"], "Alta de acta");

    [Test]
    [Description("Sin cuenta y bloqueada: la entrada se cierra y las acciones del contenido quedan bloqueadas")]
    public void SinCuentaBloqueadaLasAccionesQuedanBloqueadas()
    {
        var local = EvaluadorDeAcciones.Evaluar(Local, EstadoDeRed.EnLinea, SinCuentaBloqueada);
        var encolable = EvaluadorDeAcciones.Evaluar(Encolable, EstadoDeRed.SinRed, SinCuentaBloqueada);
        Assert.Multiple(() =>
        {
            Assert.That(local.Permitida, Is.False);
            Assert.That(local.Motivo, Is.EqualTo("Desbloqueá la app"));
            Assert.That(encolable.Permitida, Is.False);
        });
    }

    [Test]
    [Description("Sin cuenta y desbloqueada, todo como en el caso base (la entrada abierta)")]
    public void SinCuentaActivaComoElCasoBase()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EvaluadorDeAcciones.Evaluar(Local, EstadoDeRed.SinRed, SinCuentaActiva).Permitida, Is.True);
            Assert.That(EvaluadorDeAcciones.Evaluar(Encolable, EstadoDeRed.EnLinea, SinCuentaActiva),
                Is.EqualTo(EvaluadorDeAcciones.Evaluar(Encolable, EstadoDeRed.EnLinea, SesionInformada.PorDispositivo)));
        });
    }

    // --- La pantalla que tapa el contenido ------------------------------------------------------------------------

    [TestCase(ModoDeSesion.Dispositivo, EstadoDeSesion.Bloqueada, false, true, PantallaDeSesion.Desbloqueo)]
    [TestCase(ModoDeSesion.Api, EstadoDeSesion.Bloqueada, false, true, PantallaDeSesion.Desbloqueo)]
    [TestCase(ModoDeSesion.Dispositivo, EstadoDeSesion.Activa, false, true, PantallaDeSesion.Ninguna)]
    [TestCase(ModoDeSesion.Dispositivo, EstadoDeSesion.Activa, true, false, PantallaDeSesion.Ninguna)]
    // Con FcPantallasDeSesion=Contenido y sin Sistema, el cascarón no pone nada (la puerta es del contenido).
    [TestCase(ModoDeSesion.Oidc, EstadoDeSesion.Bloqueada, false, false, PantallaDeSesion.Ninguna)]
    [TestCase(ModoDeSesion.Api, EstadoDeSesion.SinCuenta, false, true, PantallaDeSesion.Ninguna)]
    [TestCase(ModoDeSesion.Api, EstadoDeSesion.SinCuenta, true, true, PantallaDeSesion.Ingreso)]
    [TestCase(ModoDeSesion.Oidc, EstadoDeSesion.Bloqueada, true, false, PantallaDeSesion.Desbloqueo)]
    [TestCase(ModoDeSesion.Api, EstadoDeSesion.Vencida, true, true, PantallaDeSesion.Ninguna)]
    [Description("Con Sistema, Bloqueada tapa el contenido siempre; lo demás, sólo con cuenta y pantallas del cascarón")]
    public void PantallaBuscada(ModoDeSesion modo, EstadoDeSesion estado, bool pantallasEnElCascaron, bool conDesbloqueo, PantallaDeSesion esperada) =>
        Assert.That(PantallasDeSesion.Buscada(new SesionInformada(modo, estado, null, DesbloqueoLocal.Activado), pantallasEnElCascaron, conDesbloqueo),
            Is.EqualTo(esperada));
}
