using System.Security.Cryptography;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Outbox;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>
/// K2-1, K2-7, K2-8 y respuesta 9 del PO — La regla del paquete completo del lado del teléfono: el manifiesto al guardar
/// la fila, los archivos guardados hasta el Completo, el reenvío de lo que el servidor dice que falta (aunque tenga su
/// marca .ok), el incompleto que no cuenta intento y los días de lo enviado. Sin «paquete» en la respuesta, lo de antes.
/// </summary>
[TestFixture]
public class PaqueteCompletoTests
{
    private const string Clave = "clave-paquete-1";
    private string _raiz = null!;
    private AlmacenDeFotos _almacen = null!;
    private readonly List<string> _pedidos = [];

    [SetUp]
    public void SetUp()
    {
        _raiz = Directory.CreateTempSubdirectory("fc-paquete-").FullName;
        _almacen = new AlmacenDeFotos(_raiz);
        _pedidos.Clear();
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_raiz, recursive: true);

    private async Task<string> AdjuntarAsync(byte[] bytes)
    {
        var id = IdDeFoto.Nuevo();
        await _almacen.GuardarSueltaAsync(id, bytes);
        Assert.That(_almacen.Asociar(Clave, [id]), Is.Empty);
        return id;
    }

    private static RespuestaDelPaquete P(EstadoDelPaquete estado, params string[] faltan) => new(estado, faltan);

    private Func<CancellationToken, Task<TramoDeEnvio>> Post(RespuestaDelPaquete? paquete) => _ =>
    {
        _pedidos.Add("POST");
        return Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 200") { Paquete = paquete });
    };

    /// <summary>Cada PUT contesta lo que diga la función (resultado y paquete), y queda anotado.</summary>
    private Func<string, byte[], CancellationToken, Task<TramoDeEnvio>> Put(Func<string, TramoDeEnvio> contesta) => (id, bytes, _) =>
    {
        _pedidos.Add($"PUT {id} ({bytes.Length})");
        return Task.FromResult(contesta(id));
    };

    private static TramoDeEnvio Ok(RespuestaDelPaquete? paquete) => new(ResultadoDeEnvio.Aceptada, "HTTP 200") { Paquete = paquete };

    private Task<TramoDeEnvio> EnviarAsync(IReadOnlyList<string> ids, RespuestaDelPaquete? post, Func<string, TramoDeEnvio> put) =>
        EnvioConFotos.EnviarAsync(Clave, ids, _almacen, Post(post), Put(put), CancellationToken.None);

    [Test]
    [Description("K2-8 — El manifiesto de la fila: id, image/jpeg, bytes y SHA-256 en hex minúsculas de cada archivo")]
    public async Task ManifiestoConBytesYHuella()
    {
        var a = await AdjuntarAsync(MuestrasJpeg.Sin);
        var b = await AdjuntarAsync([.. MuestrasJpeg.Sin, 0x00, 0x01]);

        var manifiesto = await _almacen.ManifiestoAsync(Clave, [a, b, a]);

        Assert.That(manifiesto, Is.Not.Null);
        Assert.That(manifiesto!.Select(m => m.Id), Is.EqualTo(new[] { a, b }), "uno por adjunto, sin repetir");
        Assert.That(manifiesto[0].Tipo, Is.EqualTo("image/jpeg"));
        Assert.That(manifiesto[0].Bytes, Is.EqualTo(MuestrasJpeg.Sin.Length));
        Assert.That(manifiesto[1].Bytes, Is.EqualTo(MuestrasJpeg.Sin.Length + 2));
        // Referencia independiente: la huella de los bytes originales, no la del archivo leído por el almacén.
        Assert.That(manifiesto[0].Sha256, Is.EqualTo(Convert.ToHexStringLower(SHA256.HashData(MuestrasJpeg.Sin))));
        Assert.That(manifiesto[1].Sha256, Does.Match("^[0-9a-f]{64}$"));
        Assert.That(manifiesto[1].Sha256, Is.Not.EqualTo(manifiesto[0].Sha256));
        Assert.That(await _almacen.ManifiestoAsync(Clave, [a, IdDeFoto.Nuevo()]), Is.Null, "si falta un archivo, no hay manifiesto");
    }

