using System.Diagnostics;
using UICascaron.Gate.Tests.Infraestructura;

namespace UICascaron.Gate.Tests.Cascaron;

/// <summary>
/// ADR-0002 §3 — Las propiedades de compilación del ingreso y del desbloqueo (src/UICascaron.Shell/IngresoDelCascaron.targets), probadas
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
                <Message Importance="high" Text="FcIngreso=$(FcIngreso) FcApiUrl=$(FcApiUrl) FcDesbloqueo=$(FcDesbloqueo) copia=$(_FcPermiteCopia) reglas=$(_FcReglasDeExtraccion)" />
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

    // --- ADR-0002, pieza A: -p:FcDesbloqueo -----------------------------------------------------------------------

    [TestCase(new string[0], "FcDesbloqueo=Ninguno copia=true reglas=@null")]
    [TestCase(new[] { "FcDesbloqueo=Ninguno" }, "FcDesbloqueo=Ninguno copia=true reglas=@null")]
    [TestCase(new[] { "FcDesbloqueo=Sistema" }, "FcDesbloqueo=Sistema copia=false reglas=@xml/extraccion_sin_base")]
    [TestCase(new[] { "FcDesbloqueo=sistema" }, "FcDesbloqueo=sistema copia=false reglas=@xml/extraccion_sin_base")]
    [TestCase(new[] { "FcDesbloqueo=Sistema", "FcIngreso=Api" }, "FcIngreso=Api FcApiUrl=https://receptor.example FcDesbloqueo=Sistema")]
    [TestCase(new[] { "FcDesbloqueo=Sistema", "FcIngreso=Oidc", "FcOidcAutoridad=https://emisor.example" }, "FcDesbloqueo=Sistema copia=false")]
    [Description("FcDesbloqueo: Ninguno por defecto (copia permitida, sin reglas); Sistema, sin distinguir mayúsculas, saca la base de la copia")]
    public void ElDesbloqueoValidoPasa(string[] propiedades, string esperado)
    {
        var (codigo, salida) = MsBuild(propiedades);
        Assert.Multiple(() =>
        {
            Assert.That(codigo, Is.Zero, salida);
            Assert.That(salida, Does.Contain(esperado));
        });
    }

    [TestCase("Biometria")]
    [TestCase("Opcional")]
    [TestCase("true")]
    [Description("FcDesbloqueo desconocido: la compilación falla y dice los valores válidos")]
    public void ElDesbloqueoInvalidoFalla(string valor)
    {
        var (codigo, salida) = MsBuild(["FcDesbloqueo=" + valor]);
        Assert.Multiple(() =>
        {
            Assert.That(codigo, Is.Not.Zero, salida);
            Assert.That(salida, Does.Contain($"FcDesbloqueo «{valor}» no es un valor válido"));
            Assert.That(salida, Does.Contain("Ninguno (por defecto) o Sistema"));
        });
    }

    [Test]
    [Description("El manifiesto toma la copia de seguridad de los marcadores, y las reglas de Sistema excluyen la base")]
    public void ElManifiestoYLasReglasDeCopia()
    {
        var manifiesto = File.ReadAllText(Repositorio.Ruta("src/UICascaron.Shell/Platforms/Android/AndroidManifest.xml"));
        var reglas = System.Xml.Linq.XDocument.Load(Repositorio.Ruta("src/UICascaron.Shell/Platforms/Android/Copia/extraccion_sin_base.xml"));
        var nombreDeLaBase = "cascaron.db";
        Assert.Multiple(() =>
        {
            Assert.That(manifiesto, Does.Contain("android:allowBackup=\"${fcPermiteCopia}\""));
            Assert.That(manifiesto, Does.Contain("android:dataExtractionRules=\"${fcReglasDeExtraccion}\""));
            foreach (var seccion in new[] { "cloud-backup", "device-transfer" })
                Assert.That(reglas.Root!.Element(seccion)!.Elements("exclude")
                        .Any(e => (string?)e.Attribute("domain") == "file" && (string?)e.Attribute("path") == nombreDeLaBase),
                    Is.True, $"{seccion} no excluye {nombreDeLaBase}");
        });
    }

    [Test]
    [Description("IngresoPage: el Usuario sin autocompletado ni sugerencias, e «Ingresar» dentro del ScrollView y por encima del pie")]
    public void ElIngresoSinAutocompletadoYConIngresarVisible()
    {
        var xaml = System.Xml.Linq.XDocument.Load(Repositorio.Ruta("src/UICascaron.Shell/Auth/IngresoPage.xaml"));
        var codigo = File.ReadAllText(Repositorio.Ruta("src/UICascaron.Shell/Auth/IngresoPage.xaml.cs"));
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2009/xaml";
        var porNombre = xaml.Descendants().ToDictionary(e => (string?)e.Attribute(x + "Name") ?? Guid.NewGuid().ToString());
        var usuario = porNombre["Usuario"];
        var ingresar = porNombre["BotonIngresar"];
        var pila = ingresar.Parent!;
        Assert.Multiple(() =>
        {
            // Hallazgo: el teclado ofrecía cuentas guardadas en el Usuario.
            Assert.That((string?)usuario.Attribute("IsTextPredictionEnabled"), Is.EqualTo("False"));
            Assert.That((string?)usuario.Attribute("IsSpellCheckEnabled"), Is.EqualTo("False"));
            Assert.That(codigo, Does.Contain("Usuario.HandlerChanged += (_, _) => ApagarAutocompletado(Usuario);"));
            Assert.That(codigo, Does.Contain("ImportantForAutofill.NoExcludeDescendants"));
            Assert.That(codigo, Does.Contain("InputTypes.TextFlagNoSuggestions"));
            // Hallazgo: «Ingresar» quedaba debajo del pie fijo.
            Assert.That(ingresar.Ancestors().Any(a => a.Name.LocalName == "ScrollView"), Is.True, "«Ingresar» fuera del ScrollView");
            Assert.That((string?)pila.Attribute("Padding"), Is.EqualTo("{x:Static auth:IngresoPage.Relleno}"));
            Assert.That(codigo, Does.Match(@"AltoDelPie = [1-9][0-9]+;"));
            Assert.That(codigo, Does.Contain("Relleno = new(24, 24, 24, 24 + AltoDelPie)"));
            // Nada fijo debajo del ScrollView que lo tape: el ScrollView es el contenido entero de la página.
            Assert.That(xaml.Root!.Elements().Single().Name.LocalName, Is.EqualTo("ScrollView"));
        });
    }

    [Test]
    [Description("CARTA-81, falla 1c: el pedido de autocompletado venía del campo HTML (hijo virtual del WebView); la raíz de la actividad lo excluye")]
    public void LaActividadExcluyeElAutocompletadoDesdeLaRaiz()
    {
        var actividad = File.ReadAllText(Repositorio.Ruta("src/UICascaron.Shell/Platforms/Android/MainActivity.cs"));
        var contenido = File.ReadAllText(Repositorio.Ruta("src/UICascaron.Shell/Pages/ContenidoPage.xaml.cs"));
        Assert.Multiple(() =>
        {
            Assert.That(actividad, Does.Match(@"Window\?\.DecorView is \{ \} raiz\)\s+raiz\.ImportantForAutofill = Android\.Views\.ImportantForAutofill\.NoExcludeDescendants;"));
            // Después de base.OnCreate: antes no hay ventana con contenido.
            Assert.That(actividad.IndexOf("raiz.ImportantForAutofill", StringComparison.Ordinal),
                Is.GreaterThan(actividad.IndexOf("base.OnCreate(savedInstanceState);", StringComparison.Ordinal)));
            Assert.That(actividad, Does.Not.Contain("DisableAutofillServices"), "es global: apaga el servicio del usuario en todo el teléfono");
            Assert.That(contenido, Does.Contain("web.ImportantForAutofill = Android.Views.ImportantForAutofill.NoExcludeDescendants;"));
            // Segunda vuelta: Chromium avisa el foco con notifyViewEntered sin mirar la marca; sólo calla si el Context le da
            // un AutofillManager nulo al crear el WebView. La ventana abre en HandlerChanging y cierra en HandlerChanged.
            Assert.That(actividad, Does.Match(@"CreandoWebViewSinAutocompletado && OperatingSystem\.IsAndroidVersionAtLeast\(26\) && name == ""autofill"" // Context\.AUTOFILL_MANAGER_SERVICE \(developer\.android\.com\)\s+\? null\s+: base\.GetSystemService\(name\)"));
            Assert.That(contenido, Does.Contain("vista.HandlerChanging += (_, _) => MainActivity.CreandoWebViewSinAutocompletado = true;"));
            var cierre = contenido.IndexOf("MainActivity.CreandoWebViewSinAutocompletado = false;", StringComparison.Ordinal);
            Assert.That(cierre, Is.GreaterThan(contenido.IndexOf("vista.HandlerChanged += (_, _) =>", StringComparison.Ordinal)), "la ventana se cierra en HandlerChanged");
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
