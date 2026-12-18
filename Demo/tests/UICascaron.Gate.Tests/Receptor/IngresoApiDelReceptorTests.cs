using UICascaron.Core.Update;
using UICascaron.Receptor.IngresoApi;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// ADR-0002, pieza B — El receptor didáctico como API del producto, sin levantar el servidor: las cuentas (hash, sin
/// clave en claro) y las sesiones (vencimientos, rotación con detección de reuso, cierre y freno de intentos). La capa
/// HTTP (IngresoApiDelReceptor.cs) sólo traduce estos resultados a 200/401/429/204 y no se prueba acá.
/// </summary>
[TestFixture]
public class IngresoApiDelReceptorTests
{
    // Pocas iteraciones para que la prueba sea rápida; el formato las guarda, así que la verificación es la misma.
    private const int Iteraciones = 1_000;

    private sealed class Reloj : IReloj
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    }

    private Reloj _reloj = null!;
    private SesionesDelReceptor _sesiones = null!;

    [SetUp]
    public void SetUp()
    {
        _reloj = new Reloj();
        var cuentas = new CuentasDelReceptor(
            [new CuentaDeDemo("Encuestadora", "u-1", "Encuestadora", CuentasDelReceptor.Hashear("clave-buena", Iteraciones))], Iteraciones);
        _sesiones = new SesionesDelReceptor(cuentas, _reloj);
    }

    private SesionEmitida Ingresar()
    {
        var (resultado, sesion, _) = _sesiones.Ingresar("encuestadora", "clave-buena");
        Assert.That(resultado, Is.EqualTo(ResultadoDelIngreso.Aceptado));
        return sesion!;
    }

    [Test]
    [Description("El hash no contiene la clave, lleva sal propia y se verifica en tiempo constante")]
    public void ElHashNoGuardaLaClaveYLlevaSal()
    {
        var a = CuentasDelReceptor.Hashear("clave-buena", Iteraciones);
        var b = CuentasDelReceptor.Hashear("clave-buena", Iteraciones);
        Assert.Multiple(() =>
        {
            Assert.That(a, Does.StartWith("pbkdf2-sha256$1000$").And.Not.Contain("clave-buena"));
            Assert.That(a, Is.Not.EqualTo(b), "misma clave, sal distinta");
            Assert.That(CuentasDelReceptor.CoincideLaClave("clave-buena", a, Iteraciones), Is.True);
            Assert.That(CuentasDelReceptor.CoincideLaClave("clave-mala", a, Iteraciones), Is.False);
            Assert.That(CuentasDelReceptor.CoincideLaClave("clave-buena", "clave-buena", Iteraciones), Is.False, "un valor sin formato no coincide nunca");
            // Un hash editado a mano: con menos iteraciones que el piso, o sin hash, no coincide nunca.
            Assert.That(CuentasDelReceptor.CoincideLaClave("clave-buena", a), Is.False, "1 000 iteraciones no llegan al piso de 100 000");
            var partes = a.Split('$');
            Assert.That(CuentasDelReceptor.CoincideLaClave("cualquiera", $"{partes[0]}${partes[1]}${partes[2]}$", Iteraciones), Is.False, "un hash vacío no acepta cualquier clave");
            Assert.That(CuentasDelReceptor.Hashear("x").Split('$')[1], Is.EqualTo("600000"), "por defecto, 600 000 iteraciones (OWASP)");
        });
    }

    [Test]
    [Description("cuenta-nueva: el archivo guarda el hash, la clave sale una vez, y renovarla conserva el id")]
    public void CrearCuentaGuardaSoloElHashYConservaElId()
    {
        var archivo = Path.Combine(Directory.CreateTempSubdirectory("fc-cuentas-").FullName, "cuentas.json");
        try
        {
            var (primera, clave) = CuentasDelReceptor.CrearCuenta(archivo, "Supervisora", "Supervisora", Iteraciones);
            var (segunda, otraClave) = CuentasDelReceptor.CrearCuenta(archivo, "supervisora", null, Iteraciones);
            var texto = File.ReadAllText(archivo);
            if (!OperatingSystem.IsWindows())
                Assert.That(File.GetUnixFileMode(archivo), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite), "cuentas.json queda 600");
            var cuentas = new CuentasDelReceptor(CuentasDelReceptor.LeerCuentas(archivo), Iteraciones);
            Assert.Multiple(() =>
            {
                Assert.That(texto, Does.Not.Contain(clave).And.Not.Contain(otraClave));
                Assert.That(clave, Has.Length.EqualTo(16));
                Assert.That(otraClave, Is.Not.EqualTo(clave));
                Assert.That(segunda.Id, Is.EqualTo(primera.Id).And.StartWith("u-"));
                Assert.That(cuentas.Cantidad, Is.EqualTo(1));
                Assert.That(cuentas.Verificar("SUPERVISORA", otraClave)?.Id, Is.EqualTo(primera.Id));
                Assert.That(cuentas.Verificar("supervisora", clave), Is.Null, "la clave anterior ya no vale");
            });
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(archivo)!, recursive: true);
        }
    }

    [Test]
    [Description("cuenta-nueva --clave: usa la clave elegida (cuentas de prueba en desarrollo), guarda sólo su hash y conserva el id")]
    public void CrearCuentaConClaveElegidaUsaEsaClave()
    {
        var archivo = Path.Combine(Directory.CreateTempSubdirectory("fc-cuentas-").FullName, "cuentas.json");
        try
        {
            var (generada, claveGenerada) = CuentasDelReceptor.CrearCuenta(archivo, "Prueba", "Prueba", Iteraciones);
            var (elegida, clave) = CuentasDelReceptor.CrearCuenta(archivo, "prueba", null, Iteraciones, claveElegida: "1234");
            var texto = File.ReadAllText(archivo);
            var cuentas = new CuentasDelReceptor(CuentasDelReceptor.LeerCuentas(archivo), Iteraciones);
            Assert.Multiple(() =>
            {
                Assert.That(clave, Is.EqualTo("1234"));
                Assert.That(texto, Does.Not.Contain("\"1234\""), "el archivo guarda el hash, no la clave");
                Assert.That(elegida.Id, Is.EqualTo(generada.Id));
                Assert.That(cuentas.Verificar("Prueba", "1234")?.Id, Is.EqualTo(generada.Id));
                Assert.That(cuentas.Verificar("prueba", claveGenerada), Is.Null, "la clave generada antes ya no vale");
                Assert.That(cuentas.Verificar("prueba", "12345"), Is.Null);
                Assert.Throws<ArgumentException>(() => CuentasDelReceptor.CrearCuenta(archivo, "otra", null, Iteraciones, claveElegida: ""));
            });
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(archivo)!, recursive: true);
        }
    }

    [Test]
    [Description("Ingreso: tokens opacos distintos, acceso 5 min, renovación 8 h, identidad estable; el acceso valida")]
    public void ElIngresoEmiteTokensYElAccesoValida()
    {
        var s = Ingresar();
        Assert.Multiple(() =>
        {
            Assert.That(s.AccessToken, Is.Not.EqualTo(s.Renovacion));
            Assert.That(s.AccessToken, Has.Length.GreaterThanOrEqualTo(43), "32 bytes en base64url");
            Assert.That(s.ExpiraEn, Is.EqualTo(300));
            Assert.That(s.RenovacionExpiraEn, Is.EqualTo(8 * 3600));
            Assert.That(s.UsuarioId, Is.EqualTo("u-1"));
            Assert.That(_sesiones.Validar(s.AccessToken), Is.EqualTo(new IdentidadDelToken("u-1", "Encuestadora")));
            Assert.That(_sesiones.Validar(s.Renovacion), Is.Null, "la renovación no sirve como token de datos");
            Assert.That(s.ToString(), Does.Not.Contain(s.AccessToken).And.Not.Contain(s.Renovacion));
        });
    }

    [Test]
    public void ElAccesoVenceALosCincoMinutos()
    {
        var s = Ingresar();
        _reloj.Ahora += TimeSpan.FromMinutes(5);
        Assert.That(_sesiones.Validar(s.AccessToken), Is.Null);
    }

    [TestCase("encuestadora", "clave-mala")]
    [TestCase("nadie", "clave-buena")]
    [TestCase("", "clave-buena")]
    [TestCase("encuestadora", "")]
    [Description("Usuario o clave mal: el mismo resultado, sin decir cuál")]
    public void CredencialesMalasDanElMismoRechazo(string usuario, string clave) =>
        Assert.That(_sesiones.Ingresar(usuario, clave).Resultado, Is.EqualTo(ResultadoDelIngreso.Credenciales));

    [Test]
    [Description("Freno: a la quinta clave mal seguida, 30 s de 429 (aun con la clave buena); después vuelve a dejar")]
    public void CincoClavesMalasFrenanTreintaSegundos()
    {
        for (var i = 1; i < SesionesDelReceptor.IntentosPermitidos; i++)
            Assert.That(_sesiones.Ingresar("encuestadora", "mala").Resultado, Is.EqualTo(ResultadoDelIngreso.Credenciales), $"intento {i}");
        var (quinto, _, espera) = _sesiones.Ingresar("encuestadora", "mala");
        Assert.Multiple(() =>
        {
            Assert.That(quinto, Is.EqualTo(ResultadoDelIngreso.Frenado));
            Assert.That(espera, Is.EqualTo(TimeSpan.FromSeconds(30)));
        });

        _reloj.Ahora += TimeSpan.FromSeconds(10);
        var (conLaBuena, _, resta) = _sesiones.Ingresar("encuestadora", "clave-buena");
        Assert.Multiple(() =>
        {
            Assert.That(conLaBuena, Is.EqualTo(ResultadoDelIngreso.Frenado), "frenado no mira la clave");
            Assert.That(resta, Is.EqualTo(TimeSpan.FromSeconds(20)));
        });

        _reloj.Ahora += TimeSpan.FromSeconds(20);
        Assert.That(_sesiones.Ingresar("encuestadora", "clave-buena").Resultado, Is.EqualTo(ResultadoDelIngreso.Aceptado));
    }

    [Test]
    [Description("Rotación (RFC 9700 §4.14.2): la renovación nueva vale, la vieja no, y el acceso viejo deja de valer")]
    public void LaRenovacionRotaYLaViejaNoVale()
    {
        var primera = Ingresar();
        _reloj.Ahora += TimeSpan.FromMinutes(4);

        var segunda = _sesiones.Renovar(primera.Renovacion);

        Assert.That(segunda, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(segunda!.Renovacion, Is.Not.EqualTo(primera.Renovacion));
            Assert.That(segunda.UsuarioId, Is.EqualTo("u-1"));
            Assert.That(segunda.RenovacionExpiraEn, Is.EqualTo(8 * 3600 - 4 * 60), "la renovación no se extiende al rotar");
            Assert.That(_sesiones.Validar(primera.AccessToken), Is.Null);
            Assert.That(_sesiones.Validar(segunda.AccessToken), Is.Not.Null);
        });
    }

    [Test]
    [Description("Reuso de una renovación rotada: se revoca toda la sesión, también la renovación vigente")]
    public void ElReusoDeUnaRenovacionViejaRevocaLaSesion()
    {
        var primera = Ingresar();
        var segunda = _sesiones.Renovar(primera.Renovacion)!;
        _reloj.Ahora += SesionesDelReceptor.GraciaDeLaRenovacion + TimeSpan.FromSeconds(1);   // fuera de la ventana de la respuesta perdida

        Assert.Multiple(() =>
        {
            Assert.That(_sesiones.Renovar(primera.Renovacion), Is.Null, "la vieja no vale");
            Assert.That(_sesiones.Renovar(segunda.Renovacion), Is.Null, "y la vigente quedó revocada");
            Assert.That(_sesiones.Validar(segunda.AccessToken), Is.Null);
        });
    }

    [Test]
    public void LaRenovacionVenceALasOchoHoras()
    {
        var s = Ingresar();
        _reloj.Ahora += TimeSpan.FromHours(8);
        Assert.That(_sesiones.Renovar(s.Renovacion), Is.Null);
    }

    [Test]
    [Description("Cierre: revoca el acceso y la renovación; cerrar dos veces o con basura no rompe nada")]
    public void ElCierreRevocaAccesoYRenovacion()
    {
        var s = Ingresar();
        _sesiones.Cerrar(s.Renovacion);
        _sesiones.Cerrar(s.Renovacion);
        _sesiones.Cerrar("basura");
        Assert.Multiple(() =>
        {
            Assert.That(_sesiones.Validar(s.AccessToken), Is.Null);
            Assert.That(_sesiones.Renovar(s.Renovacion), Is.Null);
        });
    }

    [Test]
    [Description("Con pedidos en paralelo el freno salta igual: el intento se anota antes del PBKDF2")]
    public async Task ElFrenoSaltaConPedidosEnParalelo()
    {
        var resultados = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => _sesiones.Ingresar("encuestadora", "mala").Resultado)));
        Assert.That(resultados.Count(r => r == ResultadoDelIngreso.Frenado), Is.GreaterThanOrEqualTo(12 - SesionesDelReceptor.IntentosPermitidos + 1));
    }

    [Test]
    [Description("Respuesta de renovación perdida: el reintento con la vieja, reciente y sin usar el sucesor, recibe el mismo par")]
    public void LaRenovacionPerdidaDevuelveElMismoSucesor()
    {
        var primera = Ingresar();
        var sucesor = _sesiones.Renovar(primera.Renovacion)!;
        _reloj.Ahora += TimeSpan.FromSeconds(10);

        var reintento = _sesiones.Renovar(primera.Renovacion);

        Assert.Multiple(() =>
        {
            Assert.That(reintento?.Renovacion, Is.EqualTo(sucesor.Renovacion));
            Assert.That(_sesiones.Validar(sucesor.AccessToken), Is.Not.Null, "no se revocó");
        });
        // Usado el sucesor, la vieja vuelve a ser reuso y revoca todo.
        Assert.That(_sesiones.Renovar(primera.Renovacion), Is.Null);
        Assert.That(_sesiones.Validar(sucesor.AccessToken), Is.Null);
    }
}
