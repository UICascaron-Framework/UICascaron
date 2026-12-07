using UICascaron.Core.Definiciones;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;

namespace UICascaron.Core.Tests;

/// <summary>
/// El formulario genérico de la PoC, escrito como datos (P1, P11): definiciones/poc-formulario. Antes del corte
/// (T1-5) estas pruebas también ataban la encuesta de movilidad al dominio portado del caso base; eso salió con el
/// dominio (etiqueta antes-del-corte). Las pruebas por tipo del validador están en DefinicionValidatorTests.
/// </summary>
[TestFixture]
public class DefinicionTests
{
    private static DefinicionEncuesta Leer(string archivo) =>
        DefinicionEncuesta.Leer(File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "definiciones", "poc-formulario", archivo)));

    private static DefinicionEncuesta V1 => Leer("v1.json");
    private static DefinicionEncuesta V2 => Leer("v2.json");

    [Test]
    public void LasDosVersionesSeLeenConElContrato()
    {
        Assert.That(V1.Referencia, Is.EqualTo(new ReferenciaDeDefinicion("poc-formulario", 1)));
        Assert.That(V2.Referencia, Is.EqualTo(new ReferenciaDeDefinicion("poc-formulario", 2)));
        Assert.That(V1.CompatibleConContenido.Contiene(VersionSemantica.Parse("1.0.0+abc1234")), Is.True);
        Assert.That(V1.CompatibleConContenido.Contiene(VersionSemantica.Parse("2.0.0")), Is.False);
    }

    [Test]
    [Description("P13.8 — La v2 es una evolución compatible: no cambia ni el id ni el tipo de lo publicado")]
    public void V2EsEvolucionCompatibleDeV1()
    {
        var v1 = V1;
        var v2 = V2;
        var enV2 = v2.Preguntas.ToDictionary(p => p.Id);

        Assert.That(v2.EncuestaId, Is.EqualTo(v1.EncuestaId));
        Assert.That(v2.Version, Is.GreaterThan(v1.Version));
        foreach (var publicada in v1.Preguntas)
        {
            Assert.That(enV2.ContainsKey(publicada.Id), Is.True, publicada.Id);
            Assert.That(enV2[publicada.Id].Tipo, Is.EqualTo(publicada.Tipo), publicada.Id);
        }
    }

    [Test]
    [Description("La pregunta nueva de la v2 es opcional: vacía vale; con texto, pide 3 caracteres")]
    public void ComentarioOpcionalDeV2()
    {
        var comentario = V2.Preguntas.Single(p => p.Id == "comentario");

        Assert.That(DefinicionValidator.EsValida(comentario, null), Is.True);
        Assert.That(DefinicionValidator.EsValida(comentario, "  "), Is.True);
        Assert.That(DefinicionValidator.EsValida(comentario, "ok"), Is.False);
        Assert.That(DefinicionValidator.EsValida(comentario, "bien"), Is.True);
    }
}
