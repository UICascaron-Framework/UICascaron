using System.Reflection;
using UICascaron.Core.Auth;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Red;

namespace UICascaron.Gate.Tests.Contrato;

/// <summary>
/// P3 (folio 035) — «El refresh token nunca cruza el puente». Desde el puente 1.1 (folio 038) el contenido ve la sesión,
/// así que la compuerta mira que ningún campo del contrato ni de los tipos que viajan por él nombre un token o una
/// credencial. Es una red gruesa: un nombre inocente que contenga «token» la hace saltar, y entonces se discute en el PR.
/// </summary>
[TestFixture]
public class SinTokensEnElPuenteTests
{
    // «clave» no entra: claveIdempotencia es legítima (P13.6).
    // «renovacion»: la renovación del ingreso Api (ADR-0002) tampoco cruza el puente.
    private static readonly string[] Prohibidas = ["token", "secret", "password", "contrasena", "credencial", "verifier", "verificador", "renovacion"];

    private static bool Prohibido(string nombre) =>
        Prohibidas.Any(p => nombre.Contains(p, StringComparison.OrdinalIgnoreCase));

    [Test]
    [Description("P3 — Ningún parámetro, respuesta ni evento de la tabla de métodos nombra un token o una credencial")]
    public void LaTablaNoLlevaTokens()
    {
        // ADR-0002: las únicas excepciones son auth.signInWithPassword, el ingreso Api (la clave cruza una vez hacia la API
        // del producto), y auth.signInWithCode (puente 2.8.0, primera entrada: el código y la clave nueva, con la misma
        // regla); sus campos se revisan en LaCredencialCruzaUnaSolaVez. Su respuesta sí entra en la revisión general.
        var campos = TablaDeMetodos.Metodos
            .SelectMany(m => (MetodosDeLaCredencial.Contains(m.Nombre) ? m.Respuesta : m.Parametros.Concat(m.Respuesta))
                .Select(c => $"{(MetodosDeLaCredencial.Contains(m.Nombre) ? "" : m.Nombre)}: {c.Nombre} ({c.Tipo})"))
            .Concat(TablaDeMetodos.Eventos.SelectMany(e => e.Parametros.Select(c => $"evento {e.Nombre}: {c.Nombre} ({c.Tipo})")));

        Assert.That(campos.Where(Prohibido).ToList(), Is.Empty);
    }

    private const string MetodoDeLaCredencial = "auth.signInWithPassword";
    private const string MetodoDelCodigoDeAlta = "auth.signInWithCode";
    private static readonly string[] MetodosDeLaCredencial = [MetodoDeLaCredencial, MetodoDelCodigoDeAlta];

    [Test]
    [Description("Login tradicional, regla 2 — La credencial cruza el puente UNA vez, en un método específico, y nunca vuelve")]
    public void LaCredencialCruzaUnaSolaVez()
    {
        var metodo = TablaDeMetodos.Buscar(MetodoDeLaCredencial);
        var conCodigo = TablaDeMetodos.Buscar(MetodoDelCodigoDeAlta);
        Assert.That(metodo, Is.Not.Null);
        Assert.That(conCodigo, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(metodo!.Parametros.Select(c => c.Nombre), Is.EqualTo(new[] { "usuario", "clave" }));
            Assert.That(metodo.Respuesta.Select(c => c.Tipo), Is.EqualTo(new[] { "SesionInformada" }));
            // Puente 2.8.0: el canje del código de alta, con la misma regla; la respuesta es la sesión, sin tokens.
            Assert.That(conCodigo!.Parametros.Select(c => c.Nombre), Is.EqualTo(new[] { "codigo", "clave" }));
            Assert.That(conCodigo.Respuesta.Select(c => c.Tipo), Is.EqualTo(new[] { "SesionInformada" }));
            // config.set (puente 2.5, ADR-0005) es la única excepción nombrada: su «clave» es el nombre del ajuste,
            // no una credencial. Cualquier otro método que reciba «clave» hace fallar esta compuerta.
            Assert.That(TablaDeMetodos.Metodos.Where(m => m.Parametros.Any(c => c.Nombre == "clave")).Select(m => m.Nombre).Order(StringComparer.Ordinal),
                Is.EqualTo(new[] { MetodoDeLaCredencial, MetodoDelCodigoDeAlta, "config.set" }.Order(StringComparer.Ordinal)), "otro método recibe «clave»");
        });
    }

    [TestCase(typeof(SesionInformada))]
    [TestCase(typeof(EvaluacionDeAccion))]
    [TestCase(typeof(EstadoDeRedCombinado))]
    [Description("P3 — Los tipos que viajan por el puente no tienen propiedades de token o credencial")]
    public void LosTiposDelPuenteNoLlevanTokens(Type tipo)
    {
        var propiedades = tipo.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name);
        Assert.That(propiedades.Where(Prohibido).ToList(), Is.Empty, $"{tipo.Name} tiene propiedades prohibidas");
    }
}
