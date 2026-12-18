using System.Diagnostics;
using UICascaron.Gate.Tests.Infraestructura;

namespace UICascaron.Gate.Tests.Cascaron;

/// <summary>
/// ADR-0002 §3 — Las propiedades de compilación del ingreso (src/UICascaron.Shell/IngresoDelCascaron.targets), probadas
/// con MSBuild solo, sin MAUI: un proyecto mínimo importa el archivo y corre su validación con cada combinación.
/// Lo que se mira es lo que ve quien compila: si falla, que falle y diga el reemplazo; si pasa, con qué valores.
/// </summary>
[TestFixture]
public class PropiedadesDelIngresoTests
{
    private string _proyecto = null!;

    [OneTimeSetUp]
    public void CrearProyecto()
    {
        var carpeta = Directory.CreateTempSubdirectory("fc-ingreso-").FullName;
        _proyecto = Path.Combine(carpeta, "prueba.proj");
        var targets = Repositorio.Ruta("src/UICascaron.Shell/IngresoDelCascaron.targets");
        File.WriteAllText(_proyecto, $"""
            <Project>
              <PropertyGroup>
                <FcReceptorUrl Condition="'$(FcReceptorUrl)' == ''">https://receptor.example</FcReceptorUrl>
              </PropertyGroup>
              <Import Project="{targets}" />
              <Target Name="Mostrar" DependsOnTargets="FcValidarIngreso">
                <Message Importance="high" Text="FcIngreso=$(FcIngreso) FcApiUrl=$(FcApiUrl)" />
              </Target>
            </Project>
            """);
    }

    [OneTimeTearDown]
    public void Borrar() => Directory.Delete(Path.GetDirectoryName(_proyecto)!, recursive: true);

    [TestCase(new string[0], "FcIngreso=Ninguno FcApiUrl=")]
    [TestCase(new[] { "FcIngreso=Api" }, "FcIngreso=Api FcApiUrl=https://receptor.example")]
    [TestCase(new[] { "FcIngreso=Api", "FcApiUrl=https://api.example/v1" }, "FcIngreso=Api FcApiUrl=https://api.example/v1")]
    [TestCase(new[] { "FcIngreso=Oidc", "FcOidcAutoridad=https://emisor.example" }, "FcIngreso=Oidc FcApiUrl=")]
    [Description("Lo válido compila: Ninguno por defecto; Api toma FcReceptorUrl si no hay FcApiUrl; Oidc con su autoridad")]
    public void LoValidoPasa(string[] propiedades, string esperado)
    {
        var (codigo, salida) = MsBuild(propiedades);
        Assert.Multiple(() =>
        {
            Assert.That(codigo, Is.Zero, salida);
            Assert.That(salida, Does.Contain(esperado));
        });
    }

    [TestCase(new[] { "FcModoDeIngreso=Formulario" }, "FcModoDeIngreso ya no existe", "-p:FcIngreso=Api")]
    [TestCase(new[] { "FcModoDeIngreso=Navegador", "FcIngreso=Oidc", "FcOidcAutoridad=https://e.example" }, "FcModoDeIngreso ya no existe", "-p:FcIngreso=Oidc")]
    [TestCase(new[] { "FcOidcAutoridad=https://emisor.example" }, "FcOidcAutoridad ya no elige", "-p:FcIngreso=Oidc")]
    [TestCase(new[] { "FcIngreso=Formulario" }, "no es un valor válido", "Ninguno (por defecto), Api u Oidc")]
    [TestCase(new[] { "FcIngreso=Oidc" }, "necesita -p:FcOidcAutoridad", "FcIngreso=Oidc")]
    [TestCase(new[] { "FcIngreso=Api", "FcOidcAutoridad=https://emisor.example" }, "sólo vale con -p:FcIngreso=Oidc", "FcIngreso=Api")]
    [TestCase(new[] { "FcIngreso=Api", "FcReceptorUrl=" }, "necesita -p:FcApiUrl", "FcReceptorUrl")]
    // Los valores por defecto del csproj real: FcReceptorUrl sale de FcCanalUrl = https://canal.invalid.
    [TestCase(new[] { "FcIngreso=Api", "FcReceptorUrl=https://canal.invalid/" }, "es el valor por defecto", "-p:FcApiUrl")]
    [TestCase(new[] { "FcIngreso=Api", "FcApiUrl=https://API.Canal.Invalid:8443/v1" }, "es el valor por defecto", "-p:FcApiUrl")]
    [TestCase(new[] { "FcIngreso=Api", "FcApiUrl=http://api.example" }, "tiene que ser https://", "http://api.example")]
    [Description("Migración y errores: la compilación falla y dice el reemplazo (ADR-0002 §3)")]
    public void LoViejoOInvalidoFallaYDiceElReemplazo(string[] propiedades, string error, string reemplazo)
    {
        var (codigo, salida) = MsBuild(propiedades);
        Assert.Multiple(() =>
        {
            Assert.That(codigo, Is.Not.Zero, salida);
            Assert.That(salida, Does.Contain(error));
            Assert.That(salida, Does.Contain(reemplazo));
        });
    }

    private (int Codigo, string Salida) MsBuild(IEnumerable<string> propiedades)
    {
        var inicio = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } d ? d : "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(_proyecto)!
        };
        foreach (var a in new[] { "msbuild", _proyecto, "-t:Mostrar", "-nologo", "-nodeReuse:false", "-v:minimal" })
            inicio.ArgumentList.Add(a);
        foreach (var p in propiedades) inicio.ArgumentList.Add("-p:" + p);

        using var proceso = Process.Start(inicio)!;
        var salida = proceso.StandardOutput.ReadToEndAsync();
        var errores = proceso.StandardError.ReadToEndAsync();
        if (!proceso.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            proceso.Kill(entireProcessTree: true);
            Assert.Fail("dotnet msbuild no terminó en 2 minutos");
        }
        return (proceso.ExitCode, salida.Result + errores.Result);
    }
}
