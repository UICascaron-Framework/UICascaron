using UICascaron.Core.Auth;

namespace UICascaron.Core.Tests.Auth;

/// <summary>
/// ADR-0002 §2, enmienda 1 — La sesión Api en un arranque en frío (el proceso murió: cierre forzado o falta de memoria
/// con la cámara abierta). Con el bloqueo de pantalla, la renovación cifrada sobrevive y el desbloqueo la restaura sin
/// volver a ingresar. Sin el bloqueo, no se guarda nada atado a la autenticación del usuario: se ingresa en cada
/// apertura. Lo que guarda el proceso que muere es lo único que ve el que arranca (los dos cofres comparten sólo el
/// sello del sistema y el texto guardado).
/// </summary>
[TestFixture]
public class RestauracionEnFrioTests
{
    /// <summary>La clave del sistema: sobrevive al proceso; si se quita el bloqueo de pantalla, queda invalidada.</summary>
    private sealed class SelloDelTelefono : ISelloDelSistema
    {
        public bool Invalidada { get; set; }

        public Task<string> SellarAsync(string texto, CancellationToken ct)
        {
            Invalidada = false;
            return Task.FromResult("sellado:" + texto);
        }

        public Task<string> AbrirAsync(string sellado, CancellationToken ct) =>
            Invalidada || !sellado.StartsWith("sellado:", StringComparison.Ordinal)
                ? throw new ClaveInvalidadaException("La clave de este teléfono ya no está.")
                : Task.FromResult(sellado["sellado:".Length..]);

        public void Borrar() => Invalidada = true;
    }

    private const string Renovacion = "renovacion-de-la-api-123";

    /// <summary>El proceso que muere: ingresa, configura el cofre y guarda la renovación cifrada.</summary>
    private static async Task<(string Sellada, string Cifrada)> IngresarYMorirAsync(ISelloDelSistema sello)
    {
        var cofre = new CofreDeLaSesion(sello);
        var sellada = await cofre.ConfigurarAsync(CancellationToken.None);
        var cifrada = cofre.Cifrar(Renovacion, SobreDelCofre.PropositoDeLaRenovacion);
        cofre.Cerrar();
        return (sellada, cifrada);
    }

    [Test]
    [Description("Con bloqueo de pantalla: arranca Bloqueada, el desbloqueo abre la renovación guardada y queda Activa")]
    public async Task ConBloqueoLaSesionApiSeRestauraTrasElArranqueEnFrio()
    {
        var sello = new SelloDelTelefono();
        var (sellada, cifrada) = await IngresarYMorirAsync(sello);

        var entrada = SinCredencialDelDispositivo.Entrada(conDesbloqueo: true, telefonoAdmite: true, ModoDeSesion.Api);
        var inicial = SinCredencialDelDispositivo.AlArrancarConCuenta(entrada, hayIdentidad: true, hayRenovacionCifrada: true, cofreActivado: true);
        var nuevo = new CofreDeLaSesion(sello);
        await nuevo.AbrirAsync(sellada, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(inicial, Is.EqualTo(EstadoDeSesion.Bloqueada));
            Assert.That(nuevo.Descifrar(cifrada, SobreDelCofre.PropositoDeLaRenovacion), Is.EqualTo(Renovacion));
            Assert.That(TransicionesDeSesion.Siguiente(inicial, EventoDeSesion.DesbloqueoExitoso), Is.EqualTo(EstadoDeSesion.Activa));
        });
    }

    [Test]
    [Description("Sin bloqueo de pantalla: arranca SinCuenta aunque haya identidad y renovación vieja, y no guarda la nueva")]
    public async Task SinBloqueoSeIngresaEnCadaApertura()
    {
        var sello = new SelloDelTelefono();
        var (sellada, _) = await IngresarYMorirAsync(sello);
        sello.Invalidada = true;   // se quitó el bloqueo de pantalla: la clave del sistema no vuelve

        var entrada = SinCredencialDelDispositivo.Entrada(conDesbloqueo: true, telefonoAdmite: false, ModoDeSesion.Api);
        Assert.Multiple(() =>
        {
            Assert.That(entrada, Is.EqualTo(EntradaDeLaApp.IngresoEnCadaApertura));
            Assert.That(SinCredencialDelDispositivo.AlArrancarConCuenta(entrada, true, true, true), Is.EqualTo(EstadoDeSesion.SinCuenta));
            Assert.That(SinCredencialDelDispositivo.GuardaLaRenovacion(entrada), Is.False);
            Assert.ThrowsAsync<ClaveInvalidadaException>(() => new CofreDeLaSesion(sello).AbrirAsync(sellada, CancellationToken.None));
        });
    }

    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [Description("Con bloqueo, falta algo (identidad, renovación cifrada o cofre activado): SinCuenta, no Bloqueada sin nada que abrir")]
    public void ConBloqueoSinLoGuardadoSePideLaCuenta(bool identidad, bool renovacion, bool cofre) =>
        Assert.That(SinCredencialDelDispositivo.AlArrancarConCuenta(EntradaDeLaApp.DesbloqueoDelSistema, identidad, renovacion, cofre),
            Is.EqualTo(EstadoDeSesion.SinCuenta));

    [Test]
    [Description("Sin la pieza de desbloqueo (FcDesbloqueo=Ninguno) nada se guarda: el ingreso en cada apertura, como antes")]
    public void SinLaPiezaNadaSeRestaura() =>
        Assert.That(SinCredencialDelDispositivo.AlArrancarConCuenta(EntradaDeLaApp.SinPuerta, true, true, true), Is.EqualTo(EstadoDeSesion.SinCuenta));
}
