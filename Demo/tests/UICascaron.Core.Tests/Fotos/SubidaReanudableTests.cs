using System.Net;
using System.Security.Cryptography;
using System.Text;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Outbox;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>
/// ADR-0004, K2-12 — La subida reanudable del lado del teléfono contra un receptor falso que cumple el contrato (HEAD,
/// PUT por partes con Content-Range, 204, 409, 422, 404 y DELETE). Partes de 1000 bytes y un adjunto de 2500.
/// </summary>
[TestFixture]
public class SubidaReanudableTests
{
    private const string Clave = "clave-reanudable-1";
    private const string Tipo = "video/mp4";
    private static readonly ConfiguracionReanudable Config = new(["video"], 1000);
    private string _raiz = null!;
    private AlmacenDeFotos _almacen = null!;
    private ReceptorFalso _receptor = null!;
    private CancellationTokenSource _red = null!;
    private readonly List<string> _bitacora = [];
    private readonly List<long> _topes = [];
    private readonly string _id = IdDeFoto.Nuevo();
    private byte[] _bytes = null!;

    [SetUp]
    public void SetUp()
    {
        _raiz = Directory.CreateTempSubdirectory("fc-reanudable-").FullName;
        _almacen = new AlmacenDeFotos(_raiz);
        _bytes = new byte[2500];
        new Random(7).NextBytes(_bytes);
        _receptor = new ReceptorFalso(_bytes);
        _red = new CancellationTokenSource();
        _bitacora.Clear();
        _topes.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        _red.Dispose();
        _receptor.Dispose();
        Directory.Delete(_raiz, recursive: true);
    }

    private SubidaReanudable Subida(Func<long, TimeSpan>? tope = null) =>
        new(Config, () => new HttpClient(_receptor, disposeHandler: false) { BaseAddress = new Uri("http://receptor.test/") },
            () => _red.Token, _bitacora.Add, tope ?? (b => { _topes.Add(b); return TopesDelEnvio.TopeDelAdjunto(b); }));

    private Task<TramoDeEnvio?> SubirAsync(SubidaReanudable? subida = null) =>
        (subida ?? Subida()).SubirAsync(_almacen, Clave, _id, Tipo, _bytes, null, CancellationToken.None);

    [Test]
    [Description("K2-12 — La subida completa por partes: HEAD, tres PUT con Content-Range y el 201 con el paquete en la última")]
    public async Task SubeCompletaPorPartes()
    {
        var tramo = await SubirAsync();
        Assert.That(tramo!.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(tramo.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.Completo));
        Assert.That(_receptor.Pedidos, Is.EqualTo(new[] { "HEAD", "PUT bytes 0-999/2500", "PUT bytes 1000-1999/2500", "PUT bytes 2000-2499/2500" }));
        Assert.That(_receptor.Recibido, Is.EqualTo(_bytes));
        Assert.That(_bitacora, Does.Contain($"red: adjunto {_id} parte 0-999/2500 confirmada"));
        Assert.That(_bitacora, Does.Contain($"red: adjunto {_id} reanuda desde el HEAD: 0/2500 confirmados"));
        Assert.That(_almacen.SubidaDe(Clave, _id)!.Confirmados, Is.EqualTo(2500));
    }

    [Test]
    [Description("K2-12 — Un corte a mitad de una parte: la parte se descarta y el próximo intento sigue desde el HEAD")]
    public async Task CorteAMitadDeUnaParteReanudaDesdeElHead()
    {
        _receptor.AntesDeLaParte = (n, _) => n == 1 ? throw new HttpRequestException("conexión cortada") : Task.CompletedTask;
        var primero = await SubirAsync();
        Assert.That(primero!.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar));
        Assert.That(_almacen.SubidaDe(Clave, _id)!.Confirmados, Is.EqualTo(1000), "guardado después del 204 de la primera parte");

        _receptor.AntesDeLaParte = null;
        _receptor.Pedidos.Clear();
        _almacen.GuardarSubida(Clave, _id, _almacen.SubidaDe(Clave, _id)! with { Confirmados = 0 });   // la verdad es el HEAD
        var segundo = await SubirAsync();
        Assert.That(segundo!.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(_receptor.Pedidos, Is.EqualTo(new[] { "HEAD", "PUT bytes 1000-1999/2500", "PUT bytes 2000-2499/2500" }));
        Assert.That(_receptor.Recibido, Is.EqualTo(_bytes));
    }

