using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Definiciones;

namespace UICascaron.Core.Tests;

/// <summary>
/// El validador de definiciones, por tipo de pregunta y sin ningún negocio: lo usan el motor de encuestas del
/// contenido y el receptor. Antes del corte (T1-5) lo cubría sobre todo la equivalencia con EncuestaService del caso
/// base, que salió del framework; estas pruebas lo sostienen solas. Usa la definición genérica de la PoC
/// (definiciones/poc-formulario), que trae una pregunta de cada tipo.
/// </summary>
[TestFixture]
public class DefinicionValidatorTests
{
    private static readonly DefinicionEncuesta V1 = DefinicionEncuesta.Leer(File.ReadAllText(
        Path.Combine(TestContext.CurrentContext.TestDirectory, "definiciones", "poc-formulario", "v1.json")));

    private static PreguntaDeEncuesta P(string id) => V1.Pasos.SelectMany(p => p.Preguntas).Single(q => q.Id == id);

    [TestCase("Ana", true)]
    [TestCase("  Ana  ", true)]
    [TestCase("An", false)]
    [TestCase("   ", false)]
    public void Texto_respeta_el_largo_minimo_sin_contar_espacios(string valor, bool valida) =>
        Assert.That(DefinicionValidator.EsValida(P("nombre"), valor), Is.EqualTo(valida));

    [TestCase(0, true)]
    [TestCase(130, true)]
    [TestCase(-1, false)]
    [TestCase(131, false)]
    public void Entero_respeta_el_rango(int valor, bool valida) =>
        Assert.That(DefinicionValidator.EsValida(P("edad"), valor), Is.EqualTo(valida));

    [Test]
    public void Entero_no_acepta_otro_tipo() =>
        Assert.That(DefinicionValidator.EsValida(P("edad"), "30"), Is.False, "un entero que llega como texto no vale");

    [TestCase(0.0, true)]
    [TestCase(1000.0, true)]
    [TestCase(1000.5, false)]
    [TestCase(-0.1, false)]
    public void Decimal_respeta_el_rango(double valor, bool valida) =>
        Assert.That(DefinicionValidator.EsValida(P("medida"), valor), Is.EqualTo(valida));

    [TestCase("prueba", true)]
    [TestCase("otro", true)]
    [TestCase("inexistente", false)]
    public void Opcion_unica_tiene_que_ser_una_de_las_opciones_fijas(string clave, bool valida) =>
        Assert.That(DefinicionValidator.EsValida(P("motivo"), clave), Is.EqualTo(valida));

    [Test]
    public void Opcion_multiple_pide_el_minimo_y_sólo_claves_conocidas()
    {
        Assert.That(DefinicionValidator.EsValida(P("etiquetas"), new[] { "a", "c" }), Is.True);
        Assert.That(DefinicionValidator.EsValida(P("etiquetas"), Array.Empty<string>()), Is.False, "obligatoria y vacía");
        Assert.That(DefinicionValidator.EsValida(P("etiquetas"), new[] { "a", "z" }), Is.False, "una clave desconocida");
    }

    [Test]
    public void Una_pregunta_opcional_vacia_vale_y_si_tiene_valor_se_valida()
    {
        var v2 = DefinicionEncuesta.Leer(File.ReadAllText(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "definiciones", "poc-formulario", "v2.json")));
        var comentario = v2.Pasos.SelectMany(p => p.Preguntas).Single(q => q.Id == "comentario");

        Assert.That(comentario.Obligatoria, Is.False);
        Assert.That(DefinicionValidator.EsValida(comentario, null), Is.True);
        Assert.That(DefinicionValidator.EsValida(comentario, ""), Is.True);
        Assert.That(DefinicionValidator.EsValida(comentario, "ok"), Is.False, "con valor, rige el largo mínimo");
    }

    [Test]
    public void ValidarPaso_devuelve_un_error_por_pregunta_invalida_con_su_mensaje()
    {
        var errores = DefinicionValidator.ValidarPaso(V1, 1, new Dictionary<string, object?>
        {
            ["nombre"] = "Ana",
            ["edad"] = 200,
            ["medida"] = null,
        });

        Assert.That(errores.Keys, Is.EquivalentTo(new[] { "edad", "medida" }));
        Assert.That(errores["edad"], Is.EqualTo(P("edad").MensajeDeError));
        Assert.That(DefinicionValidator.ValidarPaso(V1, 3, new Dictionary<string, object?>()), Is.Empty, "un paso que no existe no valida nada");
    }
}
