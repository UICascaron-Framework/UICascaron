using UICascaron.Core.Auth;
using UICascaron.Core.Update;
using UICascaron.Receptor.IngresoApi;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// La primera entrada con código de alta en el receptor didáctico (el PO, 20/12/2026): alta-nueva y el canje, el reseteo
/// y la revocación con el receptor en marcha (los comandos escriben el archivo y las sesiones lo releen), la traza de
/// ingresos y el archivo de cuentas, que nunca guarda un código ni una clave en claro.
/// </summary>
[TestFixture]
public class PrimeraEntradaDelReceptorTests
{
    private const int Iteraciones = 1_000;

    private sealed class Reloj : IReloj
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    }

    private Reloj _reloj = null!;
    private string _archivo = null!;

    [SetUp]
    public void SetUp()
    {
        _reloj = new Reloj();
        _archivo = Path.Combine(Directory.CreateTempSubdirectory("fc-alta-").FullName, "cuentas.json");
    }

    [TearDown]
    public void TearDown() => Directory.Delete(Path.GetDirectoryName(_archivo)!, true);

    private string Comando(params string[] args)
    {
        var salida = new StringWriter();
        var error = new StringWriter();
        Assert.That(ComandosDeCuentas.Ejecutar(args, salida, error, _reloj.Ahora), Is.EqualTo(0), error.ToString());
        return salida.ToString();
    }

    private static string CodigoDe(string salida) => salida.Split('\n').Single(l => l.StartsWith("código de alta")).Split(": ")[1].Trim();

    private SesionesDelReceptor Receptor(bool habilitado = true) =>
        new(CuentasDelReceptor.Leer(_archivo, Iteraciones), _reloj, habilitado);

    [Test]
    [Description("alta-nueva imprime el código y el enlace una vez; el canje fija la clave elegida y devuelve la sesión; el código no sirve dos veces")]
    public void AltaNuevaYElCanje()
    {
        var salida = Comando("alta-nueva", "--cuentas", _archivo, "--usuario", "Encuestadora");
        var codigo = CodigoDe(salida);
        var receptor = Receptor();
        var (resultado, sesion, _) = receptor.Canjear(codigo.ToLowerInvariant().Replace("-", " "), "clave-elegida-larga", "equipo-1", Iteraciones);
        var (otraVez, _, _) = receptor.Canjear(codigo, "otra-clave-larga-1", "equipo-2", Iteraciones);
        var (conClave, _, _) = receptor.Ingresar("encuestadora", "clave-elegida-larga", "equipo-1");
        Assert.Multiple(() =>
        {
            Assert.That(salida, Does.Contain($"enlace (lo que lleva el QR): com.uicascaron.demo://alta?codigo={codigo}"));
            Assert.That(codigo, Does.Match("^[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$"));
            Assert.That(resultado, Is.EqualTo(ResultadoDelAlta.Aceptado));
            Assert.That(sesion!.UsuarioId, Does.StartWith("u-"));
            Assert.That(otraVez, Is.EqualTo(ResultadoDelAlta.Codigo), "usado");
            Assert.That(conClave, Is.EqualTo(ResultadoDelIngreso.Aceptado), "la clave que eligió la persona");
        });
    }

    [Test]
    [Description("El vencido, el reemplazado y el inexistente dan el mismo rechazo; la clave corta no gasta el código; sin la forma habilitada, 403")]
    public void LosRechazosDelCanje()
    {
        var viejo = CodigoDe(Comando("alta-nueva", "--cuentas", _archivo, "--usuario", "a"));
        var nuevo = CodigoDe(Comando("alta-nueva", "--cuentas", _archivo, "--usuario", "a", "--vence-horas", "1"));
        var receptor = Receptor();
        var reemplazado = receptor.Canjear(viejo, "clave-bien-larga-1", "e", Iteraciones).Resultado;
        var inexistente = receptor.Canjear("ZZZZ-ZZZZ-ZZZZ", "clave-bien-larga-1", "e2", Iteraciones).Resultado;
        var corta = receptor.Canjear(nuevo, "corta", "e", Iteraciones).Resultado;
        var apagado = Receptor(habilitado: false).Canjear(nuevo, "clave-bien-larga-1", "e", Iteraciones).Resultado;
        _reloj.Ahora += TimeSpan.FromHours(2);
        var vencido = receptor.Canjear(nuevo, "clave-bien-larga-1", "e3", Iteraciones).Resultado;
        Assert.Multiple(() =>
        {
            Assert.That(new[] { reemplazado, inexistente, vencido }, Has.All.EqualTo(ResultadoDelAlta.Codigo));
            Assert.That(corta, Is.EqualTo(ResultadoDelAlta.ClaveCorta));
            Assert.That(apagado, Is.EqualTo(ResultadoDelAlta.NoHabilitada));
        });
    }

    [Test]
    [Description("El freno del canje es el de la clave: 5 fallas seguidas del mismo equipo → 429 durante 30 s")]
    public void ElFrenoPorEquipo()
    {
        Comando("alta-nueva", "--cuentas", _archivo, "--usuario", "a");
        var receptor = Receptor();
        for (var i = 0; i < SesionesDelReceptor.IntentosPermitidos; i++) receptor.Canjear($"ZZZZ-ZZZZ-ZZZ{i}", "clave-bien-larga-1", "e", Iteraciones);
        var (resultado, _, esperar) = receptor.Canjear("ZZZZ-ZZZZ-ZZZZ", "clave-bien-larga-1", "e", Iteraciones);
        Assert.That(resultado, Is.EqualTo(ResultadoDelAlta.Frenado));
        Assert.That(esperar, Is.EqualTo(SesionesDelReceptor.Freno));
    }

    [Test]
    [Description("El reseteo con el receptor en marcha: la clave y los tokens dejan de servir, el id no cambia y el código nuevo entra")]
    public void ElReseteoInvalidaLaClaveYLosTokens()
    {
        CuentasDelReceptor.CrearCuenta(_archivo, "Encuestadora", null, Iteraciones, "clave-vieja");
        var receptor = Receptor();
        var (_, antes, _) = receptor.Ingresar("encuestadora", "clave-vieja", "equipo-1");
        var codigo = CodigoDe(Comando("cuenta-reseteo", "--cuentas", _archivo, "--usuario", "encuestadora"));
        Assert.Multiple(() =>
        {
            Assert.That(receptor.Validar(antes!.AccessToken), Is.Null, "el acceso de antes da 401 en las respuestas");
            Assert.That(receptor.Renovar(antes.Renovacion), Is.Null, "la renovación de antes da 401");
            Assert.That(receptor.Ingresar("encuestadora", "clave-vieja", "equipo-1").Resultado, Is.EqualTo(ResultadoDelIngreso.Credenciales));
            var (resultado, despues, _) = receptor.Canjear(codigo, "clave-nueva-larga-1", "equipo-1", Iteraciones);
            Assert.That(resultado, Is.EqualTo(ResultadoDelAlta.Aceptado));
            Assert.That(despues!.UsuarioId, Is.EqualTo(antes.UsuarioId), "el dueño de lo pendiente («api:{id}») no cambia");
        });
    }

    [Test]
    [Description("La revocación de un equipo: sus tokens dejan de servir, los de otro equipo siguen; la lista muestra forma, fecha y equipo")]
    public void LaRevocacionYLaListaDeIngresos()
    {
        var codigo = CodigoDe(Comando("alta-nueva", "--cuentas", _archivo, "--usuario", "a"));
        var receptor = Receptor();
        var (_, primero, _) = receptor.Canjear(codigo, "clave-bien-larga-1", "equipo-1", Iteraciones);
        _reloj.Ahora += TimeSpan.FromMinutes(1);
        var (_, segundo, _) = receptor.Ingresar("a", "clave-bien-larga-1", "equipo-2");
        Comando("cuenta-revocar", "--cuentas", _archivo, "--usuario", "a", "--equipo", "equipo-1");
        var lista = Comando("cuenta-equipos", "--cuentas", _archivo, "--usuario", "a");
        Assert.Multiple(() =>
        {
            Assert.That(receptor.Validar(primero!.AccessToken), Is.Null);
            Assert.That(receptor.Renovar(primero.Renovacion), Is.Null);
            Assert.That(receptor.Validar(segundo!.AccessToken), Is.Not.Null);
            Assert.That(lista, Does.Contain("2026-12-26 12:00:00  codigo  equipo-1  (revocado)"));
            Assert.That(lista, Does.Contain("2026-12-26 12:01:00  clave   equipo-2"));
        });
    }

    [Test]
    [Description("El archivo de cuentas nunca guarda un código ni una clave en claro")]
    public void ElArchivoNoGuardaCodigosNiClavesEnClaro()
    {
        var codigo = CodigoDe(Comando("alta-nueva", "--cuentas", _archivo, "--usuario", "a"));
        Receptor().Canjear(codigo, "clave-bien-larga-1", "equipo-1", Iteraciones);
        var otro = CodigoDe(Comando("cuenta-reseteo", "--cuentas", _archivo, "--usuario", "a"));
        var texto = File.ReadAllText(_archivo);
        Assert.Multiple(() =>
        {
            foreach (var c in new[] { codigo, otro })
            {
                Assert.That(texto, Does.Not.Contain(c).And.Not.Contain(c.Replace("-", "")));
                Assert.That(texto, Does.Contain(CodigoDeAlta.Hash(otro)));
            }
            Assert.That(texto, Does.Not.Contain("clave-bien-larga-1"));
            if (!OperatingSystem.IsWindows())
                Assert.That(File.GetUnixFileMode(_archivo), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        });
    }
}