    [Test]
    [Description("K2-12 — Un 409 (el receptor tiene otro borde) se corrige con un HEAD y sigue desde su Upload-Offset")]
    public async Task Un409SeCorrigeConUnHead()
    {
        _receptor.Forzar409 = 1;
        var tramo = await SubirAsync();
        Assert.That(tramo!.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(_receptor.Pedidos, Is.EqualTo(new[]
            { "HEAD", "PUT bytes 0-999/2500", "HEAD", "PUT bytes 0-999/2500", "PUT bytes 1000-1999/2500", "PUT bytes 2000-2499/2500" }));
        Assert.That(_bitacora.Any(l => l.Contains("409") && l.Contains("se corrige con un HEAD")));
    }

    [Test]
    [Description("K2-12 — Un 422 (huella que no coincide): vuelve a 0 y, en el envío de la fila, suma un intento al adjunto")]
    public async Task Un422VuelveACeroYSumaUnIntento()
    {
        _receptor.Huella = new string('0', 64);
        await _almacen.GuardarSueltaAsync(_id, _bytes);
        _almacen.Asociar(Clave, [_id]);
        var subida = Subida();
        var fila = await EnvioConFotos.EnviarAsync(Clave, [_id], _almacen,
            _ => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 201") { Paquete = new(EstadoDelPaquete.Incompleto, [_id]) }),
            (_, _, _) => throw new AssertionException("no va por el PUT entero"), CancellationToken.None,
            (id, b, c) => subida.SubirAsync(_almacen, Clave, id, Tipo, b, null, c));

        Assert.That(fila.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar));
        Assert.That(_almacen.IntentosDe(Clave, _id)!.Intentos, Is.EqualTo(1));
        Assert.That(_almacen.SubidaDe(Clave, _id), Is.EqualTo(new EstadoDeSubida(EstadoDeSubida.Reanudable, 0, 1, 2500, Sha(_bytes))));
        Assert.That(_bitacora, Does.Contain($"red: adjunto {_id} huella no coincide (422): vuelve a 0"));
    }

