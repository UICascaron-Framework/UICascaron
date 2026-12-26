using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Update;
using UICascaron.Receptor;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// ADR-0004, K3 3 — Una respuesta de una versión retirada con valores válidos queda en revisión (VersionRetirada): fuera de
/// «completas», recibe sus adjuntos con «faltan» al día y la decide el administrador una sola vez. Sin levantar el servidor.
/// </summary>
[TestFixture]
public class VersionRetiradaTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly ReglaDelPaqueteCompleto Encendida = new(true, TimeSpan.FromHours(48));
    private readonly byte[] _a = [1, 2, 3, 4];
    private readonly byte[] _b = [5, 6, 7];
    // Los ids tienen la forma del cascarón (32 hex en minúscula); otro id se rechaza con 400 antes de mirar el paquete.
    private const string IdA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string IdB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private string _datos = null!;
    private AlmacenDeRespuestas _almacen = null!;

    [SetUp]
    public void SetUp()
    {
        _datos = Directory.CreateTempSubdirectory("fc-receptor-retirada-").FullName;
        _almacen = new AlmacenDeRespuestas(_datos);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_datos, recursive: true);

    private RespuestaRecibida Sembrar(bool conAdjuntos)
    {
        IReadOnlyList<AdjuntoDelManifiesto>? manifiesto = conAdjuntos
            ? [new(IdA, "audio/mp4", _a.Length, ReglaDelPaqueteCompleto.Huella(_a)), new(IdB, "audio/mp4", _b.Length, ReglaDelPaqueteCompleto.Huella(_b))]
            : null;
        var envio = new EnvioDeRespuesta("clave-r", "poc-formulario", 1, VersionSemantica.Parse("1.0.0"), Ahora,
            new Dictionary<string, JsonElement>(), null, manifiesto);
        var r = new RespuestaRecibida("clave-r", 1, EstadoDeRecepcion.VersionRetirada, "retirada", null, null, Ahora, null, 0, envio);
        _almacen.Con<bool>(rs => { rs[r.Clave] = r; return (true, true); });
        return r;
    }

    [Test]
    [Description("K3 3 — En revisión: estado versionRetirada y fuera de completas")]
    public void QuedaEnRevisionYNoCuenta()
    {
        var r = Sembrar(conAdjuntos: false);
        Assert.Multiple(() =>
        {
            Assert.That(Encendida.Contestar(r)!.Estado, Is.EqualTo(EstadoDelPaquete.VersionRetirada));
            Assert.That(ReglaDelPaqueteCompleto.Cuenta(r), Is.False);
        });
    }

    [Test]
    [Description("K3 3 — Sus adjuntos se reciben: faltan baja hasta vacío y sigue versionRetirada")]
    public void LosAdjuntosBajanFaltanYSigueEnRevision()
    {
        var r = Sembrar(conAdjuntos: true);
        Assert.That(Encendida.Contestar(r)!.Faltan, Is.EqualTo(new[] { IdA, IdB }));
        var fotos = new FotosRecibidas(_almacen, _datos, new RelojFijo(Ahora), Encendida);
        var primera = fotos.RecibirAdjunto("clave-r", IdA, null, "audio/mp4", _a);
        var segunda = fotos.RecibirAdjunto("clave-r", IdB, null, "audio/mp4", _b);
        Assert.Multiple(() =>
        {
            Assert.That(primera.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.VersionRetirada));
            Assert.That(primera.Paquete.Faltan, Is.EqualTo(new[] { IdB }));
            Assert.That(segunda.Paquete!.Estado, Is.EqualTo(EstadoDelPaquete.VersionRetirada));
            Assert.That(segunda.Paquete.Faltan, Is.Empty);
        });
    }

    [Test]
    [Description("K3 3 — aceptar → la regla de siempre (Completo sin adjuntos); una segunda decisión → 409")]
    public void AceptarLaPasaACompletoYNoSeDecideDosVeces()
    {
        var (status, _, decidida) = ReglaDelPaqueteCompleto.Decidir(Sembrar(false), "aceptar", "vale igual", "Adm", Ahora);
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(ReglaDelPaqueteCompleto.Estado(decidida!), Is.EqualTo(EstadoDelPaquete.Completo));
            Assert.That(decidida!.Decision!.Firma, Is.EqualTo("Adm"));
            Assert.That(ReglaDelPaqueteCompleto.Decidir(decidida, "rechazar", "otra", "Adm", Ahora).Status, Is.EqualTo(409));
        });
    }

    [Test]
    [Description("K3 3 — aceptar con adjuntos que faltan → Incompleto; rechazar → carta muerta; sin firma → 400")]
    public void AceptarIncompletoRechazarYFirma()
    {
        var r = Sembrar(conAdjuntos: true);
        Assert.Multiple(() =>
        {
            Assert.That(ReglaDelPaqueteCompleto.Estado(ReglaDelPaqueteCompleto.Decidir(r, "aceptar", "m", "f", Ahora).Decidida!), Is.EqualTo(EstadoDelPaquete.Incompleto));
            Assert.That(ReglaDelPaqueteCompleto.Estado(ReglaDelPaqueteCompleto.Decidir(r, "rechazar", "m", "f", Ahora).Decidida!), Is.EqualTo(EstadoDelPaquete.CartaMuerta));
            Assert.That(ReglaDelPaqueteCompleto.Decidir(r, "aceptar", "m", " ", Ahora).Status, Is.EqualTo(400));
        });
    }

    private sealed class RelojFijo(DateTimeOffset ahora) : IReloj
    {
        public DateTimeOffset Ahora { get; } = ahora;
    }
}
