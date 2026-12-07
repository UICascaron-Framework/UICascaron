using System.Text.RegularExpressions;
using UICascaron.Gate.Tests.Infraestructura;

namespace UICascaron.Gate.Tests.Modelo;

/// <summary>
/// R-0003 — La autoprueba de datos del cascarón (src/UICascaron.Shell/Data/AutopruebaDeDatos.cs) es la única que
/// ejercita las consultas precompiladas: corre en el dispositivo. Si alguien agrega un método de lectura a IDb y no lo
/// suma a la autoprueba, esa consulta vuelve a quedar sin probar. Estas pruebas leen los dos textos, porque las suites
/// no compilan el cascarón (MAUI).
/// </summary>
[TestFixture]
public partial class AutopruebaDeDatosTests
{
    private static readonly string[] Lecturas = ["Obtener", "Listar", "Contar", "Leer", "Ultimos"];
    private static readonly string[] Escrituras = ["Abrir", "Guardar", "Borrar", "Actualizar", "Anotar", "Escribir"];

    private static IReadOnlyList<string> MetodosDeIDb() =>
        [.. MetodoDeInterfaz().Matches(File.ReadAllText(Repositorio.Ruta("src/UICascaron.Shell/Data/IDb.cs"))).Select(m => m.Groups[1].Value)];

    private static string Autoprueba() => File.ReadAllText(Repositorio.Ruta("src/UICascaron.Shell/Data/AutopruebaDeDatos.cs"));

    [Test]
    public void Cada_metodo_de_IDb_es_de_lectura_o_de_escritura()
    {
        var sinClase = MetodosDeIDb().Where(m => !Lecturas.Concat(Escrituras).Any(m.StartsWith)).ToList();
        Assert.That(MetodosDeIDb(), Is.Not.Empty, "no se leyó ningún método de IDb.cs: la prueba no prueba nada");
        Assert.That(sinClase, Is.Empty,
            "Métodos de IDb sin clasificar: si leen, su nombre empieza con " + string.Join("/", Lecturas) +
            " y van en la autoprueba; si escriben, con " + string.Join("/", Escrituras) + ".");
    }

    [Test]
    public void La_autoprueba_ejercita_cada_metodo_de_lectura_de_IDb()
    {
        var texto = Autoprueba();
        var faltan = MetodosDeIDb()
            .Where(m => Lecturas.Any(m.StartsWith))
            .Where(m => Regex.Matches(texto, $@"nameof\(IDb\.{m}\)").Count < 2) // en MetodosCubiertos y en su Probar(...)
            .ToList();

        Assert.That(faltan, Is.Empty,
            "La autoprueba de datos (R-0003) no ejercita estos métodos de lectura de IDb: sumarlos a MetodosCubiertos y probarlos con filas.");
    }

    [Test]
    public void La_autoprueba_exige_filas_y_no_acepta_cero() =>
        Assert.That(Autoprueba(), Does.Contain("filas >= 1"),
            "Con cero filas no se materializa nada y un modelo compilado roto pasaría (R-0003).");

    [GeneratedRegex(@"^\s*Task(?:<[^\n]*?>)?\s+(\w+)\s*\(", RegexOptions.Multiline)]
    private static partial Regex MetodoDeInterfaz();
}