    [TestCase(404)]
    [TestCase(405)]   // ASP.NET contesta 405 a un HEAD sin endpoint: es el receptor sin la subida reanudable
    [TestCase(501)]
    [Description("K2-12 — Un 404, 405 o 501 en el HEAD: el adjunto va por el PUT entero, queda en modo «entero» y no se insiste")]
    public async Task UnHeadSinRutaPasaAlPutEntero(int codigo)
    {
        _receptor.SinRuta = true;
        _receptor.CodigoSinRuta = (HttpStatusCode)codigo;
        await _almacen.GuardarSueltaAsync(_id, _bytes);
        _almacen.Asociar(Clave, [_id]);
        var subida = Subida();
        var enteros = 0;
        Task<TramoDeEnvio> Entero(string id, byte[] b, CancellationToken c)
        {
            enteros++;   // falla, para que el adjunto siga pendiente y la segunda vuelta lo vuelva a pedir
            return Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Reintentar, "HTTP 503"));
        }
        for (var vez = 0; vez < 2; vez++)
            await EnvioConFotos.EnviarAsync(Clave, [_id], _almacen,
                _ => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 201") { Paquete = new(EstadoDelPaquete.Incompleto, [_id]) }),
                Entero, CancellationToken.None, (id, b, c) => subida.SubirAsync(_almacen, Clave, id, Tipo, b, null, c));

        Assert.That(enteros, Is.EqualTo(2));
        Assert.That(_receptor.Pedidos, Is.EqualTo(new[] { "HEAD" }), $"después del {codigo}, sin más HEAD");
        Assert.That(_bitacora, Does.Contain($"red: adjunto {_id} sin subida reanudable en el receptor (HEAD {codigo}): va por el PUT entero"));
    }

    [Test]
    [Description("K2-12, K3 8 — Un tipo no activado, un adjunto de una parte o menos y la lista vacía van por el PUT entero")]
    public async Task TipoNoActivadoOAdjuntoChicoVanEnteros()
    {
        Assert.That(await Subida().SubirAsync(_almacen, Clave, _id, "image/jpeg", _bytes, null, CancellationToken.None), Is.Null);
        Assert.That(await Subida().SubirAsync(_almacen, Clave, _id, Tipo, _bytes[..1000], null, CancellationToken.None), Is.Null);
        Assert.That(_receptor.Pedidos, Is.Empty);

        Assert.That(ConfiguracionReanudable.Leer("", "4096").Aplica(Tipo, 1L << 30), Is.False, "vacía, apagada");
        Assert.That(ConfiguracionReanudable.Leer("ninguno", "4096").Aplica(Tipo, 1L << 30), Is.False);
        var porDefecto = ConfiguracionReanudable.Leer(ConfiguracionReanudable.TiposPorDefecto, "4096");
        Assert.That(porDefecto.ParteBytes, Is.EqualTo(4096 * 1024));
        Assert.That(porDefecto.Aplica("video/mp4", 4096 * 1024 + 1), Is.True);
        Assert.That(porDefecto.Aplica("video/mp4", 4096 * 1024), Is.False);
        Assert.That(porDefecto.Aplica("image/jpeg", 1L << 30), Is.False);
        Assert.That(ConfiguracionReanudable.Leer("audio, video", "x").Tipos, Is.EqualTo(new[] { "audio", "video" }));
    }

    [Test]
    [Description("K2-4 — El tope va por parte: se calcula con los bytes de cada parte, y uno vencido corta esa parte sola")]
    public async Task ElTopeEsPorParte()
    {
        await SubirAsync();
        Assert.That(_topes, Is.EqualTo(new long[] { 1000, 1000, 500 }));

        _receptor.Reiniciar();
        _receptor.AntesDeLaParte = (n, ct) => n == 1 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask;
        var cortada = await SubirAsync(Subida(_ => TimeSpan.FromMilliseconds(200)));
        Assert.That(cortada!.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar));
        Assert.That(cortada.Detalle, Does.Contain("tope de la parte"));
        Assert.That(_almacen.SubidaDe(Clave, _id)!.Confirmados, Is.EqualTo(1000));
    }

    [Test]
    [Description("K2-5 — Un cambio de red a mitad de una parte la cancela (sin sumar intento) y el cliente nuevo reanuda desde el HEAD")]
    public async Task CambioDeRedCancelaYReanuda()
    {
        _receptor.AntesDeLaParte = async (n, ct) =>
        {
            if (n != 1) return;
            await _red.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
        };
        var cancelada = await SubirAsync();
        Assert.That(cancelada!.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar));
        Assert.That(cancelada.CortePorCambioDeRed, Is.True);
        Assert.That(_bitacora.Any(l => l.StartsWith($"red: adjunto {_id} parte 1000-1999/2500 cancelada por cambio de red")));

        _red = new CancellationTokenSource();
        _receptor.AntesDeLaParte = null;
        _receptor.Pedidos.Clear();
        var reanudada = await SubirAsync();
        Assert.That(reanudada!.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(_receptor.Pedidos.Take(2), Is.EqualTo(new[] { "HEAD", "PUT bytes 1000-1999/2500" }));
        Assert.That(_receptor.Recibido, Is.EqualTo(_bytes));
    }

    [Test]
    [Description("Propuesta §3.4 — outbox.items: «avance» {id, bytes, confirmados} de un adjunto pendiente que va por partes")]
    public async Task ElAvanceVaEnEstadoDeEnvio()
    {
        await _almacen.GuardarSueltaAsync(_id, _bytes);
        _almacen.Asociar(Clave, [_id]);
        Assert.That(EstadosDeEnvio.AdjuntosDe(Clave, [_id], _almacen, terminada: false)!.Avance, Is.Null, "sin subida por partes");

        _receptor.AntesDeLaParte = (n, _) => n == 1 ? throw new HttpRequestException("conexión cortada") : Task.CompletedTask;
        await SubirAsync();
        var adjuntos = EstadosDeEnvio.AdjuntosDe(Clave, [_id], _almacen, terminada: false)!;
        Assert.That(adjuntos.Avance, Is.EqualTo(new[] { new AvanceDelAdjunto(_id, 2500, 1000) }));
        Assert.That(adjuntos.Faltan, Is.EqualTo(new[] { _id }));
    }

    [Test]
    [Description("K2-12 — La fila pasa a carta muerta con lo parcial en el receptor: un DELETE, una vez")]
    public async Task CartaMuertaDescartaLoParcial()
    {
        await _almacen.GuardarSueltaAsync(_id, _bytes);
        _almacen.Asociar(Clave, [_id]);
        _receptor.AntesDeLaParte = (n, _) => n == 1 ? throw new HttpRequestException("conexión cortada") : Task.CompletedTask;
        await SubirAsync();

        var subida = Subida();
        var fila = await EnvioConFotos.EnviarAsync(Clave, [_id], _almacen,
            _ => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 200") { Paquete = new(EstadoDelPaquete.CartaMuerta, [_id]) }),
            (_, _, _) => throw new AssertionException("no se sube"), CancellationToken.None,
            (id, b, c) => subida.SubirAsync(_almacen, Clave, id, Tipo, b, null, c),
            (id, c) => subida.DescartarAsync(Clave, id, null, c));
        Assert.That(fila.Resultado, Is.EqualTo(ResultadoDeEnvio.Rechazada));
        Assert.That(_receptor.Pedidos.Count(p => p == "DELETE"), Is.EqualTo(1));
        Assert.That(_bitacora, Does.Contain($"red: adjunto {_id} subida parcial descartada (DELETE 204)"));
    }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>El receptor del contrato (§3): lo parcial en memoria; la parte entra entera o no entra.</summary>
    private sealed class ReceptorFalso(byte[] esperado) : HttpMessageHandler
    {
        private MemoryStream _parcial = new();
        private bool _completo;
        public string Huella { get; set; } = Sha(esperado);
        public bool SinRuta { get; set; }
        public HttpStatusCode CodigoSinRuta { get; set; } = HttpStatusCode.NotFound;
        public int Forzar409 { get; set; }
        public Func<int, CancellationToken, Task>? AntesDeLaParte { get; set; }
        public List<string> Pedidos { get; } = [];
        public byte[] Recibido => _parcial.ToArray();
        private int _partes;

        public void Reiniciar()
        {
            _parcial = new MemoryStream();
            _completo = false;
            _partes = 0;
            Pedidos.Clear();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            var rango = pedido.Content?.Headers.ContentRange;
            Pedidos.Add(rango is null ? pedido.Method.Method : $"{pedido.Method.Method} {rango}");
            Assert.That(pedido.RequestUri!.AbsolutePath, Does.EndWith("/subida"));
            if (SinRuta) return new HttpResponseMessage(CodigoSinRuta);
            if (pedido.Method == HttpMethod.Head) return Con(HttpStatusCode.OK, null);
            if (pedido.Method == HttpMethod.Delete)
            {
                _parcial = new MemoryStream();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            var n = _partes++;
            if (AntesDeLaParte is { } antes) await antes(n, ct);
            var datos = await pedido.Content!.ReadAsByteArrayAsync(ct);
            if (_completo) return Con(HttpStatusCode.OK, """{"status":"repetida","paquete":{"estado":"completo","faltan":[]}}""");
            if (rango!.From != _parcial.Length || Forzar409-- > 0) return Con(HttpStatusCode.Conflict, null);
            _parcial.Write(datos);
            if (_parcial.Length < rango.Length) return Con(HttpStatusCode.NoContent, null);
            if (Sha(_parcial.ToArray()) != Huella)
            {
                _parcial = new MemoryStream();
                return Con(HttpStatusCode.UnprocessableEntity, """{"detalle":"huella no coincide","paquete":{"estado":"incompleto","faltan":[]}}""");
            }
            _completo = true;
            return Con(HttpStatusCode.Created, """{"status":"ok","paquete":{"estado":"completo","faltan":[]}}""");
        }

        private HttpResponseMessage Con(HttpStatusCode codigo, string? cuerpo)
        {
            var r = new HttpResponseMessage(codigo);
            if (cuerpo is not null) r.Content = new StringContent(cuerpo, Encoding.UTF8, "application/json");
            r.Headers.TryAddWithoutValidation("Upload-Offset", (_completo ? esperado.Length : _parcial.Length).ToString());
            r.Headers.TryAddWithoutValidation("Upload-Length", esperado.Length.ToString());
            if (_completo) r.Headers.TryAddWithoutValidation("Upload-Complete", "?1");
            return r;
        }
    }
}
