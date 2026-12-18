using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Tests.Fotos;
using UICascaron.Core.Update;
using UICascaron.Receptor;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// camera.capture — PUT /respuestas/{clave}/fotos/{id} del receptor didáctico, sin levantar el servidor: idempotente por
/// {clave, id}, sólo el dueño, límite de tamaño, sólo JPEG sin ubicación y guardada junto a la respuesta. La capa HTTP
/// (RecepcionDeFotos.cs) lee el cuerpo con el mismo límite y traduce el resultado; no se prueba acá.
/// </summary>
[TestFixture]
public class FotosDelReceptorTests
{
    private sealed class Reloj : IReloj
    {
        public DateTimeOffset Ahora { get; } = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    }

    private string _datos = null!;
    private AlmacenDeRespuestas _almacen = null!;
    private FotosRecibidas _fotos = null!;
    private readonly string _foto = IdDeFoto.Nuevo();

    [SetUp]
    public void SetUp()
    {
        _datos = Directory.CreateTempSubdirectory("fc-receptor-fotos-").FullName;
        _almacen = new AlmacenDeRespuestas(_datos);
        _fotos = new FotosRecibidas(_almacen, _datos, new Reloj());
        Sembrar("clave-1", "u-1", [_foto]);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_datos, recursive: true);

    private void Sembrar(string clave, string? dueno, IReadOnlyList<string>? fotos)
    {
        var envio = new EnvioDeRespuesta(clave, "poc-formulario", 1, VersionSemantica.Parse("1.0.0"), new Reloj().Ahora,
            new Dictionary<string, JsonElement>(), fotos);
        _almacen.Con<bool>(r =>
        {
            r[clave] = new RespuestaRecibida(clave, 1, EstadoDeRecepcion.Aceptada, null, null, null, new Reloj().Ahora, null, 0, envio, dueno);
            return (true, true);
        });
    }

    private (int Status, string Detalle) Subir(string clave = "clave-1", string? id = null, string? dueno = "u-1", string? tipo = "image/jpeg", byte[]? cuerpo = null) =>
        _fotos.Recibir(clave, id ?? _foto, dueno, tipo, cuerpo ?? MuestrasJpeg.Sin);

    [Test]
    [Description("201 la primera vez y 200 la misma foto otra vez (no se duplica); otra foto con el mismo id, 409")]
    public void IdempotentePorClaveEId()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Subir().Status, Is.EqualTo(201));
            Assert.That(Subir().Status, Is.EqualTo(200));
            Assert.That(Subir(cuerpo: MuestrasJpeg.ProgresivoSin).Status, Is.EqualTo(409));
            Assert.That(_almacen.Todas().Single(r => r.Clave == "clave-1").FotosRecibidas, Has.Count.EqualTo(1));
        });
    }

    [Test]
    [Description("Se guarda junto a la respuesta: el archivo en fotos/{clave}/{id}.jpg y la lista en respuestas.json")]
    public void SeGuardaJuntoALaRespuesta()
    {
        Subir();
        var releido = new AlmacenDeRespuestas(_datos).Todas().Single(r => r.Clave == "clave-1");
        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllBytes(Path.Combine(_datos, "fotos", "clave-1", _foto + ".jpg")), Is.EqualTo(MuestrasJpeg.Sin));
            Assert.That(releido.FotosRecibidas!.Single().Id, Is.EqualTo(_foto));
            Assert.That(releido.FotosRecibidas!.Single().Bytes, Is.EqualTo(MuestrasJpeg.Sin.Length));
            Assert.That(_fotos.Buscar("clave-1", _foto, "u-1", conAutenticacion: true), Is.Not.Null);
            Assert.That(_fotos.Buscar("clave-1", _foto, "u-2", conAutenticacion: true), Is.Null, "ajena = como si no existiera");
        });
    }

    [Test]
    [Description("Primero la respuesta (404), sólo su dueño (403) y sólo las fotos que la respuesta nombra (422)")]
    public void LaRespuestaDecide()
    {
        Sembrar("sin-fotos", "u-1", null);
        Assert.Multiple(() =>
        {
            Assert.That(Subir(clave: "no-existe").Status, Is.EqualTo(404));
            Assert.That(Subir(dueno: "u-2").Status, Is.EqualTo(403));
            Assert.That(Subir(dueno: null).Status, Is.EqualTo(403));
            Assert.That(Subir(id: IdDeFoto.Nuevo()).Status, Is.EqualTo(422));
            Assert.That(Subir(clave: "sin-fotos").Status, Is.EqualTo(422));
        });
    }

    [Test]
    [Description("Antes de leer el cuerpo: id (400), respuesta (404), dueño (403) y que la nombre (422); null = seguir")]
    public void RevisarAntesDelCuerpo()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_fotos.Revisar("clave-1", _foto, "u-1"), Is.Null);
            Assert.That(_fotos.Revisar("no-existe", _foto, "u-1")?.Status, Is.EqualTo(404));
            Assert.That(_fotos.Revisar("clave-1", _foto, "u-2")?.Status, Is.EqualTo(403));
            Assert.That(_fotos.Revisar("clave-1", IdDeFoto.Nuevo(), "u-1")?.Status, Is.EqualTo(422));
            Assert.That(_fotos.Revisar("clave-1", "x", "u-1")?.Status, Is.EqualTo(400));
        });
    }

    [Test]
    [Description("image/jpeg (415), hasta 10 MB (413), un JPEG legible y sin ubicación (422), id con la forma del cascarón (400)")]
    public void ElCuerpo()
    {
        var grande = new byte[FotosRecibidas.LimiteDeBytes + 1];
        MuestrasJpeg.Sin.CopyTo(grande, 0);
        Assert.Multiple(() =>
        {
            Assert.That(Subir(tipo: "image/png").Status, Is.EqualTo(415));
            Assert.That(Subir(tipo: null).Status, Is.EqualTo(415));
            Assert.That(Subir(cuerpo: grande).Status, Is.EqualTo(413));
            Assert.That(Subir(cuerpo: [1, 2, 3, 4]).Status, Is.EqualTo(422));
            Assert.That(Subir(cuerpo: MuestrasJpeg.Con).Status, Is.EqualTo(422), "con GPS no se acepta");
            Assert.That(Subir(id: "../../respuestas").Status, Is.EqualTo(400));
            // Revisión: algo después del fin de imagen, o un byte basura con un Exif escondido detrás.
            Assert.That(Subir(cuerpo: [.. MuestrasJpeg.Sin, 0xFF, 0xD8, 0xFF, 0xD9]).Status, Is.EqualTo(422));
            Assert.That(Subir(cuerpo: MuestrasJpeg.ConBasuraAntesDelSos()).Status, Is.EqualTo(422));
            Assert.That(Directory.Exists(Path.Combine(_datos, "fotos")), Is.False, "nada rechazado llegó al disco");
        });
    }
}
