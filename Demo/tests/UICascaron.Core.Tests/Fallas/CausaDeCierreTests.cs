using UICascaron.Core.Fallas;

namespace UICascaron.Core.Tests.Fallas;

[TestFixture]
public class CausaDeCierreTests
{
    // Los códigos son los de https://developer.android.com/reference/android/app/ApplicationExitInfo (API 30 a 37).
    [TestCase(3, ClaseDeCierre.BajoMemoria)]
    [TestCase(17, ClaseDeCierre.BajoMemoria)]
    [TestCase(5, ClaseDeCierre.FallaNativa)]
    [TestCase(6, ClaseDeCierre.Anr)]
    [TestCase(4, ClaseDeCierre.FallaAdministrada)]
    [TestCase(0, ClaseDeCierre.Otro)]
    [TestCase(2, ClaseDeCierre.Otro)]
    [TestCase(13, ClaseDeCierre.Otro)]
    [TestCase(14, ClaseDeCierre.Otro)]
    [TestCase(99, ClaseDeCierre.Otro)]
    [Description("Clasificación pura: LOW_MEMORY y MEMORY_LIMITER, bajo memoria; CRASH_NATIVE, falla nativa; ANR; CRASH, falla administrada; el resto, y un código desconocido, otro")]
    public void Clasifica(int codigo, ClaseDeCierre esperada) =>
        Assert.That(CausaDeCierre.Clasificar(codigo), Is.EqualTo(esperada));

    [TestCase(10, 9, false)]   // USER_REQUESTED: forzar la detención, quitarla de recientes
    [TestCase(11, 0, false)]   // USER_STOPPED
    [TestCase(8, 0, false)]    // PERMISSION_CHANGE
    [TestCase(15, 0, false)]   // PACKAGE_STATE_CHANGE
    [TestCase(16, 0, false)]   // PACKAGE_UPDATED
    [TestCase(1, 0, false)]    // EXIT_SELF con 0
    [TestCase(1, 1, true)]     // EXIT_SELF con otro estado
    [TestCase(2, 9, true)]     // SIGNALED con SIGKILL: puede ser memoria en un teléfono que no informa LOW_MEMORY
    [TestCase(3, 0, true)]
    [TestCase(4, 0, true)]
    [TestCase(5, 0, true)]
    [TestCase(6, 0, true)]
    [TestCase(13, 0, true)]
    [TestCase(99, 0, true)]
    [Description("Lo que la persona pidió o esperaba no se avisa; lo demás sí, incluido un código desconocido")]
    public void DecideSiEsInesperado(int codigo, int estado, bool inesperado) =>
        Assert.That(CausaDeCierre.EsInesperado(codigo, estado), Is.EqualTo(inesperado));

    [Test]
    [Description("Cada clase tiene su texto para la persona, distinto de los demás, y cada código conocido su nombre de Android")]
    public void TextosYNombres()
    {
        var textos = Enum.GetValues<ClaseDeCierre>().Select(CausaDeCierre.Texto).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(textos, Is.Unique);
            Assert.That(textos.All(t => t.Length > 10 && !t.EndsWith('.')), Is.True, "van después de «La app se cerró la última vez: »");
            Assert.That(Enumerable.Range(0, 19).Select(CausaDeCierre.Nombre), Has.None.StartsWith("código"));
            Assert.That(CausaDeCierre.Nombre(3), Is.EqualTo("LOW_MEMORY"));
            Assert.That(CausaDeCierre.Nombre(42), Is.EqualTo("código 42"));
        });
    }
}
