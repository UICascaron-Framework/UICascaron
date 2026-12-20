using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Fallas;

namespace UICascaron.Core.Tests.Fallas;

/// <summary>Una carpeta temporal por prueba, que se borra al terminar.</summary>
public abstract class ConCarpetaTemporal
{
    protected string Carpeta { get; private set; } = "";

    [SetUp]
    public void CrearCarpeta() => Carpeta = Path.Combine(Path.GetTempPath(), "uic-fallas-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void BorrarCarpeta()
    {
        if (Directory.Exists(Carpeta)) Directory.Delete(Carpeta, recursive: true);
    }

    protected static Falla Una(string mensaje = "algo falló", string? detalle = null) =>
        Falla.Nueva(DateTimeOffset.UnixEpoch, OrigenDeFalla.Cascaron, "error", mensaje, detalle);
}

[TestFixture]
public class RegistroDeFallasTests : ConCarpetaTemporal
{
    [Test]
    [Description("Anota una falla por línea (JSONL) y las lee en orden")]
    public void AnotaYLeeEnOrden()
    {
        var registro = new RegistroDeFallas(Carpeta);
        registro.Anotar(Una("uno"));
        registro.Anotar(Una("dos"));
        var lineas = File.ReadAllLines(Path.Combine(Carpeta, RegistroDeFallas.ArchivoActual));
        Assert.Multiple(() =>
        {
            Assert.That(lineas, Has.Length.EqualTo(2));
            Assert.That(lineas.Select(l => JsonDocument.Parse(l).RootElement.GetProperty("mensaje").GetString()), Is.EqualTo(new[] { "uno", "dos" }));
            Assert.That(registro.Leer().Select(f => f.Mensaje), Is.EqualTo(new[] { "uno", "dos" }));
            Assert.That(registro.Leer(1).Single().Mensaje, Is.EqualTo("dos"));
        });
    }

    [Test]
    [Description("Con el tope, rota: el actual pasa a ser el anterior, que se pisa; los dos juntos no pasan de dos topes")]
    public void RotaConElTope()
    {
        const long tope = 4096;
        var registro = new RegistroDeFallas(Carpeta, tope);
        for (var i = 0; i < 200; i++) registro.Anotar(Una($"falla {i}", new string('x', 300)));

        var actual = new FileInfo(Path.Combine(Carpeta, RegistroDeFallas.ArchivoActual));
        var anterior = new FileInfo(Path.Combine(Carpeta, RegistroDeFallas.ArchivoAnterior));
        var leidas = registro.Leer(1000);
        Assert.Multiple(() =>
        {
            Assert.That(actual.Exists && anterior.Exists, Is.True);
            Assert.That(actual.Length, Is.LessThanOrEqualTo(tope));
            Assert.That(anterior.Length, Is.LessThanOrEqualTo(tope));
            Assert.That(registro.Bytes, Is.LessThanOrEqualTo(2 * tope));
            Assert.That(leidas[leidas.Count - 1].Mensaje, Is.EqualTo("falla 199"), "la más nueva siempre queda");
            Assert.That(leidas, Has.Count.LessThan(200), "las más viejas se pierden");
            Assert.That(leidas.Select(f => int.Parse(f.Mensaje[6..], System.Globalization.CultureInfo.InvariantCulture)), Is.Ordered);
        });
    }

    [Test]
    [Description("Los textos se recortan: mensaje a 500 caracteres y detalle a 4000, con «…» al final")]
    public void RecortaLosTextos()
    {
        var falla = Falla.Nueva(DateTimeOffset.UnixEpoch, OrigenDeFalla.Contenido, "contenido", new string('m', 2000), new string('d', 9000), new string('p', 900));
        Assert.Multiple(() =>
        {
            Assert.That(falla.Mensaje, Has.Length.EqualTo(Falla.TopeDeMensaje));
            Assert.That(falla.Mensaje, Does.EndWith("…"));
            Assert.That(falla.Detalle, Has.Length.EqualTo(Falla.TopeDeDetalle));
            Assert.That(falla.Pantalla, Has.Length.EqualTo(Falla.TopeDePantalla));
            Assert.That(Falla.Recortar("corto", 10), Is.EqualTo("corto"));
        });
    }