    [Test]
    [Description("K2-1 — Con paquete incompleto, lo aceptado queda marcado y el archivo se guarda; la fila no sale")]
    public async Task IncompletoGuardaLosArchivosYNoCuentaIntento()
    {
        var a = await AdjuntarAsync(MuestrasJpeg.Sin);
        var b = await AdjuntarAsync(MuestrasJpeg.Sin);

        // El servidor recibe las dos, pero todavía no da el paquete por completo (por ejemplo, verifica después).
        var tramo = await EnviarAsync([a, b], P(EstadoDelPaquete.Incompleto, a, b),
            id => Ok(id == a ? P(EstadoDelPaquete.Incompleto, b) : P(EstadoDelPaquete.Incompleto)));

        Assert.That(tramo.Resultado, Is.EqualTo(ResultadoDeEnvio.Incompleto));
        Assert.That(EnvioConFotos.CuentaIntento(tramo.Resultado), Is.False, "K2-7: incompleto no es una falla");
        Assert.That(EnvioConFotos.CuentaIntento(ResultadoDeEnvio.Reintentar), Is.True);
        Assert.That(_pedidos, Has.Count.EqualTo(3));
        foreach (var id in new[] { a, b })
        {
            Assert.That(_almacen.Estado(Clave, id), Is.EqualTo(EstadoDeLaFoto.Enviada));
            Assert.That(await _almacen.LeerAsync(Clave, id), Is.Not.Null, "el archivo se guarda hasta el Completo");
        }
        Assert.That(_almacen.Contar().Pendientes, Is.Zero, "lo marcado no cuenta como pendiente en Diagnóstico");
    }

    [Test]
    [Description("K2-8 — Completo con el último adjunto: Aceptada, y los archivos siguen en el teléfono")]
    public async Task CompletoConElUltimoAdjunto()
    {
        var a = await AdjuntarAsync(MuestrasJpeg.Sin);
        var b = await AdjuntarAsync(MuestrasJpeg.Sin);

        var tramo = await EnviarAsync([a, b], P(EstadoDelPaquete.Incompleto, a, b),
            id => Ok(id == a ? P(EstadoDelPaquete.Incompleto, b) : P(EstadoDelPaquete.Completo)));

        Assert.That(tramo.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(tramo.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.Completo));
        Assert.That(await _almacen.LeerAsync(Clave, a), Is.Not.Null);
        Assert.That(await _almacen.LeerAsync(Clave, b), Is.Not.Null);
    }

