using UICascaron.Core.Contracts;

namespace UICascaron.Core.Tests;

/// <summary>R-0008 — La barra del cascarón muestra el nombre de la app, no el del framework.</summary>
[TestFixture]
public class TitulosDelCascaronTests
{
    [Test]
    public void LaBarraDelContenidoLlevaElNombreDeLaApp() =>
        Assert.That(TitulosDelCascaron.DelContenido("guia-movil", VersionSemantica.Parse("1.1.0+local")),
            Is.EqualTo("guia-movil · contenido 1.1.0+local"));

    [Test]
    public void SinVersionDelContenidoQuedaSoloElNombre() =>
        Assert.That(TitulosDelCascaron.DelContenido("guia-movil", null), Is.EqualTo("guia-movil"));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void SinNombreDeLaPlataformaQuedaElDelFramework(string? nombre) =>
        Assert.That(TitulosDelCascaron.Nombre(nombre), Is.EqualTo(TitulosDelCascaron.PorDefecto));

    [Test]
    public void ElNombreSeMuestraSinEspaciosDeMas() =>
        Assert.That(TitulosDelCascaron.Nombre("  Relevamiento Vial "), Is.EqualTo("Relevamiento Vial"));
}
