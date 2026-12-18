using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Contenido;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Update;
using static UICascaron.Update.Tests.Banco;

namespace UICascaron.Update.Tests;

/// <summary>
/// P3 — El predicado único de compatibilidad. P3 pide que cada dimensión rechace al menos un paquete en los rojos
/// provocados (si alguna nunca rechaza, se quita): acá hay un rechazo por dimensión.
/// </summary>
[TestFixture]
public class PredicadoTests
{
    private readonly PredicadoDeCompatibilidad _predicado = new();
    private EntornoDePrueba _entorno = null!;

    // NUnit usa una sola instancia de la clase para todas las pruebas: el entorno se rehace en cada una.
    [SetUp]
    public void SetUp() => _entorno = new EntornoDePrueba();

    private static RequisitoDeCapacidad Requiere(string id, string rango) => new(id, RangoDeVersion.Parse(rango));

    private ResultadoDeCompatibilidad Evaluar(ManifiestoContenido manifiesto) => _predicado.Evaluar(manifiesto, _entorno);

    [Test]
    public void TodoEnRango_Compatible()
    {
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"),
            requires: [Requiere("device.info", ">=1.0.0 <2.0.0"), Requiere("network.status", ">=1.0.0 <2.0.0")]));

        Assert.That(resultado.EsCompatible, Is.True);
        Assert.That(resultado.Motivos, Is.Empty);
    }

    [TestCase("1.0.0", ">=1.0.0 <2.0.0", true, TestName = "Puente en el piso: compatible")]
    [TestCase("1.9.3", ">=1.2.0 <2.0.0", true, TestName = "Puente dentro del rango: compatible")]
    [TestCase("1.1.0", ">=1.2.0 <2.0.0", false, TestName = "Puente bajo el piso: incompatible")]
    [TestCase("2.0.0", ">=1.0.0 <2.0.0", false, TestName = "Puente en el techo (mayor nuevo): incompatible")]
    public void Puente(string puente, string rango, bool esperado)
    {
        _entorno.VersionDelPuente = V(puente);

        Assert.That(Evaluar(Paquetes.Manifiesto(V("1.0.0"), puente: rango)).EsCompatible, Is.EqualTo(esperado));
    }

    /// <summary>Un id que el catálogo no tiene. Era camera.capture hasta que el puente 2.2.0 la sumó.</summary>
    private const string Ausente = "location.current";

    [Test]
    [Description("P12 — requires con un id que el catálogo no tiene: no se activa")]
    public void RequiresAusenteDelCatalogo()
    {
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), requires: [Requiere(Ausente, ">=1.0.0 <2.0.0")]));

        Assert.That(resultado.EsCompatible, Is.False);
        Assert.That(resultado.Motivos, Has.One.Contains(Ausente));
    }

    [Test]
    [Description("P12 — requires con la entrada presente pero en otra versión: no se activa")]
    public void RequiresFueraDeRango()
    {
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), requires: [Requiere("device.info", ">=1.1.0 <2.0.0")]));

        Assert.That(resultado.EsCompatible, Is.False);
        Assert.That(resultado.Motivos, Has.One.Contains("device.info").And.Contains("1.0.0"));
    }

    [Test]
    [Description("P12 — requires con techo: una entrada del catálogo de un mayor nuevo no sirve")]
    public void RequiresConTecho()
    {
        _entorno.Catalogo = [new EntradaDelCatalogo("device.info", V("2.0.0"), [], [])];

        Assert.That(Evaluar(Paquetes.Manifiesto(V("1.0.0"))).EsCompatible, Is.False);
    }

    [Test]
    [Description("P12 — optional no entra en el predicado: lo resuelve el contenido con el handshake")]
    public void OptionalAusente_NoImpide()
    {
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), optional: [Requiere(Ausente, ">=1.0.0 <2.0.0")]));

        Assert.That(resultado.EsCompatible, Is.True);
    }

    [TestCase(94, 94, true, TestName = "WebView 94, paquete pide 94: compatible")]
    [TestCase(93, 94, false, TestName = "WebView 93: incompatible")]
    [TestCase(100, 110, false, TestName = "El paquete pide más que el piso del producto")]
    [TestCase(94, 80, true, TestName = "Un paquete no puede pedir menos que 94: rige el piso")]
    [TestCase(90, 80, false, TestName = "WebView 90 con un paquete que pide 80: rige el piso 94")]
    public void Motor(int webView, int pideElPaquete, bool esperado)
    {
        _entorno.VersionMayorDelWebView = webView;

        Assert.That(Evaluar(Paquetes.Manifiesto(V("1.0.0"), webView: pideElPaquete)).EsCompatible, Is.EqualTo(esperado));
    }

    [Test]
    [Description("Si no se pudo leer la versión del WebView, no se activa: no se sabe si alcanza")]
    public void MotorDesconocido()
    {
        _entorno.VersionMayorDelWebView = null;

        Assert.That(Evaluar(Paquetes.Manifiesto(V("1.0.0"))).EsCompatible, Is.False);
    }

    [Test]
    [Description("El diagnóstico dice todo lo que falta, no sólo lo primero")]
    public void TodasLasDimensionesALaVez()
    {
        _entorno.VersionDelPuente = V("2.0.0");
        _entorno.VersionMayorDelWebView = 83;

        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), requires: [Requiere(Ausente, ">=1.0.0 <2.0.0")]));

        Assert.That(resultado.Motivos, Has.Count.EqualTo(3));
    }

    // --- ADR-0002 §3 «El puente»: lo que el cascarón exige por sus piezas de autenticación ----------------------

    private void ConIngresoApi()
    {
        _entorno.RequisitosPropios = new Core.Auth.PiezasDeAutenticacion(Core.Auth.ModoDeSesion.Api).RequisitosDelContenido;
        _entorno.Catalogo = CatalogoDeCapacidades.Entradas;
    }

    [Test]
    [Description("Con el ingreso Api, un contenido que declara auth.session ≥2.0.0 en requires se activa")]
    public void ConApi_RequiresAuthSession2_Compatible()
    {
        ConIngresoApi();
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), requires: [Requiere("auth.session", ">=2.0.0 <3.0.0")]));
        Assert.That(resultado.EsCompatible, Is.True, string.Join("; ", resultado.Motivos));
    }

    [Test]
    [Description("Con el ingreso Api, un contenido sin auth.session en requires no se activa, y el motivo lo dice")]
    public void ConApi_SinAuthSessionEnRequires_Incompatible()
    {
        ConIngresoApi();
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0")));
        Assert.Multiple(() =>
        {
            Assert.That(resultado.EsCompatible, Is.False);
            Assert.That(resultado.Motivos, Has.Count.EqualTo(1));
            Assert.That(string.Join("; ", resultado.Motivos), Does.Contain("auth.session").And.Contain("2.0.0"));
        });
    }

    [Test]
    [Description("optional no alcanza: el predicado no lo mira y un contenido 1.x no sabe leer el modo «api»")]
    public void ConApi_AuthSessionSoloOptional_Incompatible()
    {
        ConIngresoApi();
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), optional: [Requiere("auth.session", ">=2.0.0 <3.0.0")]));
        Assert.That(resultado.EsCompatible, Is.False);
    }

    [Test]
    [Description("Un contenido 1.x que requiere auth.session <2.0.0 no se activa, y el motivo dice qué exige el cascarón")]
    public void ConApi_RequiresAuthSession1_Incompatible()
    {
        ConIngresoApi();
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), requires: [Requiere("auth.session", ">=1.1.0 <2.0.0")]));
        Assert.Multiple(() =>
        {
            Assert.That(resultado.EsCompatible, Is.False);
            Assert.That(resultado.Motivos, Has.One.Contains("pide >=1.1.0 <2.0.0 y este cascarón exige 2.0.0 o más"));
        });
    }

    // --- ADR-0002, pieza A: -p:FcDesbloqueo=Sistema ----------------------------------------------------------------

    private void ConDesbloqueo(Core.Auth.ModoDeSesion ingreso)
    {
        _entorno.RequisitosPropios = new Core.Auth.PiezasDeAutenticacion(ingreso, Core.Auth.PiezaDeDesbloqueo.Sistema).RequisitosDelContenido;
        _entorno.Catalogo = CatalogoDeCapacidades.Entradas;
    }

    [TestCase(">=2.0.0 <3.0.0")]
    [TestCase(">=2.1.0 <3.0.0")]
    [Description("Con Sistema y sin cuenta, un contenido 2.0.0 o 2.1.0 en requires se activa (el 2.0.0 queda tapado por el cascarón)")]
    public void ConSistema_RequiresAuthSession2_Compatible(string rango)
    {
        ConDesbloqueo(Core.Auth.ModoDeSesion.Dispositivo);
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), requires: [Requiere("auth.session", rango)]));
        Assert.That(resultado.EsCompatible, Is.True, string.Join("; ", resultado.Motivos));
    }

    [Test]
    [Description("Con Sistema y sin cuenta, un contenido sin auth.session en requires no se activa, y el motivo nombra el desbloqueo")]
    public void ConSistema_SinAuthSessionEnRequires_Incompatible()
    {
        ConDesbloqueo(Core.Auth.ModoDeSesion.Dispositivo);
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0")));
        Assert.Multiple(() =>
        {
            Assert.That(resultado.EsCompatible, Is.False);
            Assert.That(resultado.Motivos, Has.Count.EqualTo(1));
            Assert.That(string.Join("; ", resultado.Motivos), Does.Contain("auth.session").And.Contain("2.0.0"));
        });
    }

    [Test]
    [Description("Con Sistema, un contenido 1.x (auth.session <2.0.0) no se activa: no sabe de la puerta")]
    public void ConSistema_RequiresAuthSession1_Incompatible()
    {
        ConDesbloqueo(Core.Auth.ModoDeSesion.Oidc);
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0"), requires: [Requiere("auth.session", ">=1.1.0 <2.0.0")]));
        Assert.Multiple(() =>
        {
            Assert.That(resultado.EsCompatible, Is.False);
            Assert.That(resultado.Motivos, Has.One.Contains("pide >=1.1.0 <2.0.0 y este cascarón exige 2.0.0 o más"));
        });
    }

    [Test]
    [Description("Con Api y Sistema, un solo motivo (no se repite el requisito)")]
    public void ConApiYSistema_UnSoloMotivo()
    {
        ConDesbloqueo(Core.Auth.ModoDeSesion.Api);
        var resultado = Evaluar(Paquetes.Manifiesto(V("1.0.0")));
        Assert.Multiple(() =>
        {
            Assert.That(resultado.EsCompatible, Is.False);
            Assert.That(resultado.Motivos, Has.Count.EqualTo(1));
        });
    }

    [Test]
    [Description("Sin pieza nueva (Ninguno u Oidc) el predicado queda como estaba: un contenido sin requires se activa")]
    public void SinPiezaNueva_SinRequires_Compatible()
    {
        _entorno.RequisitosPropios = new Core.Auth.PiezasDeAutenticacion(Core.Auth.ModoDeSesion.Oidc).RequisitosDelContenido;
        Assert.That(Evaluar(Paquetes.Manifiesto(V("1.0.0"))).EsCompatible, Is.True);
    }
}
