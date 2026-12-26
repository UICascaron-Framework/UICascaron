using UICascaron.Core.Fotos;
using UICascaron.Core.Outbox;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>
/// K2-4 — Los topes del adjunto: la fórmula en sus tres tramos, el vigía de «sin avance» con un reloj y un flujo falsos,
/// el contador de intentos por adjunto (no por fila), el aviso al pasar el umbral y el corte del vigía como falla de red.
/// </summary>
[TestFixture]
public class TopesDelAdjuntoTests
{
    private string _raiz = null!;
    private AlmacenDeFotos _almacen = null!;

    [SetUp]
    public void SetUp()
    {
        _raiz = Directory.CreateTempSubdirectory("fc-topes-").FullName;
        _almacen = new AlmacenDeFotos(_raiz);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_raiz, recursive: true);

    [Test]
    public void LaFormulaTienePisoTramoPorByteYTecho()
    {
        Assert.Multiple(() =>
        {
            Assert.That(TopesDelEnvio.TopeDelAdjunto(0), Is.EqualTo(TimeSpan.FromSeconds(20)), "piso");
            Assert.That(TopesDelEnvio.TopeDelAdjunto(300_000), Is.EqualTo(TimeSpan.FromSeconds(40)), "300 KB a 15 000 B/s: 20 s + 20 s");
            Assert.That(TopesDelEnvio.TopeDelAdjunto(1_048_576).TotalSeconds, Is.EqualTo(20 + 1_048_576 / 15_000.0).Within(0.001), "1 MB");
            Assert.That(TopesDelEnvio.TopeDelAdjunto(3 * 1_048_576), Is.LessThan(TopesDelEnvio.TechoDelAdjunto), "la foto de 3 MB de E5 entra");
            Assert.That(TopesDelEnvio.TopeDelAdjunto(4_200_000), Is.EqualTo(TimeSpan.FromSeconds(300)), "justo en el techo");
            Assert.That(TopesDelEnvio.TopeDelAdjunto(50_000_000), Is.EqualTo(TimeSpan.FromSeconds(300)), "techo");
            Assert.That(TopesDelEnvio.DelJson, Is.LessThan(TopesDelEnvio.TopeDelAdjunto(1_048_576)), "el JSON tiene su tope, chico");
            Assert.That(TopesDelEnvio.Conexion, Is.LessThan(TopesDelEnvio.DelJson), "la conexión, más corto todavía");
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => TopesDelEnvio.TopeDelAdjunto(-1));
    }

    [Test]
    public void ElVigiaCortaUnCuerpoQueNoAvanza()
    {
        var reloj = new RelojManual();
        using var vigia = new VigiaDeAvance(TimeSpan.FromSeconds(30), reloj);
        using var contenido = new ContenidoConVigia(new byte[40_000], vigia);
        var flujo = new FlujoQueSeTraba(escriturasQuePasan: 1);

        var subida = contenido.CopyToAsync(flujo, null, CancellationToken.None);
        reloj.Avanzar(TimeSpan.FromSeconds(29));
        Assert.That(vigia.Corto, Is.False, "a los 29 s todavía espera");
        reloj.Avanzar(TimeSpan.FromSeconds(1));

        Assert.CatchAsync<Exception>(async () => await subida);
        Assert.Multiple(() =>
        {
            Assert.That(vigia.Corto, Is.True);
            Assert.That(vigia.Bytes, Is.EqualTo(ContenidoConVigia.Tramo), "pasó el primer tramo y nada más");
        });
    }

    [Test]
    public async Task ElVigiaDejaPasarUnCuerpoLentoQueAvanza()
    {
        var reloj = new RelojManual();
        using var vigia = new VigiaDeAvance(TimeSpan.FromSeconds(30), reloj);
        var datos = new byte[100_000];
        using var contenido = new ContenidoConVigia(datos, vigia);

        // Cada tramo tarda 25 s (menos que el vigía); el cuerpo entero, unos 175 s (mucho más que el vigía).
        await contenido.CopyToAsync(new FlujoLento(reloj, TimeSpan.FromSeconds(25)), null, CancellationToken.None);
        reloj.Avanzar(TimeSpan.FromMinutes(10));   // terminado el cuerpo, el vigía ya no corta: espera la respuesta el tope

        Assert.Multiple(() =>
        {
            Assert.That(vigia.Corto, Is.False);
            Assert.That(vigia.Bytes, Is.EqualTo(datos.Length));
        });
    }

    [Test]
    public async Task ElContadorSumaPorAdjuntoYNoPorFila()
    {
        var (buena, mala) = (await SacarAsync(), await SacarAsync());
        _almacen.Asociar("fila-1", [buena, mala]);
        var respuestaOk = true;

        Task<TramoDeEnvio> Respuesta(CancellationToken _) =>
            Task.FromResult(new TramoDeEnvio(respuestaOk ? ResultadoDeEnvio.Aceptada : ResultadoDeEnvio.Reintentar, "HTTP"));
        Task<TramoDeEnvio> Foto(string id, byte[] _, CancellationToken __) =>
            Task.FromResult(id == mala ? new TramoDeEnvio(ResultadoDeEnvio.Reintentar, "vigía: sin avance en 30 s") : new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 201"));

        await EnvioConFotos.EnviarAsync("fila-1", [buena, mala], _almacen, Respuesta, Foto, CancellationToken.None);
        await EnvioConFotos.EnviarAsync("fila-1", [buena, mala], _almacen, Respuesta, Foto, CancellationToken.None);
        respuestaOk = false;   // la fila que no sale no le suma a ninguna foto
        await EnvioConFotos.EnviarAsync("fila-1", [buena, mala], _almacen, Respuesta, Foto, CancellationToken.None);

        var pendientes = _almacen.IntentosPendientes();
        Assert.Multiple(() =>
        {
            Assert.That(_almacen.IntentosDe("fila-1", mala)?.Intentos, Is.EqualTo(2));
            Assert.That(_almacen.IntentosDe("fila-1", mala)?.Motivo, Is.EqualTo("vigía: sin avance en 30 s"));
            Assert.That(_almacen.IntentosDe("fila-1", mala)?.Bytes, Is.EqualTo(MuestrasJpeg.Sin.Length));
            Assert.That(_almacen.IntentosDe("fila-1", buena), Is.Null, "la que llegó no tiene intentos");
            Assert.That(pendientes.Select(p => p.Id), Is.EqualTo(new[] { mala }));
        });
    }

    [Test]
    public async Task ElAvisoApareceAlPasarElUmbralYElCorteNoVaACartaMuerta()
    {
        var foto = await SacarAsync();
        _almacen.Asociar("fila-2", [foto]);
        var tramos = new List<TramoDeEnvio>();
        for (var i = 0; i < TopesDelEnvio.IntentosParaAvisar; i++)
            tramos.Add(await EnvioConFotos.EnviarAsync("fila-2", [foto], _almacen,
                _ => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 201")),
                (_, _, _) => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Reintentar, "vigía: sin avance en 30 s (16384 de 40000 bytes)")),
                CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(tramos.Select(t => t.Resultado), Is.All.EqualTo(ResultadoDeEnvio.Reintentar), "falla de red: se reintenta, nunca carta muerta");
            Assert.That(tramos[^2].Detalle, Does.Not.Contain("probá con wifi"), "antes del umbral, sin aviso");
            Assert.That(tramos[^1].Detalle, Does.Contain($"la foto {foto} no termina de subir: probá con wifi"));
            Assert.That(tramos[^1].Detalle, Does.Contain($"intento {TopesDelEnvio.IntentosParaAvisar} de la foto"));
            Assert.That(TopesDelEnvio.AvisoDe(foto, TopesDelEnvio.IntentosParaAvisar - 1), Is.Null);
        });

        // Cuando por fin llega, el contador se borra con la marca .ok.
        await EnvioConFotos.EnviarAsync("fila-2", [foto], _almacen,
            _ => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 201")),
            (_, _, _) => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 201")), CancellationToken.None);
        Assert.That(_almacen.IntentosPendientes(), Is.Empty);
    }

    private async Task<string> SacarAsync()
    {
        var id = IdDeFoto.Nuevo();
        await _almacen.GuardarSueltaAsync(id, MuestrasJpeg.Sin);
        return id;
    }

    /// <summary>Un reloj que sólo avanza a mano y dispara sus temporizadores al avanzar (lo que usa el CancellationTokenSource).</summary>
    private sealed class RelojManual : TimeProvider
    {
        private readonly List<Temporizador> _temporizadores = [];
        private DateTimeOffset _ahora = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _ahora;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var t = new Temporizador(this, callback, state);
            t.Change(dueTime, period);
            lock (_temporizadores) _temporizadores.Add(t);
            return t;
        }

        public void Avanzar(TimeSpan cuanto)
        {
            _ahora += cuanto;
            Temporizador[] todos;
            lock (_temporizadores) todos = [.. _temporizadores];
            foreach (var t in todos) t.Revisar(_ahora);
        }

        private sealed class Temporizador(RelojManual reloj, TimerCallback callback, object? state) : ITimer
        {
            private DateTimeOffset? _vence;
            private TimeSpan _periodo;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _vence = dueTime == Timeout.InfiniteTimeSpan ? null : reloj._ahora + dueTime;
                _periodo = period;
                return true;
            }

            public void Revisar(DateTimeOffset ahora)
            {
                if (_vence is not { } vence || vence > ahora) return;
                _vence = _periodo == Timeout.InfiniteTimeSpan || _periodo == TimeSpan.Zero ? null : vence + _periodo;
                callback(state);
            }

            public void Dispose() => _vence = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>Deja pasar unas escrituras y después se traba hasta que la cancelen (la red no deja pasar nada).</summary>
    private sealed class FlujoQueSeTraba(int escriturasQuePasan) : MemoryStream
    {
        private int _escrituras;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (++_escrituras > escriturasQuePasan) await Task.Delay(Timeout.Infinite, cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }

    /// <summary>Cada escritura tarda <paramref name="porTramo"/> en el reloj falso y después pasa.</summary>
    private sealed class FlujoLento(RelojManual reloj, TimeSpan porTramo) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            reloj.Avanzar(porTramo);
            cancellationToken.ThrowIfCancellationRequested();
            return base.WriteAsync(buffer, cancellationToken);
        }
    }
}
