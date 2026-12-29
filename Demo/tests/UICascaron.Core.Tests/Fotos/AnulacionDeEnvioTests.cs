using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Outbox;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>El PO, 20/12/2026 (pregunta 8) — La anulación de una encuesta guardada: las reglas sin la base (02 §2.9).</summary>
public sealed class AnulacionDeEnvioTests
{
    private static readonly CuerpoDeAnulacion Previa = new("ya_respondio", null, 1_700_000_000_000, null, "ana");

    [TestCase("Pendiente", false)]
    [TestCase("Enviada", true)]
    [TestCase("EnRevision", true)]
    [TestCase("Rechazada", true)]
    [TestCase("Error", true)]
    [TestCase(null, true)]
    public void La_anulacion_nunca_sale_antes_que_la_original(string? estadoDeLaOriginal, bool sale) =>
        Assert.That(AnulacionDeEnvio.PuedeSalir(estadoDeLaOriginal), Is.EqualTo(sale));

    [Test]
    public void Sin_anulacion_previa_es_nueva_y_la_misma_otra_vez_es_repetida()
    {
        Assert.That(AnulacionDeEnvio.Decidir(null, new("ya_respondio"), null), Is.EqualTo(DecisionDeAnulacion.Nueva));
        Assert.That(AnulacionDeEnvio.Decidir(Previa, new("ya_respondio"), null), Is.EqualTo(DecisionDeAnulacion.Repetida));
    }

    [Test]
    public void ReemplazadaPor_nuevo_completa_y_despues_es_repetida()
    {
        Assert.That(AnulacionDeEnvio.Decidir(Previa, new("ya_respondio"), "r-2"), Is.EqualTo(DecisionDeAnulacion.Completa));
        var completa = Previa with { ReemplazadaPor = "r-2" };
        Assert.That(AnulacionDeEnvio.Decidir(completa, new("ya_respondio"), "r-2"), Is.EqualTo(DecisionDeAnulacion.Repetida));
        Assert.Throws<InvalidOperationException>(() => AnulacionDeEnvio.Decidir(completa, new("ya_respondio"), "r-3"));
    }

    [TestCase("error_de_carga", null)]
    [TestCase("ya_respondio", "otro texto")]
    public void Un_motivo_distinto_da_error(string codigo, string? texto) =>
        Assert.Throws<InvalidOperationException>(() => AnulacionDeEnvio.Decidir(Previa, new(codigo, texto), "r-2"));

    [TestCase("", false)]
    [TestCase("ya respondio", false)]
    [TestCase("ya_respondio", true)]
    public void El_codigo_se_valida_sin_interpretarlo(string codigo, bool vale)
    {
        Assert.That(AnulacionDeEnvio.ErrorDelCodigo(codigo) is null, Is.EqualTo(vale));
        Assert.That(AnulacionDeEnvio.ErrorDelCodigo(new string('x', AnulacionDeEnvio.LargoMaximoDelCodigo + 1)), Is.Not.Null);
    }

    [Test]
    public void ReemplazadaPor_no_puede_ser_la_misma_encuesta() =>
        Assert.Throws<ArgumentException>(() => AnulacionDeEnvio.Validar("r-1", new("error_de_carga"), "r-1"));

    [Test]
    public void La_clave_y_la_ruta_de_la_anulacion_salen_de_la_original()
    {
        var clave = AnulacionDeEnvio.ClaveDe("r/1");
        Assert.That(AnulacionDeEnvio.EsAnulacion(clave) && AnulacionDeEnvio.OriginalDe(clave) == "r/1");
        Assert.That(AnulacionDeEnvio.RutaDe("r/1"), Is.EqualTo("respuestas/r%2F1/anulacion"));
        Assert.That(AnulacionDeEnvio.SeReintenta(404) && !AnulacionDeEnvio.SeReintenta(409));
    }

    [Test]
    public void El_campo_anulada_de_outbox_items_sale_de_la_carga_de_la_anulacion()
    {
        var anulada = AnulacionDeEnvio.Informar((Previa with { ReemplazadaPor = "r-2" }).Escribir(), enviada: true);
        Assert.That(anulada, Is.EqualTo(new AnulacionDelEnvio("ya_respondio", null, 1_700_000_000_000, "r-2", true)));
        Assert.That(AnulacionDeEnvio.Informar(null, enviada: false), Is.Null);
    }

    [Test]
    public void Los_metodos_nuevos_estan_en_la_tabla_y_no_pasan_con_la_app_bloqueada()
    {
        var nombres = TablaDeMetodos.Metodos.Select(m => m.Nombre).ToHashSet();
        Assert.That(nombres, Does.Contain("outbox.anular").And.Contain("outbox.datos"));
        Assert.That(UICascaron.Core.Auth.PuertaDelDesbloqueo.PermiteConLaAppBloqueada("outbox.anular"), Is.False);
        Assert.That(UICascaron.Core.Auth.PuertaDelDesbloqueo.PermiteConLaAppBloqueada("outbox.datos"), Is.False);
    }

    [Test]
    [Description("Decisión 2 — El orden en una corrida del outbox: mientras la original está pendiente, sale sólo ella; " +
                 "la anulación sale en la vuelta siguiente, y si llega antes que la original, el 404 la deja para reintentar")]
    public void La_anulacion_sale_en_la_vuelta_despues_de_la_original()
    {
        var estados = new Dictionary<string, string> { ["c-1"] = "Pendiente", [AnulacionDeEnvio.ClaveDe("c-1")] = "Pendiente" };
        List<string> Salen() => estados.Where(e => e.Value == "Pendiente")
            .Where(e => !AnulacionDeEnvio.EsAnulacion(e.Key) || AnulacionDeEnvio.PuedeSalir(estados[AnulacionDeEnvio.OriginalDe(e.Key)]))
            .Select(e => e.Key).ToList();

        var primera = Salen();
        estados["c-1"] = "Enviada";
        var segunda = Salen();
        Assert.Multiple(() =>
        {
            Assert.That(primera, Is.EqualTo(new[] { "c-1" }));
            Assert.That(segunda, Is.EqualTo(new[] { AnulacionDeEnvio.ClaveDe("c-1") }));
            Assert.That(AnulacionDeEnvio.SeReintenta(404), Is.True);
            Assert.That(AnulacionDeEnvio.SeReintenta(409), Is.False);
        });
    }
}
