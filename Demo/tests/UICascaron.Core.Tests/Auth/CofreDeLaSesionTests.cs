using UICascaron.Core.Auth;

namespace UICascaron.Core.Tests.Auth;

/// <summary>
/// ADR-0002, pieza A — El cofre que aguanta la rotación: el formato del sobre (AES-256-GCM con la clave de datos) y el
/// ciclo de la clave de datos con un sello del sistema falso que cuenta los diálogos. Lo que se mide: cuántas veces se
/// pide la huella (cada llamada al sello es un diálogo) y que lo cifrado sólo se abra con su clave y su propósito.
/// </summary>
[TestFixture]
public class CofreDeLaSesionTests
{
    private const string Proposito = SobreDelCofre.PropositoDeLaRenovacion;

    /// <summary>El Keystore de mentira: «sella» con un prefijo y cuenta los diálogos. Puede simular la clave invalidada o la cancelación.</summary>
    private sealed class SelloFalso : ISelloDelSistema
    {
        public int Dialogos { get; private set; }
        public int Borrados { get; private set; }
        public bool Invalidada { get; set; }
        public bool Cancelar { get; set; }
        private int _generacion;

        public Task<string> SellarAsync(string texto, CancellationToken ct)
        {
            Dialogos++;
            if (Cancelar) throw ExcepcionDeAutenticacion.Cancelada("Cancelaste.");
            _generacion++;
            Invalidada = false;
            return Task.FromResult($"g{_generacion}:{texto}");
        }

        public Task<string> AbrirAsync(string sellado, CancellationToken ct)
        {
            if (Invalidada || !sellado.StartsWith($"g{_generacion}:", StringComparison.Ordinal))
                throw new ClaveInvalidadaException("La clave de este teléfono ya no está.");
            Dialogos++;
            if (Cancelar) throw ExcepcionDeAutenticacion.Cancelada("Cancelaste.");
            return Task.FromResult(sellado[(sellado.IndexOf(':') + 1)..]);
        }

        public void Borrar() => Borrados++;
    }

    private static byte[] Clave(byte relleno = 7) => Enumerable.Repeat(relleno, SobreDelCofre.BytesDeClave).ToArray();

    // --- El sobre -------------------------------------------------------------------------------------------------

    [Test]
    [Description("Formato: v1 y tres partes en base64; nonce de 12 bytes y etiqueta de 16; ida y vuelta")]
    public void ElSobreTieneElFormatoYVuelve()
    {
        var sobre = SobreDelCofre.Cifrar(Clave(), "renovacion-1", Proposito);
        var partes = sobre.Split('.');
        Assert.Multiple(() =>
        {
            Assert.That(partes, Has.Length.EqualTo(4));
            Assert.That(partes[0], Is.EqualTo("v1"));
            Assert.That(Convert.FromBase64String(partes[1]), Has.Length.EqualTo(12));
            Assert.That(Convert.FromBase64String(partes[2]), Has.Length.EqualTo("renovacion-1".Length));
            Assert.That(Convert.FromBase64String(partes[3]), Has.Length.EqualTo(16));
            Assert.That(sobre, Does.Not.Contain("renovacion"));
            Assert.That(SobreDelCofre.Descifrar(Clave(), sobre, Proposito), Is.EqualTo("renovacion-1"));
        });
    }

    [Test]
    [Description("Dos cifrados del mismo texto no se repiten (nonce al azar)")]
    public void ElNonceNoSeRepite()
    {
        var primero = SobreDelCofre.Cifrar(Clave(), "x", Proposito);
        var segundo = SobreDelCofre.Cifrar(Clave(), "x", Proposito);
        Assert.That(segundo, Is.Not.EqualTo(primero));
    }

    [Test]
    [Description("Otra clave, otro propósito o un byte cambiado: ClaveInvalidadaException, nunca un texto")]
    public void SoloAbreConSuClaveYSuProposito()
    {
        var sobre = SobreDelCofre.Cifrar(Clave(), "secreto", Proposito);
        var partes = sobre.Split('.');
        var cifrado = Convert.FromBase64String(partes[2]);
        cifrado[0] ^= 1;
        var alterado = string.Join('.', partes[0], partes[1], Convert.ToBase64String(cifrado), partes[3]);
        Assert.Multiple(() =>
        {
            Assert.Throws<ClaveInvalidadaException>(() => SobreDelCofre.Descifrar(Clave(8), sobre, Proposito));
            Assert.Throws<ClaveInvalidadaException>(() => SobreDelCofre.Descifrar(Clave(), sobre, "otro.proposito"));
            Assert.Throws<ClaveInvalidadaException>(() => SobreDelCofre.Descifrar(Clave(), alterado, Proposito));
            Assert.Throws<ClaveInvalidadaException>(() => SobreDelCofre.Descifrar(Clave(), "iv.datos", Proposito));
            Assert.Throws<ClaveInvalidadaException>(() => SobreDelCofre.Descifrar(Clave(), "v2." + sobre[3..], Proposito));
            Assert.Throws<ClaveInvalidadaException>(() => SobreDelCofre.Descifrar(Clave(), "v1.%%.%%.%%", Proposito));
        });
    }