    [Test]
    [Description("Una línea cortada (el proceso murió escribiendo) se saltea y lo demás se lee")]
    public void SalteaUnaLineaRota()
    {
        var registro = new RegistroDeFallas(Carpeta);
        registro.Anotar(Una("antes"));
        File.AppendAllText(Path.Combine(Carpeta, RegistroDeFallas.ArchivoActual), "{\"id\":\"a\",\"mens\n");
        registro.Anotar(Una("después"));
        Assert.That(registro.Leer().Select(f => f.Mensaje), Is.EqualTo(new[] { "antes", "después" }));
    }
}

[TestFixture]
public class ColaDeReportesTests : ConCarpetaTemporal
{
    private sealed class PuertoDePrueba(Func<Falla, bool> responder) : IPuertoDeReporte
    {
        public List<string> Recibidas { get; } = [];

        public Task<bool> EnviarAsync(Falla falla, CancellationToken cancelacion = default)
        {
            Recibidas.Add(falla.Mensaje);
            return Task.FromResult(responder(falla));
        }
    }

    [Test]
    [Description("Sin puerto, lo encolado queda pendiente; la cola persiste entre instancias (otro arranque)")]
    public void SinPuertoQuedaPendiente()
    {
        new ColaDeReportes(Carpeta).Encolar(Una("uno"));
        var otra = new ColaDeReportes(Carpeta);
        Assert.Multiple(() =>
        {
            Assert.That(otra.Pendientes, Is.EqualTo(1));
            Assert.That(otra.Entradas.Single().Estado, Is.EqualTo(EstadoDeReporte.Pendiente));
            Assert.That(otra.Entradas.Single().Intentos, Is.Zero);
        });
    }

    [Test]
    [Description("Con puerto: lo que llega queda Enviado; lo que no (false o excepción) sigue Pendiente con un intento más")]
    public async Task ProcesaConEstado()
    {
        var cola = new ColaDeReportes(Carpeta);
        cola.Encolar(Una("llega"));
        cola.Encolar(Una("no llega"));
        cola.Encolar(Una("explota"));
        var puerto = new PuertoDePrueba(f => f.Mensaje == "explota" ? throw new HttpRequestException("sin red") : f.Mensaje == "llega");

        var enviadas = await cola.ProcesarAsync(puerto);
        var estados = cola.Entradas.ToDictionary(e => e.Falla.Mensaje);
        var segunda = await cola.ProcesarAsync(new PuertoDePrueba(_ => true));
        Assert.Multiple(() =>
        {
            Assert.That(enviadas, Is.EqualTo(1));
            Assert.That(estados["llega"].Estado, Is.EqualTo(EstadoDeReporte.Enviado));
            Assert.That(estados["no llega"].Estado, Is.EqualTo(EstadoDeReporte.Pendiente));
            Assert.That(estados["no llega"].Intentos, Is.EqualTo(1));
            Assert.That(estados["explota"].Estado, Is.EqualTo(EstadoDeReporte.Pendiente));
            Assert.That(estados["explota"].Intentos, Is.EqualTo(1));
            Assert.That(segunda, Is.EqualTo(2), "la pasada siguiente manda sólo las pendientes");
            Assert.That(cola.Pendientes, Is.Zero);
        });
    }

    [Test]
    [Description("Con el tope lleno se quitan primero las enviadas más viejas y después las pendientes más viejas")]
    public async Task RecortaConElTope()
    {
        var cola = new ColaDeReportes(Carpeta, tope: 3);
        cola.Encolar(Una("a"));
        cola.Encolar(Una("b"));
        await cola.ProcesarAsync(new PuertoDePrueba(f => f.Mensaje == "b"));   // b enviada, a pendiente
        cola.Encolar(Una("c"));
        cola.Encolar(Una("d"));   // 4 > 3: sale b (enviada)
        cola.Encolar(Una("e"));   // 4 > 3: sale a (la pendiente más vieja)
        Assert.That(cola.Entradas.Select(e => e.Falla.Mensaje), Is.EqualTo(new[] { "c", "d", "e" }));
    }
}
