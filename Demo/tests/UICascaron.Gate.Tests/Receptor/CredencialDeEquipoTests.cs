using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using UICascaron.Receptor.IngresoApi;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// El PO, 21/12/2026, K3 1 — La credencial propia del teléfono, por HTTP contra el receptor en marcha: la emite una
/// sesión con cuenta, sirve sólo en los puntos de subida (en otro, 403) y deja de servir con el reseteo, con la
/// revocación del equipo y después de --credencial-dias sin uso (con --ahora). En los puntos de subida no se prueba el
/// contenido: basta que la compuerta deje pasar (ni 401 ni 403) y que sin autorización conteste 401.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CredencialDeEquipoTests
{
    private const string Usuario = "encuestadora";
    private const string Clave = "clave-de-prueba-larga";
    private const string Equipo = "equipo-de-prueba";
    private static readonly DateTimeOffset T0 = new(2027, 1, 10, 0, 0, 0, TimeSpan.Zero);
    private string _carpeta = null!;
    private string _archivo = null!;

    [SetUp]
    public void Preparar()
    {
        _carpeta = Path.Combine(Path.GetTempPath(), "fc-credencial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_carpeta);
        _archivo = Path.Combine(_carpeta, "cuentas.json");
        CuentasDelReceptor.CrearCuenta(_archivo, Usuario, null, CuentasDelReceptor.IteracionesMinimas, Clave);
    }

    [TearDown]
    public void Limpiar()
    {
        try { Directory.Delete(_carpeta, true); } catch (IOException) { }
    }

    /// <summary>El receptor compilado, con su reloj fijo, escuchando en un puerto libre de 127.0.0.1.</summary>
    private sealed class ReceptorEnMarcha : IDisposable
    {
        private readonly Process _proceso;
        public HttpClient Http { get; }

        public ReceptorEnMarcha(string carpeta, string cuentas, DateTimeOffset ahora, params string[] extra)
        {
            var bin = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
            var demo = bin.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
            var dll = Path.Combine(demo, "tools", "UICascaron.Receptor", "bin", bin.Parent!.Name, bin.Name, "UICascaron.Receptor.dll");
            Assert.That(File.Exists(dll), Is.True, $"falta el receptor compilado: {dll}");
            int puerto;
            using (var libre = new TcpListener(IPAddress.Loopback, 0)) { libre.Start(); puerto = ((IPEndPoint)libre.LocalEndpoint).Port; }
            Directory.CreateDirectory(Path.Combine(carpeta, "datos"));
            Directory.CreateDirectory(Path.Combine(carpeta, "canal"));
            var inicio = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } d ? d : "dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = carpeta
            };
            foreach (var a in new[] { dll, "--urls", $"http://127.0.0.1:{puerto}", "--ingreso-api", cuentas, "--ahora", ahora.ToString("O"),
                         "--datos", Path.Combine(carpeta, "datos"), "--canal", Path.Combine(carpeta, "canal") }.Concat(extra))
                inicio.ArgumentList.Add(a);
            _proceso = Process.Start(inicio)!;
            _proceso.OutputDataReceived += (_, _) => { };
            _proceso.ErrorDataReceived += (_, _) => { };
            _proceso.BeginOutputReadLine();
            _proceso.BeginErrorReadLine();
            Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{puerto}/"), Timeout = TimeSpan.FromSeconds(20) };
            var hasta = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                try
                {
                    if (Http.GetAsync("salud").GetAwaiter().GetResult().IsSuccessStatusCode) return;
                }
                catch (HttpRequestException) { }
                if (_proceso.HasExited || DateTime.UtcNow > hasta) Assert.Fail("el receptor no arrancó");
                Thread.Sleep(200);
            }
        }

        public void Dispose()
        {
            Http.Dispose();
            try { _proceso.Kill(true); _proceso.WaitForExit(5000); } catch (InvalidOperationException) { }
            _proceso.Dispose();
        }
    }

    private static async Task<HttpResponseMessage> Pedir(HttpClient http, HttpMethod metodo, string ruta, AuthenticationHeaderValue? autorizacion, string? json = "{}")
    {
        using var pedido = new HttpRequestMessage(metodo, ruta);
        if (json is not null && metodo != HttpMethod.Head && metodo != HttpMethod.Get)
            pedido.Content = new StringContent(json, Encoding.UTF8, "application/json");
        pedido.Headers.Authorization = autorizacion;
        return await http.SendAsync(pedido);
    }

    private static async Task<string> Credencial(HttpClient http)
    {
        var ingreso = await Pedir(http, HttpMethod.Post, "sesion/ingreso", null, JsonSerializer.Serialize(new { usuario = Usuario, clave = Clave, equipo = Equipo }));
        Assert.That(ingreso.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var acceso = JsonDocument.Parse(await ingreso.Content.ReadAsStringAsync()).RootElement.GetProperty("accessToken").GetString()!;
        var emision = await Pedir(http, HttpMethod.Post, "sesion/credencial-de-equipo", new("Bearer", acceso), JsonSerializer.Serialize(new { equipo = Equipo }));
        Assert.That(emision.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return JsonDocument.Parse(await emision.Content.ReadAsStringAsync()).RootElement.GetProperty("credencial").GetString()!;
    }

    private static readonly (HttpMethod Metodo, string Ruta)[] PuntosDeSubida =
    [
        (HttpMethod.Post, "respuestas"), (HttpMethod.Put, "respuestas/r1/fotos/f1"), (HttpMethod.Put, "respuestas/r1/adjuntos/a1"),
        (HttpMethod.Head, "respuestas/r1/adjuntos/a1/subida"), (HttpMethod.Put, "respuestas/r1/adjuntos/a1/subida"),
        (HttpMethod.Post, "respuestas/r1/cierre")
    ];

    private static async Task<HttpStatusCode> Subir(HttpClient http, string credencial) =>
        (await Pedir(http, HttpMethod.Post, "respuestas", new("Equipo", credencial))).StatusCode;

    [Test]
    public async Task SeEmiteGuardandoSoloElHashYSirveSoloEnLosPuntosDeSubida()
    {
        using var receptor = new ReceptorEnMarcha(_carpeta, _archivo, T0);
        var credencial = await Credencial(receptor.Http);
        // 256 bits en base64url; el archivo guarda sólo el SHA-256.
        Assert.That(Convert.FromBase64String(credencial.Replace('-', '+').Replace('_', '/') + "="), Has.Length.EqualTo(32));
        var texto = await File.ReadAllTextAsync(_archivo);
        Assert.That(texto, Does.Not.Contain(credencial));
        Assert.That(texto, Does.Contain(CuentasDelReceptor.HashDeCredencial(credencial)));
        foreach (var (metodo, ruta) in PuntosDeSubida)
        {
            Assert.That((await Pedir(receptor.Http, metodo, ruta, null)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"{metodo} {ruta} sin autorización");
            Assert.That((await Pedir(receptor.Http, metodo, ruta, new("Equipo", credencial))).StatusCode,
                Is.Not.EqualTo(HttpStatusCode.Unauthorized).And.Not.EqualTo(HttpStatusCode.Forbidden), $"{metodo} {ruta} con la credencial");
        }
        // Fuera de la subida, 403: ni leer respuestas ni pedir otra credencial con ella.
        Assert.That((await Pedir(receptor.Http, HttpMethod.Get, "respuestas", new("Equipo", credencial))).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await Pedir(receptor.Http, HttpMethod.Post, "sesion/credencial-de-equipo", new("Equipo", credencial), "{\"equipo\":\"" + Equipo + "\"}")).StatusCode,
            Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await Subir(receptor.Http, credencial + "x"), Is.EqualTo(HttpStatusCode.Unauthorized));
        // Pedirla otra vez reemplaza la anterior.
        var nueva = await Credencial(receptor.Http);
        Assert.That(await Subir(receptor.Http, credencial), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await Subir(receptor.Http, nueva), Is.Not.EqualTo(HttpStatusCode.Unauthorized));
        // cuenta-equipos la muestra con su último uso.
        var salida = new StringWriter();
        Assert.That(ComandosDeCuentas.Ejecutar(["cuenta-equipos", "--cuentas", _archivo, "--usuario", Usuario], salida, new StringWriter()), Is.EqualTo(0));
        Assert.That(salida.ToString(), Does.Contain($"{Equipo}  con credencial, último uso 2027-01-10 00:00:00"));
    }

    [TestCase("cuenta-reseteo")]
    [TestCase("cuenta-revocar")]
    public async Task DejaDeServirConElReseteoYConLaRevocacionDelEquipo(string comando)
    {
        using var receptor = new ReceptorEnMarcha(_carpeta, _archivo, T0);
        var credencial = await Credencial(receptor.Http);
        Assert.That(await Subir(receptor.Http, credencial), Is.Not.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(ComandosDeCuentas.Ejecutar([comando, "--cuentas", _archivo, "--usuario", Usuario, "--equipo", Equipo], new StringWriter(), new StringWriter()), Is.EqualTo(0));
        Assert.That(await Subir(receptor.Http, credencial), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task VenceDespuesDeLosDiasSinUsoYCadaUsoCorreElPlazo()
    {
        string credencial;
        using (var receptor = new ReceptorEnMarcha(_carpeta, _archivo, T0, "--credencial-dias", "10"))
            credencial = await Credencial(receptor.Http);
        // A los 9 días sirve, y ese uso corre el plazo: a los 9 + 9 sigue sirviendo.
        using (var receptor = new ReceptorEnMarcha(_carpeta, _archivo, T0.AddDays(9), "--credencial-dias", "10"))
            Assert.That(await Subir(receptor.Http, credencial), Is.Not.EqualTo(HttpStatusCode.Unauthorized));
        using (var receptor = new ReceptorEnMarcha(_carpeta, _archivo, T0.AddDays(18), "--credencial-dias", "10"))
            Assert.That(await Subir(receptor.Http, credencial), Is.Not.EqualTo(HttpStatusCode.Unauthorized));
        // 10 días sin uso desde el último: ya no.
        using (var receptor = new ReceptorEnMarcha(_carpeta, _archivo, T0.AddDays(28), "--credencial-dias", "10"))
            Assert.That(await Subir(receptor.Http, credencial), Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
