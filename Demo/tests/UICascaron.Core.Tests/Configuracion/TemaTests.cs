using System.Text.Json;
using System.Text.RegularExpressions;
using UICascaron.Core.Configuracion;
using UICascaron.Core.Contracts;

namespace UICascaron.Core.Tests.Configuracion;

/// <summary>
/// El PO, 20/12/2026 (pregunta 5) — «El tema es del usuario, por accesibilidad»: la resolución de ui.tema, las claves de
/// color de las barras en los dos temas y el aviso al contenido cuando el sistema cambia de tema con la app abierta.
/// </summary>
[TestFixture]
public sealed class TemaTests
{
    private static readonly VersionSemantica App = VersionSemantica.Parse("1.0.0");
    private AlmacenDeAjustesEnMemoria _almacen = null!;

    [SetUp]
    public void Preparar() => _almacen = new AlmacenDeAjustesEnMemoria();

    private ServicioDeConfiguracion Servicio() =>
        new(EsquemaDeAjustes.Demo(App), _almacen, () => DuenoDeElecciones.Instalacion("inst-1"));

    private static JsonElement J(object valor) => JsonSerializer.SerializeToElement(valor);

    private static CapaDelAdministrador Capa(params AjusteDelAdministrador[] ajustes) => new(new(1, 1), ajustes);

    [TestCase("sistema", "sistema")]
    [TestCase("claro", "claro")]
    [TestCase("oscuro", "oscuro")]
    [TestCase(null, "sistema")]
    [TestCase("otro", "sistema")]
    public void Resolucion_del_valor(string? valor, string esperado) =>
        Assert.That(ResolucionDelTema.Resolver(valor), Is.EqualTo(esperado));

    // «sistema» sigue al sistema, claro y oscuro; «claro» y «oscuro» no lo miran.
    [TestCase("sistema", false, false)]
    [TestCase("sistema", true, true)]
    [TestCase("claro", true, false)]
    [TestCase("claro", false, false)]
    [TestCase("oscuro", false, true)]
    [TestCase("oscuro", true, true)]
    public void Se_ve_oscuro(string valor, bool sistemaOscuro, bool oscuro) =>
        Assert.That(ResolucionDelTema.EsOscuro(valor, sistemaOscuro), Is.EqualTo(oscuro));

    [Test] // Sin configuración del cascarón, el tema sigue al sistema.
    public void Sin_servicio_es_sistema() => Assert.That(ResolucionDelTema.Resolver((ServicioDeConfiguracion?)null), Is.EqualTo("sistema"));

    [Test] // El administrador sugiere el tema base; la elección del usuario lo pisa.
    public void El_sugerido_del_administrador_rige_hasta_que_el_usuario_elige()
    {
        var s = Servicio();
        Assert.That(ResolucionDelTema.Resolver(s), Is.EqualTo("sistema"));
        s.Recibir(Capa(new AjusteDelAdministrador("ui.tema", J("oscuro"), ModoDelAdministrador.Sugerido, "Recomendado")));
        s.AplicarPendiente();
        Assert.That(ResolucionDelTema.Resolver(s), Is.EqualTo("oscuro"));
        Assert.That(s.Fijar("ui.tema", J("claro")).Exito);
        Assert.That(ResolucionDelTema.Resolver(s), Is.EqualTo("claro"));
    }

    [Test] // El tema es del usuario: un «fijo» del administrador sobre ui.tema no rige.
    public void El_administrador_no_puede_fijar_el_tema()
    {
        var s = Servicio();
        s.Recibir(Capa(new AjusteDelAdministrador("ui.tema", J("oscuro"), ModoDelAdministrador.Fijo, "Política del área")));
        s.AplicarPendiente();
        Assert.That(ResolucionDelTema.Resolver(s), Is.EqualTo("sistema"));
        Assert.That(s.Fijar("ui.tema", J("claro")).Exito);
        Assert.That(ResolucionDelTema.Resolver(s), Is.EqualTo("claro"));
    }

    // Cada clave de color de las barras existe en Tokens.xaml, en los dos temas. Una clave que no existe (como
    // «SurfaceOscuroOscuro», que cerraba la app) falla acá y no en el teléfono.
    [TestCase(false)]
    [TestCase(true)]
    public void Las_claves_de_las_barras_existen(bool oscuro)
    {
        var (estado, navegacion) = ResolucionDelTema.ClavesDeLasBarras(oscuro);
        var claves = ClavesDeTokens();
        Assert.That(claves, Does.Contain(estado), $"barra de estado, oscuro={oscuro}");
        Assert.That(claves, Does.Contain(navegacion), $"barra de navegación, oscuro={oscuro}");
    }

    [Test] // La comprobación de arriba distingue: la clave del cierre no está en Tokens.xaml.
    public void La_clave_del_cierre_no_existe() => Assert.That(ClavesDeTokens(), Does.Not.Contain("SurfaceOscuroOscuro"));

    // Tema en vivo: con «sistema», el cambio del sistema llega al contenido; con «claro» u «oscuro», no llega.
    [TestCase("sistema", true, "uicascaronTema.sistema(true)")]
    [TestCase("sistema", false, "uicascaronTema.sistema(false)")]
    [TestCase("claro", true, null)]
    [TestCase("oscuro", false, null)]
    public void El_cambio_del_sistema_llega_al_contenido_solo_con_sistema(string valor, bool sistemaOscuro, string? llamada)
    {
        var script = ResolucionDelTema.ScriptAlContenido(valor, sistemaOscuro);
        if (llamada is null) Assert.That(script, Is.Null);
        else Assert.That(script, Does.Contain(llamada));
    }

    [Test] // La función que llama el cascarón existe en js/tema.js del Kit.
    public void La_funcion_del_contenido_existe_en_tema_js() =>
        Assert.That(File.ReadAllText(Fuente("src/UICascaron.Content.Kit/wwwroot/js/tema.js")), Does.Contain("sistema: function (oscuro)"));

    private static HashSet<string> ClavesDeTokens() =>
        [.. Regex.Matches(File.ReadAllText(Fuente("src/UICascaron.Shell/Estilo/Tokens.xaml")), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value)];

    /// <summary>Un archivo de la solución, buscando hacia arriba desde la carpeta de las pruebas.</summary>
    private static string Fuente(string relativa)
    {
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, relativa))) return Path.Combine(d.FullName, relativa);
        throw new FileNotFoundException($"No está {relativa} hacia arriba de las pruebas.");
    }
}
