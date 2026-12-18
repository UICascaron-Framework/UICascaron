using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Outbox;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>
/// camera.capture — El almacenamiento propio de las fotos y la regla de la fila con fotos: enviada sólo cuando llegaron la
/// respuesta y todas sus fotos; una foto que falta la rechaza con su motivo; las enviadas se borran del teléfono.
/// </summary>
[TestFixture]
public class EnvioConFotosTests
{
    private string _raiz = null!;
    private AlmacenDeFotos _almacen = null!;
    private readonly List<string> _pedidos = [];

    [SetUp]
    public void SetUp()
    {
        _raiz = Directory.CreateTempSubdirectory("fc-fotos-").FullName;
        _almacen = new AlmacenDeFotos(_raiz);
        _pedidos.Clear();
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_raiz, recursive: true);

    private async Task<string> SacarAsync()
    {
        var id = IdDeFoto.Nuevo();
        await _almacen.GuardarSueltaAsync(id, MuestrasJpeg.Sin);
        return id;
    }

    private Func<CancellationToken, Task<TramoDeEnvio>> Respuesta(params ResultadoDeEnvio[] resultados)
    {
        var cola = new Queue<ResultadoDeEnvio>(resultados);
        return _ =>
        {
            _pedidos.Add("POST respuesta");
            return Task.FromResult(new TramoDeEnvio(cola.Count > 1 ? cola.Dequeue() : cola.Peek(), "HTTP"));
        };
    }

    private Func<string, byte[], CancellationToken, Task<TramoDeEnvio>> Fotos(Func<string, ResultadoDeEnvio> resultado) =>
        (id, bytes, _) =>
        {
            _pedidos.Add($"PUT {id} ({bytes.Length})");
            return Task.FromResult(new TramoDeEnvio(resultado(id), "HTTP"));
        };

    [Test]
    [Description("Guardar, descartar y asociar: la asociación mueve de sueltas a la carpeta de la clave y es idempotente")]
    public async Task GuardarDescartarYAsociar()
    {
        var a = await SacarAsync();
        var b = await SacarAsync();
        var otra = IdDeFoto.Nuevo();
        Assert.Multiple(() =>
        {
            Assert.That(_almacen.Descartar(b), Is.True);
            Assert.That(_almacen.Descartar(b), Is.False, "descartar dos veces no falla");
            Assert.That(_almacen.Asociar("clave-1", [a, otra]), Is.EqualTo(new[] { otra }), "devuelve las que no encontró");
            Assert.That(_almacen.ExisteSuelta(a), Is.True, "todo o nada: si falta una, no se mueve ninguna");
            Assert.That(_almacen.Estado("clave-1", a), Is.EqualTo(EstadoDeLaFoto.Falta));
            Assert.That(_almacen.Asociar("clave-1", [a]), Is.Empty);
            Assert.That(_almacen.ExisteSuelta(a), Is.False);
            Assert.That(_almacen.Estado("clave-1", a), Is.EqualTo(EstadoDeLaFoto.Pendiente));
            Assert.That(_almacen.Asociar("clave-1", [a]), Is.Empty, "asociar de nuevo no la pierde");
            Assert.That(_almacen.Estado("clave-2", a), Is.EqualTo(EstadoDeLaFoto.Falta));
            Assert.That(_almacen.Contar(), Is.EqualTo((0, 1)));
            Assert.That(() => _almacen.Descartar("../cascaron.db"), Throws.ArgumentException);
        });
    }

    [Test]
    [Description("Una clave que no es segura como nombre de carpeta se guarda con su SHA-256: nunca sale de envios/")]
    public async Task LaClaveRaraNoSaleDeSuCarpeta()
    {
        var a = await SacarAsync();
        _almacen.Asociar("../../fuera", [a]);
        Assert.Multiple(() =>
        {
            Assert.That(AlmacenDeFotos.NombreSeguro("../../fuera"), Has.Length.EqualTo(64));
            Assert.That(AlmacenDeFotos.NombreSeguro("b3a1-55_x"), Is.EqualTo("b3a1-55_x"));
            Assert.That(Directory.GetFiles(_raiz, "*.jpg", SearchOption.AllDirectories).Single(),
                Does.StartWith(Path.Combine(_raiz, "envios")));
            Assert.That(_almacen.Estado("../../fuera", a), Is.EqualTo(EstadoDeLaFoto.Pendiente));
        });
    }

