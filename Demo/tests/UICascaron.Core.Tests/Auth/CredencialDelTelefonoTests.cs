using UICascaron.Core.Auth;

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
