using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Tests.Fotos;
using UICascaron.Core.Update;
using UICascaron.Receptor;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// ADR-0004, K2-8 y K2-9; respuestas 12, 13 y 14 del PO — La regla del paquete completo del receptor, sin levantar el
/// servidor: estados deducidos, verificación de cada adjunto contra el manifiesto, idempotencia, pieza apagada, cierre a
/// mano, totales y «trabado». La capa HTTP la recorre scripts/paquete-completo.sh contra el receptor levantado.
/// </summary>
[TestFixture]
public class PaqueteCompletoTests
{
    private sealed class Reloj : IReloj
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    }

    private static readonly ReglaDelPaqueteCompleto Encendida = new(true, TimeSpan.FromHours(48));
    private readonly Reloj _reloj = new();
    private readonly string _foto = IdDeFoto.Nuevo();
    private readonly string _audio = IdDeFoto.Nuevo();
    private readonly byte[] _bytesDelAudio = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
    private string _datos = null!;
    private AlmacenDeRespuestas _almacen = null!;

    [SetUp]
    public void SetUp()
    {
        _datos = Directory.CreateTempSubdirectory("fc-receptor-paquete-").FullName;
        _almacen = new AlmacenDeRespuestas(_datos);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_datos, recursive: true);

    private AdjuntoDelManifiesto DeLaFoto() => new(_foto, "image/jpeg", MuestrasJpeg.Sin.Length, ReglaDelPaqueteCompleto.Huella(MuestrasJpeg.Sin));
    private AdjuntoDelManifiesto DelAudio(string? huella = null) => new(_audio, "audio/mp4", _bytesDelAudio.Length, huella ?? ReglaDelPaqueteCompleto.Huella(_bytesDelAudio));

    private RespuestaRecibida Sembrar(IReadOnlyList<AdjuntoDelManifiesto>? manifiesto, IReadOnlyList<string>? fotos = null)
    {
        var envio = new EnvioDeRespuesta("clave-1", "poc-formulario", 1, VersionSemantica.Parse("1.0.0"), _reloj.Ahora,
            new Dictionary<string, JsonElement>(), fotos ?? manifiesto?.Where(a => a.Tipo == "image/jpeg").Select(a => a.Id).ToList(), manifiesto);
        var r = new RespuestaRecibida("clave-1", 1, EstadoDeRecepcion.Aceptada, null, null, null, _reloj.Ahora, null, 0, envio);
        _almacen.Con<bool>(rs => { rs[r.Clave] = r; return (true, true); });
        return r;
    }

    private RecepcionDeAdjunto Subir(string id, string tipo, byte[] cuerpo, ReglaDelPaqueteCompleto? regla = null) =>
        new FotosRecibidas(_almacen, _datos, _reloj, regla ?? Encendida).RecibirAdjunto("clave-1", id, null, tipo, cuerpo);

    [Test]
    [Description("K2-8 — Una respuesta sin adjuntos pasa directo a Completo, sin faltantes")]
    public void SinAdjuntosPasaDirectoACompleto()
    {
        var p = Encendida.Contestar(Sembrar(null));
        Assert.Multiple(() =>
        {
            Assert.That(p!.Estado, Is.EqualTo(EstadoDelPaquete.Completo));
            Assert.That(p.Faltan, Is.Empty);
        });
    }

    [Test]
    [Description("K2-8 — Dos adjuntos (foto y audio) en distinto orden: Incompleto con el que falta, y Completo con el último")]
    public void DosAdjuntosEnDistintoOrden()
    {
        Sembrar([DeLaFoto(), DelAudio()]);
        Assert.That(Encendida.Contestar(_almacen.Todas().Single())!.Faltan, Is.EquivalentTo(new[] { _foto, _audio }));
        var primero = Subir(_audio, "audio/mp4", _bytesDelAudio);
        var segundo = Subir(_foto, "image/jpeg", MuestrasJpeg.Sin);
        Assert.Multiple(() =>
        {
            Assert.That(primero.Status, Is.EqualTo(201));
            Assert.That(primero.Paquete, Is.EqualTo(new RespuestaDelPaquete(EstadoDelPaquete.Incompleto, [_foto])).Using<RespuestaDelPaquete>(Igual));
            Assert.That(segundo.Status, Is.EqualTo(201));
            Assert.That(segundo.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.Completo));
            Assert.That(segundo.Paquete.Faltan, Is.Empty);
        });
    }

    [Test]
    [Description("K2-8 — Huella distinta de la del manifiesto: 422 con su motivo, y el adjunto sigue en faltan")]
    public void HuellaMalSeRechazaYSigueFaltando()
    {
        Sembrar([DelAudio(huella: new string('0', 64))]);
        var r = Subir(_audio, "audio/mp4", _bytesDelAudio);
        Assert.Multiple(() =>
        {
            Assert.That(r.Status, Is.EqualTo(422));
            Assert.That(r.Detalle, Does.Contain("huella"));
            Assert.That(r.Paquete!.Faltan, Is.EqualTo(new[] { _audio }));
        });
    }

    [Test]
    [Description("K2-8 — Un byte de más (o un audio cortado): 422 por los bytes, sigue Incompleto")]
    public void BytesDeMasSeRechaza()
    {
        Sembrar([DelAudio()]);
        var r = Subir(_audio, "audio/mp4", [.. _bytesDelAudio, 0]);
        Assert.Multiple(() =>
        {
            Assert.That(r.Status, Is.EqualTo(422));
            Assert.That(r.Detalle, Does.Contain("bytes"));
            Assert.That(r.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.Incompleto));
        });
    }

    [Test]
    [Description("K2-8 — El mismo adjunto otra vez: 200, no se duplica y contesta el estado vigente")]
    public void ReenvioIgualContestaElEstadoVigente()
    {
        Sembrar([DelAudio()]);
        Subir(_audio, "audio/mp4", _bytesDelAudio);
        var otra = Subir(_audio, "audio/mp4", _bytesDelAudio);
        Assert.Multiple(() =>
        {
            Assert.That(otra.Status, Is.EqualTo(200));
            Assert.That(otra.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.Completo));
            Assert.That(_almacen.Todas().Single().FotosRecibidas, Has.Count.EqualTo(1));
        });
    }

    [Test]
    [Description("ADR-0004, regla 10 — Apagada: sin «paquete», sólo las fotos de «fotos» y sin verificar el manifiesto, como antes")]
    public void PiezaApagadaSePortaComoAntes()
    {
        var apagada = new ReglaDelPaqueteCompleto(false, TimeSpan.FromHours(48));
        Sembrar([DeLaFoto() with { Sha256 = new string('0', 64) }, DelAudio()], fotos: [_foto]);
        var audio = Subir(_audio, "audio/mp4", _bytesDelAudio, apagada);
        var foto = Subir(_foto, "image/jpeg", MuestrasJpeg.Sin, apagada);
        Assert.Multiple(() =>
        {
            Assert.That(audio.Status, Is.EqualTo(422), "apagada, el audio del manifiesto no está en «fotos»");
            Assert.That(foto.Status, Is.EqualTo(201), "apagada, la huella del manifiesto no se mira");
            Assert.That(audio.Paquete, Is.Null);
            Assert.That(foto.Paquete, Is.Null);
            Assert.That(apagada.Contestar(_almacen.Todas().Single()), Is.Null);
            Assert.That(_almacen.Todas().Single().UltimoContacto, Is.Null);
        });
    }

    [Test]
    [Description("Respuesta 14 del PO — El cierre a mano sin motivo o sin firma se rechaza; con los dos, CerradoSinAdjunto, que cuenta")]
    public void CierreAManoPideMotivoYFirma()
    {
        var r = Sembrar([DelAudio()]);
        var sinMotivo = Encendida.Cerrar(r, " ", "el administrador", _reloj.Ahora);
        var conMotivo = Encendida.Cerrar(r, "el audio se perdió con el teléfono", "el administrador", _reloj.Ahora);
        Assert.Multiple(() =>
        {
            Assert.That(sinMotivo.Status, Is.EqualTo(400));
            Assert.That(sinMotivo.Cerrada, Is.Null);
            Assert.That(conMotivo.Status, Is.EqualTo(200));
            Assert.That(ReglaDelPaqueteCompleto.Estado(conMotivo.Cerrada!), Is.EqualTo(EstadoDelPaquete.CerradoSinAdjunto));
            Assert.That(conMotivo.Cerrada!.Cierre!.Firma, Is.EqualTo("el administrador"));
            Assert.That(ReglaDelPaqueteCompleto.Cuenta(conMotivo.Cerrada), Is.True);
            Assert.That(Encendida.Cerrar(conMotivo.Cerrada, "otra vez", "x", _reloj.Ahora).Status, Is.EqualTo(409));
        });
    }

    [Test]
    [Description("Respuesta 12 del PO — Un Incompleto no cuenta en los totales; un Completo sí")]
    public void TotalesSinIncompletos()
    {
        var incompleta = Sembrar([DelAudio()]);
        Subir(_audio, "audio/mp4", _bytesDelAudio);
        Assert.Multiple(() =>
        {
            Assert.That(ReglaDelPaqueteCompleto.Cuenta(incompleta), Is.False);
            Assert.That(ReglaDelPaqueteCompleto.Cuenta(_almacen.Todas().Single()), Is.True);
        });
    }

    [Test]
    [Description("Respuesta 13 del PO — «Trabado» se cuenta desde el último contacto del teléfono, no desde que llegaron los datos")]
    public void TrabadoDesdeElUltimoContacto()
    {
        Sembrar([DelAudio()]);
        _reloj.Ahora = _reloj.Ahora.AddHours(47);
        Subir(_audio, "audio/mp4", [1, 2, 3]); // rechazado, pero es contacto
        var r = _almacen.Todas().Single();
        Assert.Multiple(() =>
        {
            Assert.That(r.UltimoContacto, Is.EqualTo(_reloj.Ahora));
            Assert.That(Encendida.Trabado(r, _reloj.Ahora.AddHours(2)), Is.False, "49 h desde los datos, 2 h desde el contacto");
            Assert.That(Encendida.Trabado(r, _reloj.Ahora.AddHours(48)), Is.True);
        });
    }

    private static bool Igual(RespuestaDelPaquete a, RespuestaDelPaquete b) => a.Estado == b.Estado && a.Faltan.SequenceEqual(b.Faltan);
}
