using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Update;
using UICascaron.Receptor;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// ADR-0004, K2-12 — La subida reanudable del receptor (SubidasPorPartes), sin levantar el servidor: partes en orden hasta
/// el 201 con el paquete, desplazamiento que no coincide, parte repetida, parte cortada, huella que no coincide,
/// vencimiento a los 7 días, adjunto ya completo, {clave, id} fuera del manifiesto, DELETE y el candado por {clave, id}.
/// </summary>
[TestFixture]
public class SubidasPorPartesTests
{
    private sealed class Reloj : IReloj
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    }

    /// <summary>Un cuerpo que entrega sus bytes; puede esperar una señal antes de entregar o cortarse con IOException.</summary>
    private sealed class Cuerpo(byte[] bytes, Task? soltar = null, int? cortarEn = null) : Stream
    {
        private int _posicion;

        public override async ValueTask<int> ReadAsync(Memory<byte> destino, CancellationToken cancelar = default)
        {
            if (soltar is not null) await soltar.WaitAsync(cancelar);
            if (cortarEn is { } corte && _posicion >= corte) throw new IOException("la conexión se cortó");
            var tope = cortarEn is { } c ? Math.Min(bytes.Length, c) : bytes.Length;
            var n = Math.Min(destino.Length, tope - _posicion);
            bytes.AsMemory(_posicion, n).CopyTo(destino);
            _posicion += n;
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static readonly ReglaDelPaqueteCompleto Encendida = new(true, TimeSpan.FromHours(48));
    private readonly Reloj _reloj = new();
    private readonly string _video = IdDeFoto.Nuevo();
    private readonly byte[] _bytes = [.. Enumerable.Range(0, 1000).Select(i => (byte)(i * 7))];
    private string _datos = null!;
    private AlmacenDeRespuestas _almacen = null!;
    private SubidasPorPartes _subidas = null!;

    [SetUp]
    public void SetUp()
    {
        _datos = Directory.CreateTempSubdirectory("fc-receptor-subidas-").FullName;
        _almacen = new AlmacenDeRespuestas(_datos);
        _subidas = Nuevas();
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_datos, recursive: true);

    private SubidasPorPartes Nuevas(ReglaDelPaqueteCompleto? regla = null) =>
        new(_almacen, new FotosRecibidas(_almacen, _datos, _reloj, regla ?? Encendida), _datos, _reloj, regla ?? Encendida, maximoDeLaParte: 400);

    private void Sembrar(string? huella = null, string? dueno = null)
    {
        var manifiesto = new List<AdjuntoDelManifiesto> { new(_video, "video/mp4", _bytes.Length, huella ?? ReglaDelPaqueteCompleto.Huella(_bytes)) };
        var envio = new EnvioDeRespuesta("clave-1", "poc-formulario", 1, VersionSemantica.Parse("1.0.0"), _reloj.Ahora,
            new Dictionary<string, JsonElement>(), null, manifiesto);
        var r = new RespuestaRecibida("clave-1", 1, EstadoDeRecepcion.Aceptada, null, null, null, _reloj.Ahora, null, 0, envio, Dueno: dueno);
        _almacen.Con<bool>(rs => { rs[r.Clave] = r; return (true, true); });
    }

    private Task<RespuestaDeSubida> Parte(long a, long b, string? id = null, string? dueno = null) =>
        _subidas.PonerParteAsync("clave-1", id ?? _video, dueno, $"bytes {a}-{b}/{_bytes.Length}", b - a + 1, new Cuerpo(_bytes[(int)a..(int)(b + 1)]));

    private long Confirmados() => _subidas.Consultar("clave-1", _video, null).Desplazamiento!.Value;

    private bool HayParcial() => Directory.Exists(_subidas.Carpeta) && Directory.EnumerateFiles(_subidas.Carpeta, "*", SearchOption.AllDirectories).Any();

    [Test]
    [Description("K2-12 — Partes en orden hasta completar: 204 con el desplazamiento y, en la última, el 201 del PUT entero con el paquete")]
    public async Task PartesEnOrdenHastaCompletar()
    {
        Sembrar();
        var primera = await Parte(0, 399);
        var segunda = await Parte(400, 799);
        Assert.That(Confirmados(), Is.EqualTo(800));
        var ultima = await Parte(800, 999);
        var recibido = _almacen.Todas().Single().FotosRecibidas!.Single();
        Assert.Multiple(() =>
        {
            Assert.That((primera.Status, primera.Desplazamiento), Is.EqualTo((204, 400L)));
            Assert.That((segunda.Status, segunda.Desplazamiento), Is.EqualTo((204, 800L)));
            Assert.That((ultima.Status, ultima.Desplazamiento, ultima.Completo), Is.EqualTo((201, 1000L, true)));
            Assert.That(ultima.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.Completo));
            Assert.That(ultima.Paquete.Faltan, Is.Empty);
            Assert.That((recibido.Id, recibido.Tipo, recibido.Sha256), Is.EqualTo((_video, "video/mp4", ReglaDelPaqueteCompleto.Huella(_bytes))));
            Assert.That(File.ReadAllBytes(new FotosRecibidas(_almacen, _datos, _reloj, Encendida).Ruta("clave-1", _video, "video/mp4")), Is.EqualTo(_bytes));
            Assert.That(HayParcial(), Is.False, "lo parcial se borra al completar");
        });
    }

    [Test]
    [Description("K2-12 — Un desplazamiento que no coincide da 409 con el N real y no escribe nada")]
    public async Task DesplazamientoQueNoCoincideDa409ConElReal()
    {
        Sembrar();
        await Parte(0, 399);
        var salteada = await Parte(800, 999);
        Assert.Multiple(() =>
        {
            Assert.That((salteada.Status, salteada.Desplazamiento), Is.EqualTo((409, 400L)));
            Assert.That(Confirmados(), Is.EqualTo(400));
        });
    }

    [Test]
    [Description("K2-12 — Una parte repetida (la respuesta del 204 se perdió) da 409 con el N real")]
    public async Task ParteRepetidaDa409()
    {
        Sembrar();
        await Parte(0, 399);
        var repetida = await Parte(0, 399);
        Assert.Multiple(() =>
        {
            Assert.That((repetida.Status, repetida.Desplazamiento), Is.EqualTo((409, 400L)));
            Assert.That(Confirmados(), Is.EqualTo(400));
        });
    }

    [Test]
    [Description("K2-12, K2-5 — Una parte cortada (cuerpo corto o conexión que se cae) se descarta entera: no avanza el desplazamiento")]
    public async Task ParteCortadaNoAvanza()
    {
        Sembrar();
        await Parte(0, 399);
        var corta = await _subidas.PonerParteAsync("clave-1", _video, null, "bytes 400-799/1000", 400, new Cuerpo(_bytes[400..600]));
        var caida = await _subidas.PonerParteAsync("clave-1", _video, null, "bytes 400-799/1000", 400, new Cuerpo(_bytes[400..800], cortarEn: 250));
        var sigue = await Parte(400, 799);
        Assert.Multiple(() =>
        {
            Assert.That((corta.Status, corta.Desplazamiento), Is.EqualTo((400, 400L)));
            Assert.That((caida.Status, caida.Desplazamiento), Is.EqualTo((400, 400L)));
            Assert.That((sigue.Status, sigue.Desplazamiento), Is.EqualTo((204, 800L)), "se reanuda desde el borde de la parte anterior");
        });
    }

    [Test]
    [Description("K2-12, K2-8 — Una huella que no coincide con el manifiesto da 422, borra lo parcial y el adjunto sigue en «faltan»")]
    public async Task HuellaQueNoCoincideDa422YBorra()
    {
        Sembrar(huella: ReglaDelPaqueteCompleto.Huella([1, 2, 3]));
        await Parte(0, 399);
        await Parte(400, 799);
        var ultima = await Parte(800, 999);
        Assert.Multiple(() =>
        {
            Assert.That((ultima.Status, ultima.Detalle, ultima.Desplazamiento), Is.EqualTo((422, "huella no coincide", 0L)));
            Assert.That(HayParcial(), Is.False);
            Assert.That(Confirmados(), Is.EqualTo(0));
            Assert.That(ReglaDelPaqueteCompleto.Faltan(_almacen.Todas().Single()), Is.EqualTo(new[] { _video }));
        });
    }

    [Test]
    [Description("K2-12 — Lo parcial vence a los 7 días sin avance: en el HEAD de la clave y en el barrido al arrancar")]
    public async Task VenceALosSieteDias()
    {
        Sembrar();
        await Parte(0, 399);
        _reloj.Ahora += TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1);
        var antes = _subidas.Consultar("clave-1", _video, null);
        _reloj.Ahora += TimeSpan.FromMinutes(1);
        var despues = _subidas.Consultar("clave-1", _video, null);
        var vencida = await Parte(400, 799);

        await Parte(0, 399);
        _reloj.Ahora += TimeSpan.FromDays(8);
        var barridas = Nuevas().BarrerVencidas();
        Assert.Multiple(() =>
        {
            Assert.That((antes.Desplazamiento, antes.Vence), Is.EqualTo((400L, TimeSpan.FromMinutes(1))));
            Assert.That((despues.Desplazamiento, despues.Vence), Is.EqualTo((0L, SubidasPorPartes.Vencimiento)));
            Assert.That((vencida.Status, vencida.Desplazamiento), Is.EqualTo((409, 0L)), "vencida, N volvió a 0");
            Assert.That(barridas, Is.EqualTo(1));
            Assert.That(HayParcial(), Is.False);
        });
    }

    [Test]
    [Description("K2-12 — Un adjunto ya completo (por el PUT entero) da 200 «repetida» con Upload-Complete y el HEAD lo dice")]
    public async Task AdjuntoYaCompletoDaRepetida()
    {
        Sembrar();
        var entero = new FotosRecibidas(_almacen, _datos, _reloj, Encendida).RecibirAdjunto("clave-1", _video, null, "video/mp4", _bytes);
        var cabeza = _subidas.Consultar("clave-1", _video, null);
        var parte = await Parte(0, 399);
        Assert.Multiple(() =>
        {
            Assert.That(entero.Status, Is.EqualTo(201));
            Assert.That((cabeza.Status, cabeza.Desplazamiento, cabeza.Largo, cabeza.Completo), Is.EqualTo((200, 1000L, 1000L, true)));
            Assert.That((parte.Status, parte.Detalle, parte.Completo), Is.EqualTo((200, "repetida, no se duplicó", true)));
            Assert.That(parte.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.Completo));
        });
    }

    [Test]
    [Description("K2-12 — Fuera del manifiesto, ajeno, sin la pieza o sin respuesta: 404 en HEAD, PUT y DELETE (el teléfono usa el PUT entero)")]
    public async Task FueraDelManifiestoDa404()
    {
        Sembrar(dueno: "ana");
        var otro = IdDeFoto.Nuevo();
        var codigos = new[]
        {
            _subidas.Consultar("clave-1", otro, "ana").Status,
            (await Parte(0, 399, id: otro, dueno: "ana")).Status,
            _subidas.Descartar("clave-1", otro, "ana").Status,
            _subidas.Consultar("clave-1", _video, "beto").Status,
            _subidas.Consultar("clave-2", _video, "ana").Status,
            Nuevas(new ReglaDelPaqueteCompleto(false, TimeSpan.FromHours(48))).Consultar("clave-1", _video, "ana").Status,
        };
        Assert.Multiple(() =>
        {
            Assert.That(codigos, Is.All.EqualTo(404));
            Assert.That(_subidas.Consultar("clave-1", _video, "ana").Status, Is.EqualTo(200));
        });
    }

    [Test]
    [Description("K2-12 — DELETE borra lo parcial (204, también sin nada) y el teléfono vuelve a empezar de 0")]
    public async Task DeleteBorraLoParcial()
    {
        Sembrar();
        await Parte(0, 399);
        var borrada = _subidas.Descartar("clave-1", _video, null);
        var otraVez = _subidas.Descartar("clave-1", _video, null);
        Assert.Multiple(() =>
        {
            Assert.That((borrada.Status, otraVez.Status), Is.EqualTo((204, 204)));
            Assert.That(Confirmados(), Is.EqualTo(0));
            Assert.That(HayParcial(), Is.False);
        });
    }

    [Test]
    [Description("K2-12 — Un candado por {clave, id}: el segundo PUT a la vez da 409; el primero termina bien")]
    public async Task SegundoPutALaVezDa409()
    {
        Sembrar();
        var soltar = new TaskCompletionSource();
        var primero = _subidas.PonerParteAsync("clave-1", _video, null, "bytes 0-399/1000", 400, new Cuerpo(_bytes[..400], soltar.Task));
        var segundo = await Parte(0, 399);
        var borrar = _subidas.Descartar("clave-1", _video, null);
        soltar.SetResult();
        var terminado = await primero;
        Assert.Multiple(() =>
        {
            Assert.That((segundo.Status, segundo.Desplazamiento), Is.EqualTo((409, 0L)));
            Assert.That(borrar.Status, Is.EqualTo(409));
            Assert.That((terminado.Status, terminado.Desplazamiento), Is.EqualTo((204, 400L)));
        });
    }

    [Test]
    [Description("K2-12 — Content-Range mal formado, L distinto del manifiesto o Content-Length ≠ b-a+1 dan 400; una parte grande, 413")]
    public async Task RangoMalOParteGrande()
    {
        Sembrar();
        Task<RespuestaDeSubida> Con(string? rango, long? largo) =>
            _subidas.PonerParteAsync("clave-1", _video, null, rango, largo, new Cuerpo(_bytes[..(int)Math.Min(largo ?? 10, 1000)]));
        var codigos = new[]
        {
            (await Con(null, 10)).Status,
            (await Con("bytes 0-9", 10)).Status,
            (await Con("bytes 9-0/1000", 10)).Status,
            (await Con("bytes 0-9/999", 10)).Status,
            (await Con("bytes 0-9/1000", 11)).Status,
            (await Con("bytes 0-9/1000", null)).Status,
        };
        var grande = await Con("bytes 0-499/1000", 500);
        Assert.Multiple(() =>
        {
            Assert.That(codigos, Is.All.EqualTo(400));
            Assert.That(grande.Status, Is.EqualTo(413));
            Assert.That(Confirmados(), Is.EqualTo(0));
        });
    }

    [Test]
    [Description("K2-12 — Cuando la respuesta pasa a VersionRetirada o CartaMuerta, DescartarClave borra lo parcial de sus adjuntos")]
    public async Task DescartarClaveBorraTodo()
    {
        Sembrar();
        await Parte(0, 399);
        _subidas.DescartarClave("clave-1");
        Assert.Multiple(() =>
        {
            Assert.That(HayParcial(), Is.False);
            Assert.That(Confirmados(), Is.EqualTo(0));
        });
    }
}
