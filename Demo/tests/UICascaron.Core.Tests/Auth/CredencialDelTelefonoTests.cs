using UICascaron.Core.Auth;
using UICascaron.Core.Sync;

namespace UICascaron.Core.Tests.Auth;

/// <summary>El PO, 21/12/2026, K3 1 — Cuándo el teléfono pide su credencial y cuándo la olvida al cerrar sesión.</summary>
[TestFixture]
public class CredencialDelTelefonoTests
{
    [Test]
    public void SePideSoloConCuentaDeLaApiYSiNoLaTiene()
    {
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, true, "api:u-1", yaLaTiene: false), Is.True);
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, true, "api:u-1", yaLaTiene: true), Is.False);
        Assert.That(CredencialDelTelefono.HayQuePedirla(false, true, "api:u-1", yaLaTiene: false), Is.False);
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, true, null, yaLaTiene: false), Is.False);
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, segundoPlanoEncendido: false, "api:u-1", yaLaTiene: false), Is.False);   // D3
    }

    // D3 — En una instalación nueva la configuración llega después del ingreso (sin cuenta da 401): cuando el ajuste
    // deja de estar en apagado, la sesión vuelve a mirar si falta la credencial.
    [TestCase(SegundoPlano.Apagado, SegundoPlano.Cualquiera, true, TestName = "Al encenderse en cualquiera, se revisa")]
    [TestCase(SegundoPlano.Apagado, SegundoPlano.Wifi, true, TestName = "Al encenderse en wifi, se revisa")]
    [TestCase(SegundoPlano.Cualquiera, SegundoPlano.Wifi, false, TestName = "Entre dos encendidos, ya se revisó al ingresar")]
    [TestCase(SegundoPlano.Cualquiera, SegundoPlano.Apagado, false, TestName = "Al apagarse, no se pide")]
    [TestCase(SegundoPlano.Apagado, SegundoPlano.Apagado, false, TestName = "Apagado sigue apagado, no se pide")]
    public void AlEncenderseElAjusteSeRevisaLaCredencial(SegundoPlano anterior, SegundoPlano nuevo, bool revisar) =>
        Assert.That(CredencialDelTelefono.HayQueRevisarlaAlCambiarElAjuste(anterior, nuevo), Is.EqualTo(revisar));

    [Test]
    public void AlEncenderseDespuesDelIngresoSePideSiFalta()
    {
        // El ingreso pasó con el ajuste en apagado: no se pidió.
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, segundoPlanoEncendido: false, "api:u-1", yaLaTiene: false), Is.False);
        // Llega la configuración con cualquiera: se revisa y, con cuenta y sin credencial, se pide.
        Assert.That(CredencialDelTelefono.HayQueRevisarlaAlCambiarElAjuste(SegundoPlano.Apagado, SegundoPlano.Cualquiera), Is.True);
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, segundoPlanoEncendido: true, "api:u-1", yaLaTiene: false), Is.True);
        // Sin sesión con cuenta, o si ya la tiene, no.
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, true, null, yaLaTiene: false), Is.False);
        Assert.That(CredencialDelTelefono.HayQuePedirla(true, true, "api:u-1", yaLaTiene: true), Is.False);
    }

    [TestCase(0, true, TestName = "Al cerrar sin pendientes, se olvida")]
    [TestCase(1, false, TestName = "Al cerrar con pendientes, se guarda hasta que salgan")]
    [TestCase(7, false, TestName = "Con varios pendientes, también se guarda")]
    public void AlCerrarSesionSeOlvidaSoloSinPendientes(int pendientes, bool olvidar) =>
        Assert.That(CredencialDelTelefono.HayQueOlvidarla("api:u-1", duenoDeLaSesion: null, pendientes), Is.EqualTo(olvidar));

    [Test]
    public void LaDelDuenoDeLaSesionNoSeOlvidaAunqueNoTengaPendientes()
    {
        Assert.That(CredencialDelTelefono.HayQueOlvidarla("api:u-1", "api:u-1", 0), Is.False);
        // Otro dueño anterior que ya vació su cola sí se olvida.
        Assert.That(CredencialDelTelefono.HayQueOlvidarla("api:u-2", "api:u-1", 0), Is.True);
    }

    [Test]
    public void UnaPorDuenoYElIndiceSinRepetidos()
    {
        Assert.That(CredencialDelTelefono.ClaveDe("api:u-1"), Is.Not.EqualTo(CredencialDelTelefono.ClaveDe("api:u-2")));
        var indice = CredencialDelTelefono.EscribirIndice(["api:u-1", "api:u-2", "api:u-1"]);
        Assert.That(CredencialDelTelefono.LeerIndice(indice), Is.EqualTo(new[] { "api:u-1", "api:u-2" }));
        Assert.That(CredencialDelTelefono.LeerIndice(null), Is.Empty);
    }
}
