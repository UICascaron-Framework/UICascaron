using UICascaron.Core.Auth;

namespace UICascaron.Core.Tests.Auth;

/// <summary>ADR-0002 §2 y §3 — -p:FcIngreso: valores, modo de ingreso derivado y lo que el cascarón exige al contenido.</summary>
[TestFixture]
public class PiezasDeAutenticacionTests
{
    [TestCase("", ModoDeSesion.Dispositivo)]
    [TestCase(null, ModoDeSesion.Dispositivo)]
    [TestCase("Ninguno", ModoDeSesion.Dispositivo)]
    [TestCase("Api", ModoDeSesion.Api)]
    [TestCase("api", ModoDeSesion.Api)]
    [TestCase(" OIDC ", ModoDeSesion.Oidc)]
    public void LeeLosValoresDeFcIngreso(string? valor, ModoDeSesion esperado) =>
        Assert.That(PiezasDeAutenticacion.LeerIngreso(valor), Is.EqualTo(esperado));

    [TestCase("Formulario")]
    [TestCase("Navegador")]
    [TestCase("Dispositivo")]
    [Description("Un valor desconocido no se adivina (los viejos de FcModoDeIngreso tampoco)")]
    public void UnValorDesconocidoEsError(string valor) =>
        Assert.Throws<FormatException>(() => PiezasDeAutenticacion.LeerIngreso(valor));

    [TestCase(ModoDeSesion.Dispositivo, null)]
    [TestCase(ModoDeSesion.Api, ModoDeIngreso.Formulario)]
    [TestCase(ModoDeSesion.Oidc, ModoDeIngreso.Navegador)]
    [Description("El modo de ingreso ya no se configura: sale de FcIngreso")]
    public void ElModoDeIngresoSaleDelIngreso(ModoDeSesion ingreso, ModoDeIngreso? esperado) =>
        Assert.That(new PiezasDeAutenticacion(ingreso).ModoDeIngreso, Is.EqualTo(esperado));

    [Test]
    [Description("Con Api, el contenido tiene que declarar auth.session 2.0.0 o más en requires")]
    public void ConApiSeExigeAuthSession2EnRequires()
    {
        var requisitos = new PiezasDeAutenticacion(ModoDeSesion.Api).RequisitosDelContenido;

        Assert.That(requisitos, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(requisitos[0].Id, Is.EqualTo("auth.session"));
            Assert.That(requisitos[0].Minima.ToString(), Is.EqualTo("2.0.0"));
            Assert.That(Contracts.Puente.CatalogoDeCapacidades.Buscar("auth.session")!.Version, Is.EqualTo(requisitos[0].Minima),
                "el catálogo tiene que traer la versión que el cascarón exige");
        });
    }

    [TestCase(ModoDeSesion.Dispositivo)]
    [TestCase(ModoDeSesion.Oidc)]
    [Description("Sin pieza nueva el predicado queda como estaba")]
    public void SinPiezaNuevaNoSeExigeNada(ModoDeSesion ingreso) =>
        Assert.That(new PiezasDeAutenticacion(ingreso).RequisitosDelContenido, Is.Empty);
}