    [Test]
    [Description("Huérfanas: al arrancar se borran las sueltas de antes del arranque; las adjuntadas y las nuevas quedan")]
    public async Task LimpiarSueltasDeAntesDelArranque()
    {
        var vieja = await SacarAsync();
        var adjuntada = await SacarAsync();
        _almacen.Asociar("clave-1", [adjuntada]);
        var arranque = DateTimeOffset.UtcNow.AddMinutes(1);
        File.SetLastWriteTimeUtc(Path.Combine(_raiz, "envios", "clave-1", adjuntada + ".jpg"), DateTime.UtcNow.AddDays(-3));
        var nueva = await SacarAsync();
        File.SetLastWriteTimeUtc(Path.Combine(_raiz, "sueltas", nueva + ".jpg"), arranque.UtcDateTime.AddSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(_almacen.LimpiarSueltas(arranque), Is.EqualTo(1));
            Assert.That(_almacen.ExisteSuelta(vieja), Is.False);
            Assert.That(_almacen.ExisteSuelta(nueva), Is.True);
            Assert.That(_almacen.Estado("clave-1", adjuntada), Is.EqualTo(EstadoDeLaFoto.Pendiente));
        });
    }

    [Test]
    [Description("Sin fotos: sólo la respuesta, como siempre")]
    public async Task SinFotosSoloLaRespuesta()
    {
        var r = await EnvioConFotos.EnviarAsync("clave-1", [], _almacen, Respuesta(ResultadoDeEnvio.Aceptada), Fotos(_ => ResultadoDeEnvio.Aceptada), default);
        Assert.Multiple(() =>
        {
            Assert.That(r.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
            Assert.That(_pedidos, Is.EqualTo(new[] { "POST respuesta" }));
        });
    }

    [Test]
    [Description("Una foto que falta en el teléfono rechaza la fila con su motivo y no manda nada")]
    public async Task FotoQueFaltaRechazaSinMandarNada()
    {
        var a = await SacarAsync();
        var perdida = IdDeFoto.Nuevo();
        _almacen.Asociar("clave-1", [a]);
        var r = await EnvioConFotos.EnviarAsync("clave-1", [a, perdida], _almacen, Respuesta(ResultadoDeEnvio.Aceptada), Fotos(_ => ResultadoDeEnvio.Aceptada), default);
        Assert.Multiple(() =>
        {
            Assert.That(r.Resultado, Is.EqualTo(ResultadoDeEnvio.Rechazada));
            Assert.That(r.Detalle, Does.Contain(perdida).And.Contain("Falta en el teléfono"));
            Assert.That(_pedidos, Is.Empty);
            Assert.That(_almacen.Estado("clave-1", a), Is.EqualTo(EstadoDeLaFoto.Pendiente), "la que estaba no se borra");
        });
    }

    [Test]
    [Description("Enviada sólo con la respuesta y todas las fotos; un reintento manda sólo lo que falta; las enviadas se borran")]
    public async Task EnviadaSoloConTodasLasFotos()
    {
        var a = await SacarAsync();
        var b = await SacarAsync();
        _almacen.Asociar("clave-1", [a, b]);
        var bFalla = true;
        var fotos = Fotos(id => id == b && bFalla ? ResultadoDeEnvio.Reintentar : ResultadoDeEnvio.Aceptada);

        var primero = await EnvioConFotos.EnviarAsync("clave-1", [a, b], _almacen, Respuesta(ResultadoDeEnvio.Aceptada), fotos, default);
        Assert.Multiple(() =>
        {
            Assert.That(primero.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar), "la respuesta llegó y una foto no: no está enviada");
            Assert.That(primero.Detalle, Does.StartWith($"foto {b}:"));
            Assert.That(_almacen.Estado("clave-1", a), Is.EqualTo(EstadoDeLaFoto.Enviada));
            Assert.That(File.Exists(Path.Combine(_raiz, "envios", "clave-1", a + ".jpg")), Is.False, "la aceptada ya no está en el teléfono");
            Assert.That(_almacen.Estado("clave-1", b), Is.EqualTo(EstadoDeLaFoto.Pendiente));
        });

        _pedidos.Clear();
        bFalla = false;
        var segundo = await EnvioConFotos.EnviarAsync("clave-1", [a, b], _almacen, Respuesta(ResultadoDeEnvio.Aceptada), fotos, default);
        Assert.Multiple(() =>
        {
            Assert.That(segundo.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
            Assert.That(_pedidos, Is.EqualTo(new[] { "POST respuesta", $"PUT {b} ({MuestrasJpeg.Sin.Length})" }),
                "la respuesta se repite (el receptor no duplica) y sólo sale la foto que faltaba");
            Assert.That(_almacen.Estado("clave-1", b), Is.EqualTo(EstadoDeLaFoto.Enviada));
            Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", "clave-1")), Is.True,
                "la carpeta la borra el sincronizador DESPUÉS de guardar la fila");
        });

        // La app se cortó antes de guardar la fila como enviada: el próximo intento no la rechaza.
        var trasElCorte = await EnvioConFotos.EnviarAsync("clave-1", [a, b], _almacen, Respuesta(ResultadoDeEnvio.Aceptada), fotos, default);
        Assert.That(trasElCorte.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        _almacen.BorrarEnvio("clave-1");
        Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", "clave-1")), Is.False);
    }

    [Test]
    [Description("Al arrancar: se borran las carpetas de envío viejas sin fila sin enviar; las de filas vivas y las nuevas quedan")]
    public async Task LimpiarEnviosHuerfanos()
    {
        foreach (var clave in new[] { "huerfana", "viva", "nueva" })
            _almacen.Asociar(clave, [await SacarAsync()]);
        var arranque = DateTimeOffset.UtcNow;
        foreach (var clave in new[] { "huerfana", "viva" })
            Directory.SetLastWriteTimeUtc(Path.Combine(_raiz, "envios", clave), arranque.UtcDateTime.AddHours(-2));
        Directory.SetLastWriteTimeUtc(Path.Combine(_raiz, "envios", "nueva"), arranque.UtcDateTime.AddSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(_almacen.LimpiarEnvios(["viva", "otra-sin-carpeta"], arranque), Is.EqualTo(1));
            Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", "huerfana")), Is.False);
            Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", "viva")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", "nueva")), Is.True, "puede ser de una respuesta que se encola ahora");
        });
    }

    [Test]
    [Description("Si la respuesta no llegó, las fotos no salen; si el receptor rechaza una foto, la fila se rechaza")]
    public async Task RespuestaQueNoLlegaYFotoRechazada()
    {
        var a = await SacarAsync();
        _almacen.Asociar("clave-1", [a]);
        var sinRed = await EnvioConFotos.EnviarAsync("clave-1", [a], _almacen, Respuesta(ResultadoDeEnvio.Reintentar), Fotos(_ => ResultadoDeEnvio.Aceptada), default);
        Assert.Multiple(() =>
        {
            Assert.That(sinRed.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar));
            Assert.That(_pedidos, Is.EqualTo(new[] { "POST respuesta" }));
        });

        var rechazada = await EnvioConFotos.EnviarAsync("clave-1", [a], _almacen, Respuesta(ResultadoDeEnvio.Aceptada), Fotos(_ => ResultadoDeEnvio.Rechazada), default);
        Assert.Multiple(() =>
        {
            Assert.That(rechazada.Resultado, Is.EqualTo(ResultadoDeEnvio.Rechazada));
            Assert.That(_almacen.Estado("clave-1", a), Is.EqualTo(EstadoDeLaFoto.Pendiente), "rechazada no se borra: queda para ver qué pasó");
        });
    }

    [Test]
    [Description("Un id inválido en el cuerpo rechaza la fila (no traba al sincronizador con una excepción)")]
    public async Task IdInvalidoRechaza()
    {
        var r = await EnvioConFotos.EnviarAsync("clave-1", ["../x"], _almacen, Respuesta(ResultadoDeEnvio.Aceptada), Fotos(_ => ResultadoDeEnvio.Aceptada), default);
        Assert.Multiple(() =>
        {
            Assert.That(r.Resultado, Is.EqualTo(ResultadoDeEnvio.Rechazada));
            Assert.That(_pedidos, Is.Empty);
        });
    }

    [Test]
    [Description("envio.fotos viaja en el cuerpo de la fila; sin fotos, el cuerpo queda igual que antes")]
    public void LasFotosEnElCuerpo()
    {
        var valores = new Dictionary<string, JsonElement> { ["edad"] = JsonDocument.Parse("30").RootElement.Clone() };
        var sin = new EnvioDeRespuesta("k", "poc-formulario", 1, Contracts.VersionSemantica.Parse("1.0.0"), DateTimeOffset.UnixEpoch, valores);
        var id = IdDeFoto.Nuevo();
        var con = sin with { Fotos = [id] };
        Assert.Multiple(() =>
        {
            Assert.That(JsonDelContrato.Escribir(sin), Does.Not.Contain("fotos"));
            Assert.That(EnvioConFotos.FotosDe(JsonDelContrato.Escribir(sin)), Is.Empty);
            Assert.That(EnvioConFotos.FotosDe(JsonDelContrato.Escribir(con)), Is.EqualTo(new[] { id }));
            Assert.That(JsonDelContrato.Leer<EnvioDeRespuesta>(JsonDelContrato.Escribir(con)).Fotos, Is.EqualTo(new[] { id }));
            Assert.That(EnvioConFotos.FotosDe("no es json"), Is.Empty);
        });
    }
}