    [Test]
    [Description("K3 14 — Cerrado sin adjunto por el administrador: Aceptada sin subir nada")]
    public async Task CerradoSinAdjuntoTermina()
    {
        var a = await AdjuntarAsync(MuestrasJpeg.Sin);

        var tramo = await EnviarAsync([a], P(EstadoDelPaquete.CerradoSinAdjunto), _ => throw new AssertionException("no se sube nada"));

        Assert.That(tramo.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(_pedidos, Is.EqualTo(new[] { "POST" }));
        Assert.That(_almacen.Estado(Clave, a), Is.EqualTo(EstadoDeLaFoto.Enviada));
        Assert.That(await _almacen.LeerAsync(Clave, a), Is.Not.Null);
    }

    [Test]
    [Description("K2-8 — Con faltan, se vuelve a subir sólo eso, aunque ya tenga su marca .ok: el servidor manda")]
    public async Task ReenviaSoloLoQueFaltaAunqueTengaMarca()
    {
        var a = await AdjuntarAsync(MuestrasJpeg.Sin);
        var b = await AdjuntarAsync(MuestrasJpeg.Sin);
        await EnviarAsync([a, b], P(EstadoDelPaquete.Incompleto, a, b), _ => Ok(P(EstadoDelPaquete.Incompleto, a)));
        Assert.That(_almacen.Estado(Clave, a), Is.EqualTo(EstadoDeLaFoto.Enviada), "a tiene su marca .ok");
        _pedidos.Clear();

        var tramo = await EnviarAsync([a, b], P(EstadoDelPaquete.Incompleto, a), _ => Ok(P(EstadoDelPaquete.Completo)));

        Assert.That(tramo.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(_pedidos, Is.EqualTo(new[] { "POST", $"PUT {a} ({MuestrasJpeg.Sin.Length})" }));
    }

    [Test]
    [Description("Sin paquete en la respuesta (pieza apagada en el receptor): la foto aceptada se borra como antes")]
    public async Task SinPaqueteBorraComoAntes()
    {
        var a = await AdjuntarAsync(MuestrasJpeg.Sin);

        var tramo = await EnviarAsync([a], null, _ => Ok(null));

        Assert.That(tramo.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
        Assert.That(tramo.Paquete, Is.Null);
        Assert.That(_almacen.Estado(Clave, a), Is.EqualTo(EstadoDeLaFoto.Enviada));
        Assert.That(await _almacen.LeerAsync(Clave, a), Is.Null, "sin paquete, el archivo se borra al aceptarlo");
    }

    [Test]
    [Description("Un adjunto que no coincide con el manifiesto (422, sigue en faltan) se reintenta; carta muerta rechaza; lo que el servidor pide y no está, también")]
    public async Task AdjuntoRechazadoCartaMuertaYFaltaEnElTelefono()
    {
        var a = await AdjuntarAsync(MuestrasJpeg.Sin);
        var no422 = await EnviarAsync([a], P(EstadoDelPaquete.Incompleto, a),
            _ => new TramoDeEnvio(ResultadoDeEnvio.Rechazada, "HTTP 422 huella") { Paquete = P(EstadoDelPaquete.Incompleto, a) });
        Assert.That(no422.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar));
        Assert.That(_almacen.Estado(Clave, a), Is.EqualTo(EstadoDeLaFoto.Pendiente));

        var muerta = await EnviarAsync([a], P(EstadoDelPaquete.Incompleto, a),
            _ => new TramoDeEnvio(ResultadoDeEnvio.Rechazada, "HTTP 422") { Paquete = P(EstadoDelPaquete.CartaMuerta) });
        Assert.That(muerta.Resultado, Is.EqualTo(ResultadoDeEnvio.Rechazada));

        // a ya enviada y borrada sin paquete (antes de encender la pieza); el servidor la pide: no hay cómo traerla.
        await EnviarAsync([a], null, _ => Ok(null));
        var falta = await EnviarAsync([a], P(EstadoDelPaquete.Incompleto, a), _ => throw new AssertionException("no hay qué subir"));
        Assert.That(falta.Resultado, Is.EqualTo(ResultadoDeEnvio.Rechazada));
        Assert.That(falta.Detalle, Does.Contain(a));
    }

    [Test]
    [Description("K2-8 — El paquete del cuerpo del receptor: estados en camelCase, faltan, sin paquete y estado desconocido")]
    public void PaqueteDelCuerpo()
    {
        var leido = EnvioConFotos.PaqueteDe("""{"estado":"aceptada","paquete":{"estado":"cerradoSinAdjunto","faltan":["f1","f2"]}}""");
        Assert.That(leido!.Estado, Is.EqualTo(EstadoDelPaquete.CerradoSinAdjunto));
        Assert.That(leido.Faltan, Is.EqualTo(new[] { "f1", "f2" }));
        Assert.That(EnvioConFotos.PaqueteDe("""{"paquete":{"estado":"versionRetirada","faltan":[]}}""")!.Estado, Is.EqualTo(EstadoDelPaquete.VersionRetirada));
        Assert.That(EnvioConFotos.PaqueteDe("""{"estado":"aceptada"}"""), Is.Null, "sin paquete: lo de antes");
        Assert.That(EnvioConFotos.PaqueteDe("no es json"), Is.Null);
        Assert.That(EnvioConFotos.PaqueteDe("""{"paquete":{"estado":"otroNuevo"}}""")!.Estado, Is.EqualTo(EstadoDelPaquete.Incompleto),
            "un estado desconocido guarda los archivos y espera");
    }

    [Test]
    [Description("Respuesta 9 del PO — Lo enviado con paquete completo se guarda N días y después se borra; la limpieza de huérfanas no lo toca")]
    public async Task LosDiasDeLoEnviado()
    {
        var ahora = DateTimeOffset.UtcNow;
        await AdjuntarAsync(MuestrasJpeg.Sin);
        _almacen.MarcarCompleto(Clave, ahora.AddDays(-8));
        Directory.CreateDirectory(Path.Combine(_raiz, "envios", "clave-reciente"));
        _almacen.MarcarCompleto("clave-reciente", ahora.AddDays(-2));
        _almacen.MarcarCompleto("clave-sin-adjuntos", ahora.AddDays(-30));
        Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", "clave-sin-adjuntos")), Is.False, "sin adjuntos no se crea carpeta");

        Assert.That(_almacen.LimpiarEnvios([], ahora.AddMinutes(1)), Is.Zero, "las completas no son huérfanas");
        Assert.That(_almacen.LimpiarCompletos(ahora, 7), Is.EqualTo(1));
        Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", Clave)), Is.False, "la de hace 8 días se borró");
        Assert.That(Directory.Exists(Path.Combine(_raiz, "envios", "clave-reciente")), Is.True, "la de hace 2 días queda");
        Assert.That(_almacen.LimpiarCompletos(ahora, 1), Is.EqualTo(1), "con N = 1, también la de hace 2 días");
    }
}