    [Test]
    [Description("La clave de datos es de 256 bits: otra longitud es un error de programa")]
    public void LaClaveEsDe32Bytes() =>
        Assert.Throws<ArgumentException>(() => SobreDelCofre.Cifrar(new byte[16], "x", Proposito));

    // --- El ciclo de la clave de datos ----------------------------------------------------------------------------

    [Test]
    [Description("Configurar pide un diálogo; después, cada rotación se vuelve a cifrar SIN diálogo")]
    public async Task LaRotacionNoPideLaHuella()
    {
        var sello = new SelloFalso();
        var cofre = new CofreDeLaSesion(sello);
        var sellada = await cofre.ConfigurarAsync(CancellationToken.None);

        var sobres = Enumerable.Range(1, 5).Select(i => cofre.Cifrar($"renovacion-{i}", Proposito)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(sello.Dialogos, Is.EqualTo(1));
            Assert.That(cofre.Abierto, Is.True);
            Assert.That(sellada, Does.StartWith("g1:"));
            Assert.That(cofre.Descifrar(sobres[^1], Proposito), Is.EqualTo("renovacion-5"));
        });
    }

    [Test]
    [Description("Bloquear cierra el cofre: no cifra ni descifra hasta abrirlo de nuevo, que pide un diálogo")]
    public async Task CerrarYAbrir()
    {
        var sello = new SelloFalso();
        var cofre = new CofreDeLaSesion(sello);
        var sellada = await cofre.ConfigurarAsync(CancellationToken.None);
        var sobre = cofre.Cifrar("renovacion-rotada", Proposito);

        cofre.Cerrar();
        Assert.Multiple(() =>
        {
            Assert.That(cofre.Abierto, Is.False);
            Assert.Throws<InvalidOperationException>(() => cofre.Cifrar("x", Proposito));
            Assert.Throws<InvalidOperationException>(() => cofre.Descifrar(sobre, Proposito));
        });

        await cofre.AbrirAsync(sellada, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(sello.Dialogos, Is.EqualTo(2));
            Assert.That(cofre.Descifrar(sobre, Proposito), Is.EqualTo("renovacion-rotada"));
        });
    }

    [Test]
    [Description("Clave del sistema invalidada: abrir falla; reconfigurar da una clave de datos nueva y lo viejo no abre")]
    public async Task ClaveInvalidadaYReconfigurar()
    {
        var sello = new SelloFalso();
        var cofre = new CofreDeLaSesion(sello);
        var sellada = await cofre.ConfigurarAsync(CancellationToken.None);
        var viejo = cofre.Cifrar("renovacion", Proposito);
        cofre.Cerrar();
        sello.Invalidada = true;

        Assert.ThrowsAsync<ClaveInvalidadaException>(() => cofre.AbrirAsync(sellada, CancellationToken.None));
        Assert.That(cofre.Abierto, Is.False);

        var nueva = await cofre.ConfigurarAsync(CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(nueva, Is.Not.EqualTo(sellada));
            Assert.That(cofre.Abierto, Is.True);
            Assert.Throws<ClaveInvalidadaException>(() => cofre.Descifrar(viejo, Proposito));
        });
    }

    [Test]
    [Description("La persona cancela el diálogo: el cofre queda como estaba (cerrado)")]
    public async Task CancelarNoAbre()
    {
        var sello = new SelloFalso();
        var cofre = new CofreDeLaSesion(sello);
        var sellada = await cofre.ConfigurarAsync(CancellationToken.None);
        cofre.Cerrar();
        sello.Cancelar = true;

        var ex = Assert.ThrowsAsync<ExcepcionDeAutenticacion>(() => cofre.AbrirAsync(sellada, CancellationToken.None));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Codigo, Is.EqualTo(Core.Contracts.Puente.CodigosDeError.AutenticacionCancelada));
            Assert.That(cofre.Abierto, Is.False);
        });
    }

    [Test]
    [Description("Lo sellado que no es una clave de 32 bytes no se acepta como clave de datos")]
    public async Task LoSelladoTieneQueSerUnaClave()
    {
        var sello = new SelloFalso();
        await sello.SellarAsync("x", CancellationToken.None);   // generación 1
        var cofre = new CofreDeLaSesion(sello);
        Assert.Multiple(() =>
        {
            Assert.ThrowsAsync<ClaveInvalidadaException>(() => cofre.AbrirAsync("g1:no-es-base64!", CancellationToken.None));
            Assert.ThrowsAsync<ClaveInvalidadaException>(() => cofre.AbrirAsync("g1:" + Convert.ToBase64String(new byte[16]), CancellationToken.None));
        });
    }

    [Test]
    [Description("Borrar cierra y borra la clave del sistema")]
    public async Task BorrarCierraYBorra()
    {
        var sello = new SelloFalso();
        var cofre = new CofreDeLaSesion(sello);
        await cofre.ConfigurarAsync(CancellationToken.None);
        cofre.Borrar();
        Assert.Multiple(() =>
        {
            Assert.That(cofre.Abierto, Is.False);
            Assert.That(sello.Borrados, Is.EqualTo(1));
        });
    }
}
