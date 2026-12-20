using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UICascaron.Gate.Tests.Infraestructura;

namespace UICascaron.Gate.Tests.Cascaron;

/// <summary>
/// ADR-0003 — Las pantallas propias del cascarón toman el estilo de los tokens (src/UICascaron.Shell/Estilo/): ningún
/// color escrito a mano, ninguna clave que no exista (falla recién al abrir la pantalla) y la marca nativa (arranque e
/// ícono) con el Primario de los tokens. Sin MAUI: se leen los archivos y el target del color corre con MSBuild solo.
/// </summary>
[TestFixture]
public class PantallasDelCascaronTests
{
    private static readonly string Shell = Repositorio.Ruta("src/UICascaron.Shell");

    private static IEnumerable<string> Xaml() =>
        Directory.EnumerateFiles(Shell, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && Path.GetFileName(f) != "Tokens.xaml");

    private static string PrimarioDeLosTokens()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2009/xaml";
        return XDocument.Load(Path.Combine(Shell, "Estilo/Tokens.xaml")).Root!.Elements()
            .Single(e => (string?)e.Attribute(x + "Key") == "Primario").Value.Trim();
    }

    [Test]
    [Description("Guia-De-Estilo §4: ninguna página ni estilo del cascarón escribe un color #… a mano")]
    public void NingunColorLiteral()
    {
        var conLiteral = Xaml().Where(f => Regex.IsMatch(File.ReadAllText(f), "\"#[0-9A-Fa-f]{3,8}\"")).ToList();
        Assert.That(conLiteral, Is.Empty, "Colores escritos a mano: usá una clave de Estilo/Tokens.xaml");
    }

    [Test]
    [Description("Cada {StaticResource X} de las pantallas existe en Tokens.xaml o en Componentes.xaml")]
    public void CadaClaveExiste()
    {
        var definidas = new[] { "Estilo/Tokens.xaml", "Estilo/Componentes.xaml" }
            .SelectMany(a => Regex.Matches(File.ReadAllText(Path.Combine(Shell, a)), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value))
            .ToHashSet();
        var faltan = Xaml()
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{StaticResource\s+([^}\s]+)\}").Select(m => $"{Path.GetFileName(f)}: {m.Groups[1].Value}"))
            .Where(u => !definidas.Contains(u[(u.IndexOf(": ", StringComparison.Ordinal) + 2)..]))
            .ToList();
        Assert.That(faltan, Is.Empty);
    }

    [Test]
    [Description("El arranque y el ícono están declarados, y el tema de MainActivity no tapa el arranque")]
    public void ArranqueEIconoDeclarados()
    {
        var proyecto = File.ReadAllText(Path.Combine(Shell, "UICascaron.Shell.csproj"));
        Assert.That(proyecto, Does.Contain("<MauiSplashScreen Include=\"Resources/Splash/emblema.svg\""));
        Assert.That(proyecto, Does.Contain("<MauiIcon Include=\"Resources/AppIcon/icono.svg\""));
        Assert.That(File.ReadAllText(Path.Combine(Shell, "Platforms/Android/MainActivity.cs")), Does.Contain("Theme = \"@style/Maui.SplashTheme\""));
        Assert.That(File.ReadAllText(Path.Combine(Shell, "Platforms/Android/AndroidManifest.xml")), Does.Contain("android:icon=\"@mipmap/icono\""));
    }

    [Test]
    [Description("EstiloDelCascaron.targets pone el Primario de Tokens.xaml como color del arranque y del ícono")]
    public void ElColorDeMarcaSaleDeLosTokens()
    {
        var carpeta = Directory.CreateTempSubdirectory("fc-marca-").FullName;
        try
        {
            var proyecto = Path.Combine(carpeta, "prueba.proj");
            File.WriteAllText(proyecto, $"""
                <Project>
                  <Import Project="{Path.Combine(Shell, "Estilo/EstiloDelCascaron.targets")}" />
                  <ItemGroup>
                    <MauiSplashScreen Include="emblema.svg" />
                    <MauiIcon Include="icono.svg" />
                  </ItemGroup>
                  <Target Name="Mostrar" DependsOnTargets="UICascaronColorDeMarca">
                    <Message Importance="high" Text="marca=@(MauiSplashScreen->'%(Color)')|@(MauiIcon->'%(Color)')" />
                  </Target>
                </Project>
                """);
            var inicio = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } d ? d : "dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = carpeta
            };
            foreach (var a in new[] { "msbuild", proyecto, "-t:Mostrar", "-nologo", "-nodeReuse:false", "-v:minimal" })
                inicio.ArgumentList.Add(a);
            using var proceso = Process.Start(inicio)!;
            var salida = proceso.StandardOutput.ReadToEnd() + proceso.StandardError.ReadToEnd();
            proceso.WaitForExit();

            var primario = PrimarioDeLosTokens();
            Assert.That(proceso.ExitCode, Is.Zero, salida);
            Assert.That(salida, Does.Contain($"marca={primario}|{primario}"), salida);
        }
        finally { Directory.Delete(carpeta, recursive: true); }
    }

    [Test]
    [Description("Diagnóstico: el título va solo en la barra nativa (ningún ToolbarItem le quita ancho) y «Actualizar» está en la página")]
    public void DiagnosticoDejaLaBarraAlTitulo()
    {
        XNamespace m = "http://schemas.microsoft.com/dotnet/2021/maui";
        var pagina = XDocument.Load(Path.Combine(Shell, "Pages/DiagnosticoPage.xaml"));
        Assert.That((string?)pagina.Root!.Attribute("Title"), Is.EqualTo("Diagnóstico"));
        Assert.That(pagina.Descendants(m + "ToolbarItem").Select(t => (string?)t.Attribute("Text")), Is.Empty,
            "Un ToolbarItem comparte la barra con el título y lo corta en un teléfono angosto o con la letra grande");
        Assert.That(pagina.Descendants(m + "Button").Count(b => (string?)b.Attribute("Text") == "Actualizar"
                                                            && (string?)b.Attribute("Clicked") == "AlActualizar"), Is.EqualTo(1),
            "«Actualizar» tiene que seguir en la página, como botón");
    }
}
