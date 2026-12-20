using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Fotos;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>camera.capture 1.0.0 — El JPEG sin ubicación, los parámetros, la miniatura, el permiso y la entrada del catálogo.</summary>
[TestFixture]
public class JpegYCapturaTests
{
    [Test]
    [Description("Dimensiones del SOF, en base y en progresivo (Pillow dice 40x30)")]
    public void LeeLasDimensiones()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Jpeg.LeerDimensiones(MuestrasJpeg.Con), Is.EqualTo((40, 30)));
            Assert.That(Jpeg.LeerDimensiones(MuestrasJpeg.ProgresivoCon), Is.EqualTo((40, 30)));
            Assert.That(Jpeg.LeerDimensiones("no es un jpeg"u8), Is.Null);
            Assert.That(Jpeg.EsJpeg(MuestrasJpeg.Sin), Is.True);
        });
    }

    [Test]
    [Description("Detecta la ubicación: Exif con el IFD de GPS sí; Exif sin GPS o sin Exif, no")]
    public void DetectaLaUbicacion()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Jpeg.TieneUbicacion(MuestrasJpeg.Con), Is.True);
            Assert.That(Jpeg.TieneUbicacion(MuestrasJpeg.ProgresivoCon), Is.True);
            Assert.That(Jpeg.TieneUbicacion(MuestrasJpeg.ExifSinGps), Is.False);
            Assert.That(Jpeg.TieneExif(MuestrasJpeg.ExifSinGps), Is.True);
            Assert.That(Jpeg.TieneUbicacion(MuestrasJpeg.Sin), Is.False);
            // Una imagen secundaria pegada después del fin de imagen (como hace MPF) también cuenta.
            Assert.That(Jpeg.TieneUbicacion([.. MuestrasJpeg.Sin, .. MuestrasJpeg.Con]), Is.True);
        });
    }

    [Test]
    [Description("Quitar los metadatos da, byte a byte, la misma imagen que Pillow guardó sin ellos (no recomprime)")]
    public void QuitarMetadatosDaLaImagenSinMetadatos()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Jpeg.QuitarMetadatos(MuestrasJpeg.Con), Is.EqualTo(MuestrasJpeg.Sin));
            Assert.That(Jpeg.QuitarMetadatos(MuestrasJpeg.ProgresivoCon), Is.EqualTo(MuestrasJpeg.ProgresivoSin));
            Assert.That(Jpeg.QuitarMetadatos(MuestrasJpeg.Sin), Is.EqualTo(MuestrasJpeg.Sin), "sin metadatos no cambia nada");
            // Lo que viene después del fin de imagen se va (ahí van las imágenes secundarias, con su propio Exif).
            Assert.That(Jpeg.QuitarMetadatos([.. MuestrasJpeg.Con, .. MuestrasJpeg.Con]), Is.EqualTo(MuestrasJpeg.Sin));
            Assert.That(Jpeg.TieneUbicacion(Jpeg.QuitarMetadatos(MuestrasJpeg.Con)), Is.False);
            Assert.That(Jpeg.TieneExif(Jpeg.QuitarMetadatos(MuestrasJpeg.ExifSinGps)), Is.False);
        });
    }

    [Test]
    [Description("Lo que no puede limpiar no lo devuelve: un JPEG cortado o algo que no es JPEG")]
    public void NoLimpiaLoQueNoEntiende()
    {
        var cortado = MuestrasJpeg.Con[..(MuestrasJpeg.Con.Length / 2)];
        Assert.Multiple(() =>
        {
            Assert.That(() => Jpeg.QuitarMetadatos(cortado), Throws.ArgumentException);
            Assert.That(() => Jpeg.QuitarMetadatos([1, 2, 3, 4, 5]), Throws.ArgumentException);
        });
    }

    [Test]
    [Description("Revisión: una cola de «FF D8 FF D9» repetida no agota la pila; un IFD0 enorme no desborda; un corte sucio se ve")]
    public void EntradasHostiles()
    {
        var cola = new byte[4 * 200_000];
        for (var i = 0; i < cola.Length; i += 4) { cola[i] = 0xFF; cola[i + 1] = 0xD8; cola[i + 2] = 0xFF; cola[i + 3] = 0xD9; }
        byte[] conCola = [.. MuestrasJpeg.Sin, .. cola];
        byte[] soloGps = [0xFF, 0xD8, .. MuestrasJpeg.App1Exif(), 0xFF, 0xD9];
        byte[] ifdEnorme = [0xFF, 0xD8, .. MuestrasJpeg.App1Exif(ifd0: 0xFFFFFFFE), 0xFF, 0xD9];
        // Un byte basura donde iba un marcador, y detrás un Exif con GPS: el recorrido corta sucio.
        var basura = MuestrasJpeg.ConBasuraAntesDelSos();
        Assert.Multiple(() =>
        {
            Assert.That(Jpeg.TieneUbicacion(conCola), Is.False);
            Assert.That(Jpeg.EstaCompleto(conCola), Is.False, "algo después del fin de imagen");
            Assert.That(Jpeg.TieneUbicacion(soloGps), Is.True, "el Exif armado a mano sí tiene GPS");
            Assert.That(Jpeg.TieneUbicacion(ifdEnorme), Is.False);
            Assert.That(Jpeg.LeerDimensiones(basura), Is.EqualTo((40, 30)), "el tamaño se lee igual");
            Assert.That(Jpeg.TieneUbicacion(basura), Is.False, "el Exif escondido no se ve...");
            Assert.That(Jpeg.EstaCompleto(basura), Is.False, "...por eso el corte sucio se informa");
            Assert.That(() => Jpeg.QuitarMetadatos(basura), Throws.ArgumentException);
            Assert.That(Jpeg.EstaCompleto(MuestrasJpeg.Sin), Is.True);
            Assert.That(Jpeg.EstaCompleto(Jpeg.QuitarMetadatos(conCola)), Is.True, "limpiar corta en el fin de imagen");
            Assert.That(Jpeg.EstaCompleto(Jpeg.QuitarMetadatos(MuestrasJpeg.Con)), Is.True);
        });
    }

    private static JsonElement Json(string texto) => JsonDocument.Parse(texto).RootElement.Clone();

    [Test]
    [Description("{maxLado?: int = 1600, calidad?: int = 80}; fuera de rango o no entero, ArgumentException (-32602)")]
    public void LosParametros()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ParametrosDeCaptura.Leer(Json("{}")), Is.EqualTo(new ParametrosDeCaptura(1600, 80)));
            Assert.That(ParametrosDeCaptura.Leer(default), Is.EqualTo(ParametrosDeCaptura.PorDefecto));
            Assert.That(ParametrosDeCaptura.Leer(Json("""{"maxLado": 800, "calidad": null}""")), Is.EqualTo(new ParametrosDeCaptura(800, 80)));
            Assert.That(() => ParametrosDeCaptura.Leer(Json("""{"maxLado": 100}""")), Throws.ArgumentException);
            Assert.That(() => ParametrosDeCaptura.Leer(Json("""{"maxLado": 5000}""")), Throws.ArgumentException);
            Assert.That(() => ParametrosDeCaptura.Leer(Json("""{"calidad": 99}""")), Throws.ArgumentException);
            Assert.That(() => ParametrosDeCaptura.Leer(Json("""{"calidad": "80"}""")), Throws.ArgumentException);
            Assert.That(() => ParametrosDeCaptura.Leer(Json("""{"calidad": 80.5}""")), Throws.ArgumentException);
        });
    }

    [Test]
    [Description("El id de la foto es también su nombre de archivo: 32 hex en minúscula, nada que salga de la carpeta")]
    public void ElIdDeLaFoto()
    {
        var (uno, otro) = (IdDeFoto.Nuevo(), IdDeFoto.Nuevo());
        Assert.Multiple(() =>
        {
            Assert.That(IdDeFoto.EsValido(uno), Is.True);
            Assert.That(uno, Is.Not.EqualTo(otro));
            Assert.That(IdDeFoto.EsValido("../../cascaron.db"), Is.False);
            Assert.That(IdDeFoto.EsValido(new string('A', 32)), Is.False, "mayúsculas no");
            Assert.That(IdDeFoto.EsValido(new string('a', 31)), Is.False);
            Assert.That(IdDeFoto.EsValido(null), Is.False);
            Assert.That(() => IdDeFoto.Validar("x/y"), Throws.ArgumentException);
        });
    }

    [Test]
    [Description("Encajar en un lado sin deformar ni agrandar")]
    public void Encajar()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Escala.Encajar(4000, 3000, 1600), Is.EqualTo((1600, 1200)));
            Assert.That(Escala.Encajar(3000, 4000, 1600), Is.EqualTo((1200, 1600)));
            Assert.That(Escala.Encajar(1000, 800, 1600), Is.EqualTo((1000, 800)));
            Assert.That(Escala.Encajar(4000, 1, 256), Is.EqualTo((256, 1)));
        });
    }

    [Test]
    [Description("Miniatura: data URL JPEG y 32 KB como mucho (el data URL entero)")]
    public void LaMiniatura()
    {
        var url = ReglaDeMiniatura.DataUrl(MuestrasJpeg.Sin);
        Assert.Multiple(() =>
        {
            Assert.That(url, Does.StartWith("data:image/jpeg;base64,"));
            Assert.That(Convert.FromBase64String(url[ReglaDeMiniatura.Prefijo.Length..]), Is.EqualTo(MuestrasJpeg.Sin));
            Assert.That(ReglaDeMiniatura.Cabe(new string('x', 32 * 1024)), Is.True);
            Assert.That(ReglaDeMiniatura.Cabe(new string('x', 32 * 1024 + 1)), Is.False);
            Assert.That(ReglaDeMiniatura.LadoMaximo, Is.EqualTo(256));
        });
    }

    [Test]
    [Description("Cancelar responde {foto: null}: el null se escribe aunque el contrato omita los null")]
    public void CancelarEscribeFotoNull()
    {
        var foto = new FotoCapturada(IdDeFoto.Nuevo(), FotoCapturada.TipoJpeg, 1600, 1200, 123456, "data:image/jpeg;base64,AA==");
        var con = JsonDocument.Parse(JsonDelContrato.Escribir(new RespuestaDeCaptura(foto))).RootElement.GetProperty("foto");
        Assert.Multiple(() =>
        {
            Assert.That(JsonDelContrato.Escribir(new RespuestaDeCaptura(null)).Replace(" ", "").Replace("\n", ""), Is.EqualTo("""{"foto":null}"""));
            Assert.That(con.GetProperty("tipo").GetString(), Is.EqualTo("image/jpeg"));
            Assert.That(con.GetProperty("ancho").GetInt32(), Is.EqualTo(1600));
            Assert.That(con.GetProperty("bytes").GetInt64(), Is.EqualTo(123456));
            Assert.That(con.GetProperty("miniatura").GetString(), Does.StartWith("data:image/jpeg"));
        });
    }

    [Test]
    [Description("Permiso: concedido, negado (se puede volver a pedir) y negado para siempre (a Ajustes), los dos con -32003")]
    public void ElPermiso()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PermisoDeCamara.TrasPedirlo(true, false), Is.EqualTo(ResultadoDelPermiso.Concedido));
            Assert.That(PermisoDeCamara.TrasPedirlo(false, true), Is.EqualTo(ResultadoDelPermiso.Negado));
            Assert.That(PermisoDeCamara.TrasPedirlo(false, false), Is.EqualTo(ResultadoDelPermiso.NegadoParaSiempre));
            var negado = PermisoDeCamara.Error(ResultadoDelPermiso.Negado);
            var siempre = PermisoDeCamara.Error(ResultadoDelPermiso.NegadoParaSiempre);
            Assert.That(negado.Codigo, Is.EqualTo(CodigosDeError.PermisoDenegado).And.EqualTo(-32003));
            Assert.That(siempre.Codigo, Is.EqualTo(-32003));
            Assert.That(siempre.Message, Does.Contain("Ajustes"));
            Assert.That(negado.Message, Does.Not.Contain("Ajustes"));
            Assert.That(PermisoDeCamara.SinCamara().Codigo, Is.EqualTo(CodigosDeError.CapacidadNoDisponible));
            var almacenamiento = PermisoDeCamara.Error(ResultadoDelPermiso.NegadoParaSiempre, almacenamiento: true);
            Assert.That(almacenamiento.Codigo, Is.EqualTo(-32003));
            Assert.That(almacenamiento.Message, Does.Contain("guardar archivos").And.Contain("Ajustes"));
            Assert.That(PermisoDeCamara.Error(ResultadoDelPermiso.Negado, almacenamiento: true).Message, Does.Not.Contain("cámara"));
            Assert.That(() => PermisoDeCamara.Error(ResultadoDelPermiso.Concedido), Throws.TypeOf<ArgumentOutOfRangeException>());
        });
    }

    [Test]
    [Description("Catálogo: camera.capture 1.0.0 con CAMERA, IMAGE_CAPTURE y NSCameraUsageDescription; tres métodos que la usan (camera.pending desde el puente 2.4)")]
    public void LaEntradaDelCatalogo()
    {
        var entrada = CatalogoDeCapacidades.Buscar("camera.capture");
        Assert.That(entrada, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(entrada!.Version.ToString(), Is.EqualTo("1.0.0"));
            Assert.That(entrada.PermisosAndroid, Does.Contain("android.permission.CAMERA"));
            Assert.That(entrada.ConsultasAndroidDeclaradas, Is.EqualTo(new[] { "android.media.action.IMAGE_CAPTURE" }));
            Assert.That(entrada.ClavesDeUsoIos, Is.EqualTo(new[] { "NSCameraUsageDescription" }));
            Assert.That(TablaDeMetodos.Metodos.Where(m => m.Capacidad == "camera.capture").Select(m => m.Nombre),
                Is.EquivalentTo(new[] { "camera.capture", "camera.discard", "camera.pending" }));
            Assert.That(TablaDeMetodos.Buscar("camera.capture")!.Parametros.All(p => p.Opcional), Is.True);
            Assert.That(TablaDeMetodos.Buscar("camera.capture")!.Respuesta.Single().Opcional, Is.True);
            Assert.That(ContratoDelPuente.Version.CompareTo(VersionSemantica.Parse("2.2.0")), Is.GreaterThanOrEqualTo(0),
                "camera.capture llegó con el puente 2.2.0");
        });
    }
}
