using UICascaron.Core.Fotos;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>
/// camera.pending — La captura que queda interrumpida si el sistema cierra la app con la cámara abierta: su marca, la
/// máquina de estados, el desenlace según el archivo; el tope de fotos de un campo; y las fotos que nombra un borrador,
/// que la limpieza del arranque conserva.
/// </summary>
[TestFixture]
public class CapturaPendienteTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    [Test]
    [Description("La marca va y vuelve por JSON con el id, la fecha y los parámetros de aquel camera.capture")]
    public void LaMarcaVaYVuelve()
    {
        var marca = CapturaPendiente.Nueva(new ParametrosDeCaptura(1200, 70), Ahora);
        var leida = CapturaPendiente.DesdeJson(marca.ComoJson());
        Assert.Multiple(() =>
        {
            Assert.That(IdDeFoto.EsValido(marca.Id), Is.True);
            Assert.That(leida, Is.EqualTo(marca));
            Assert.That(leida!.Parametros, Is.EqualTo(new ParametrosDeCaptura(1200, 70)));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("{no es json")]
    [TestCase("{\"id\":\"../../base\",\"pedida\":\"2026-12-20T10:00:00Z\",\"maxLado\":1600,\"calidad\":80}")]
    [Description("Sin marca, borrada (vacía), ilegible o con un id que saldría de su carpeta: no hay captura pendiente")]
    public void SinMarcaValidaNoHayPendiente(string? json) =>
        Assert.That(CapturaPendiente.DesdeJson(json), Is.Null);

    [Test]
    [Description("Recuperada sólo con el archivo presente, no vacío y JPEG completo; si no, perdida")]
    public void ElDesenlaceDependeDelArchivo()
    {
        var completo = MuestrasJpeg.Sin;
        Assert.Multiple(() =>
        {
            Assert.That(CapturaPendiente.Desenlace(completo, existe: true), Is.EqualTo(EstadoDeCaptura.Recuperada), "presente");
            Assert.That(CapturaPendiente.Desenlace([], existe: true), Is.EqualTo(EstadoDeCaptura.Perdida), "vacío");
            Assert.That(CapturaPendiente.Desenlace([], existe: false), Is.EqualTo(EstadoDeCaptura.Perdida), "ausente");
            Assert.That(CapturaPendiente.Desenlace(completo.AsSpan(0, completo.Length / 2), existe: true), Is.EqualTo(EstadoDeCaptura.Perdida), "cortado");
            Assert.That(CapturaPendiente.Desenlace("no es una foto"u8, existe: true), Is.EqualTo(EstadoDeCaptura.Perdida), "otra cosa");
        });
    }

    [TestCase(EstadoDeCaptura.Pedida, EstadoDeCaptura.Recuperada)]
    [TestCase(EstadoDeCaptura.Pedida, EstadoDeCaptura.Perdida)]
    [TestCase(EstadoDeCaptura.Recuperada, EstadoDeCaptura.Entregada)]
    [TestCase(EstadoDeCaptura.Perdida, EstadoDeCaptura.Entregada)]
    [Description("Pedida → recuperada o perdida → entregada")]
    public void PasosValidos(EstadoDeCaptura desde, EstadoDeCaptura hacia) =>
        Assert.That(CapturaPendiente.Siguiente(desde, hacia), Is.EqualTo(hacia));

    [TestCase(EstadoDeCaptura.Pedida, EstadoDeCaptura.Entregada)]
    [TestCase(EstadoDeCaptura.Entregada, EstadoDeCaptura.Recuperada)]
    [TestCase(EstadoDeCaptura.Recuperada, EstadoDeCaptura.Perdida)]
    [TestCase(EstadoDeCaptura.Entregada, EstadoDeCaptura.Entregada)]
    [Description("Entregada no se vuelve a entregar, y no se salta ni se vuelve atrás")]
    public void PasosInvalidos(EstadoDeCaptura desde, EstadoDeCaptura hacia) =>
        Assert.Throws<InvalidOperationException>(() => CapturaPendiente.Siguiente(desde, hacia));

    [Test]
    [Description("El tope: se agrega hasta el máximo; fuera de 1..20 es un error del contenido; el motivo nombra el tope")]
    public void ElTopeDeFotos()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TopeDeFotos.PuedeAgregar(0, 3), Is.True);
            Assert.That(TopeDeFotos.PuedeAgregar(2, 3), Is.True);
            Assert.That(TopeDeFotos.PuedeAgregar(3, 3), Is.False);
            Assert.That(TopeDeFotos.PuedeAgregar(0, 1), Is.True);
            Assert.That(TopeDeFotos.PuedeAgregar(1, 1), Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(() => TopeDeFotos.Validar(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => TopeDeFotos.Validar(TopeDeFotos.MaximoPermitido + 1));
            Assert.That(TopeDeFotos.Motivo(3), Does.Contain("3 fotos"));
            Assert.That(TopeDeFotos.Motivo(1), Does.Contain("una sola foto"));
        });
    }

    [Test]
    [Description("Un borrador con más fotos que el tope conserva las primeras y devuelve las que sobran, en orden")]
    public void RecortarAlTope()
    {
        var fotos = new List<string> { "a", "b", "c", "d", "e" };
        var sobran = TopeDeFotos.Recortar(fotos, 3);
        Assert.Multiple(() =>
        {
            Assert.That(fotos, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(sobran, Is.EqualTo(new[] { "d", "e" }));
            Assert.That(TopeDeFotos.Recortar(fotos, 3), Is.Empty);
        });
    }

    [Test]
    [Description("Las fotos que nombra un borrador: los valores con forma de id, en cualquier nivel, sin repetir")]
    public void FotosNombradasEnUnDocumento()
    {
        var a = IdDeFoto.Nuevo();
        var b = IdDeFoto.Nuevo();
        var json = $$"""{"paso":3,"valores":{"nombre":"Ana"},"fotos":[{"id":"{{a}}","miniatura":"data:x"},{"id":"{{b}}"}],"otra":"{{a}}","corto":"abc"}""";
        Assert.Multiple(() =>
        {
            Assert.That(FotosNombradas.En(json), Is.EqualTo(new[] { a, b }));
            Assert.That(FotosNombradas.En("{roto"), Is.Empty);
        });
    }

    [Test]
    [Description("El mapa documento → fotos: put reemplaza, sin fotos (o delete) sale del mapa; Todas junta las de todos")]
    public void MapaDeFotosNombradas()
    {
        var (a, b, c) = (IdDeFoto.Nuevo(), IdDeFoto.Nuevo(), IdDeFoto.Nuevo());
        var mapa = FotosNombradas.Actualizar(null, "encuestas/1", [a, b]);
        mapa = FotosNombradas.Actualizar(mapa, "encuestas/2", [c]);
        Assert.That(FotosNombradas.Todas(mapa), Is.EquivalentTo(new[] { a, b, c }));
        mapa = FotosNombradas.Actualizar(mapa, "encuestas/1", [b]);
        Assert.That(FotosNombradas.Todas(mapa), Is.EquivalentTo(new[] { b, c }));
        mapa = FotosNombradas.Actualizar(mapa, "encuestas/2", []);
        Assert.Multiple(() =>
        {
            Assert.That(FotosNombradas.Todas(mapa), Is.EquivalentTo(new[] { b }));
            Assert.That(mapa, Does.Not.Contain("encuestas/2"));
            Assert.That(FotosNombradas.Todas("no es json"), Is.Empty);
        });
    }

    [Test]
    [Description("La limpieza del arranque conserva las sueltas que nombra un borrador y borra las demás de antes")]
    public async Task LimpiarConservaLasNombradas()
    {
        var raiz = Directory.CreateTempSubdirectory("fc-pendiente-").FullName;
        try
        {
            var almacen = new AlmacenDeFotos(raiz);
            var (nombrada, huerfana) = (IdDeFoto.Nuevo(), IdDeFoto.Nuevo());
            await almacen.GuardarSueltaAsync(nombrada, MuestrasJpeg.Sin);
            await almacen.GuardarSueltaAsync(huerfana, MuestrasJpeg.Sin);
            var mapa = FotosNombradas.Actualizar(null, FotosNombradas.Documento("encuestas-en-curso", "poc"), [nombrada]);
            var borradas = almacen.LimpiarSueltas(DateTimeOffset.UtcNow.AddMinutes(1), FotosNombradas.Todas(mapa));
            Assert.Multiple(() =>
            {
                Assert.That(borradas, Is.EqualTo(1));
                Assert.That(almacen.ExisteSuelta(nombrada), Is.True);
                Assert.That(almacen.ExisteSuelta(huerfana), Is.False);
            });
        }
        finally
        {
            Directory.Delete(raiz, recursive: true);
        }
    }
}
