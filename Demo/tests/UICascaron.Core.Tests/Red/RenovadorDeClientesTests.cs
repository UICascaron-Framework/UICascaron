using System.Net;
using UICascaron.Core.Fotos;
using UICascaron.Core.Outbox;
using UICascaron.Core.Red;
using UICascaron.Core.Tests.Fotos;

namespace UICascaron.Core.Tests.Red;

/// <summary>
/// K2-5 (B2) — Al cambiar de red se recrean los clientes, se cancela el PUT en curso (falla de red que no suma al
/// contador de la foto) y la persona ve «reconectando» hasta el chequeo bueno. Con un manejador y eventos de red falsos.
/// </summary>
[TestFixture]
public class RenovadorDeClientesTests
{
    private static readonly HuellaDeRed Wifi = new(true, ["WiFi"]);
    private static readonly HuellaDeRed Datos = new(true, ["Cellular"]);

    private string _raiz = null!;
    private AlmacenDeFotos _almacen = null!;

    [SetUp]
    public void SetUp()
    {
        _raiz = Directory.CreateTempSubdirectory("fc-renovador-").FullName;
        _almacen = new AlmacenDeFotos(_raiz);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_raiz, recursive: true);

    /// <summary>El primero cuelga hasta que lo cancelen (el PUT en vuelo); los siguientes responden 201.</summary>
    private sealed class ManejadorFalso(int numero, List<int> usados, TaskCompletionSource enVuelo) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            lock (usados) usados.Add(numero);
            if (numero == 1)
            {
                enVuelo.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    [Test]
    [Description("Un cambio de red recrea los clientes; un evento repetido con la misma huella, no")]
    public void UnCambioRecreaYUnRepetidoNo()
    {
        var bitacora = new List<string>();
        var renovador = new RenovadorDeClientes(bitacora.Add);
        var creados = 0;
        var cliente = new ClienteRenovable(renovador, () => { creados++; return new HttpClient(); });

        Assert.That(renovador.AlCambiarLaRed(Wifi), Is.False, "la primera huella es la línea de base");
        var primero = cliente.Actual;
        Assert.That(renovador.AlCambiarLaRed(new HuellaDeRed(true, ["WiFi"])), Is.False, "repetido");
        Assert.That(cliente.Actual, Is.SameAs(primero));

        Assert.That(renovador.AlCambiarLaRed(Datos), Is.True, "WiFi → datos");
        Assert.That(cliente.Actual, Is.Not.SameAs(primero));
        Assert.That(renovador.AlCambiarLaRed(HuellaDeRed.SinRed), Is.False, "perder la red no recrea: no hay a dónde ir");
        Assert.That(renovador.AlCambiarLaRed(HuellaDeRed.SinRed), Is.False);
        Assert.That(renovador.AlCambiarLaRed(Datos), Is.True, "volver de «sin red» a «con red» es un cambio");

        Assert.Multiple(() =>
        {
            Assert.That(renovador.Generacion, Is.EqualTo(2));
            _ = cliente.Actual;
            Assert.That(creados, Is.EqualTo(3));
            Assert.That(bitacora, Is.EqualTo(new[]
            {
                "red: clientes recreados (WiFi → Cellular)",
                "red: clientes recreados (sin red → Cellular)"
            }));
        });
    }

    [Test]
    [Description("El PUT en curso se cancela: la fila queda pendiente (no carta muerta), la foto no suma y el siguiente sale por el cliente nuevo")]
    public async Task ElPutEnCursoSeCancelaYElSiguienteSalePorElClienteNuevo()
    {
        var id = IdDeFoto.Nuevo();
        await _almacen.GuardarSueltaAsync(id, MuestrasJpeg.Sin);
        _almacen.Asociar("fila-1", [id]);

        var renovador = new RenovadorDeClientes();
        renovador.AlCambiarLaRed(Wifi);
        var usados = new List<int>();
        var enVuelo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var numero = 0;
        var cliente = new ClienteRenovable(renovador,
            () => new HttpClient(new ManejadorFalso(++numero, usados, enVuelo)) { BaseAddress = new Uri("https://receptor.test/") });
        var bitacora = new List<string>();

        // Como ClienteDelReceptor.EnviarFotoAsync: el corte de la red vigente va en el token del pedido.
        async Task<TramoDeEnvio> Foto(string foto, byte[] jpeg, CancellationToken ct)
        {
            var corte = renovador.Corte;
            using var vence = CancellationTokenSource.CreateLinkedTokenSource(ct, corte);
            try
            {
                using var pedido = new HttpRequestMessage(HttpMethod.Put, $"fotos/{foto}") { Content = new ByteArrayContent(jpeg) };
                using var respuesta = await cliente.Actual.SendAsync(pedido, vence.Token);
                return new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 201");
            }
            catch (OperationCanceledException) when (corte.IsCancellationRequested)
            {
                var tramo = RenovadorDeClientes.FotoCancelada(foto, 0, jpeg.Length, out var linea);
                bitacora.Add(linea);
                return tramo;
            }
        }
        Task<TramoDeEnvio> Respuesta(CancellationToken _) => Task.FromResult(new TramoDeEnvio(ResultadoDeEnvio.Aceptada, "HTTP 200"));

        var envio = EnvioConFotos.EnviarAsync("fila-1", [id], _almacen, Respuesta, Foto, CancellationToken.None);
        await enVuelo.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(renovador.AlCambiarLaRed(Datos), Is.True);
        var cortado = await envio.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Multiple(() =>
        {
            Assert.That(cortado.Resultado, Is.EqualTo(ResultadoDeEnvio.Reintentar), "falla de red: pendiente, nunca carta muerta (K2-7)");
            Assert.That(EnvioConFotos.CuentaIntento(cortado.Resultado) && cortado.Resultado != ResultadoDeEnvio.Rechazada, Is.True);
            Assert.That(_almacen.IntentosDe("fila-1", id)?.Intentos ?? 0, Is.Zero, "el corte no es culpa del adjunto (K2-4)");
            Assert.That(cortado.Detalle, Does.Contain("cancelada por cambio de red"));
            Assert.That(bitacora, Is.EqualTo(new[] { $"red: foto {id} cancelada por cambio de red (0 de {MuestrasJpeg.Sin.Length} bytes)" }));
        });

        var siguiente = await EnvioConFotos.EnviarAsync("fila-1", [id], _almacen, Respuesta, Foto, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(siguiente.Resultado, Is.EqualTo(ResultadoDeEnvio.Aceptada));
            Assert.That(usados, Is.EqualTo(new[] { 1, 2 }), "el pedido siguiente sale por el cliente nuevo");
        });
    }

    [Test]
    [Description("«Reconectando» desde el cambio de red hasta el chequeo de salud bueno, con el estado RedSinServidor de siempre")]
    public void ReconectandoHastaLaSaludBuena()
    {
        var renovador = new RenovadorDeClientes();
        renovador.AlCambiarLaRed(Wifi);
        renovador.AlCambiarLaRed(Datos);

        var estado = TransicionesDeRed.Siguiente(EstadoDeRed.EnLinea, SenalDeRed.CambioDeRed, perfilMedido: true);
        Assert.That(estado, Is.EqualTo(EstadoDeRed.RedSinServidor));
        Assert.That(TransicionesDeRed.MotivoDe(estado, renovador.Reconectando), Is.EqualTo("Reconectando…"));

        // Un chequeo fallido no lo saca: sigue reconectando.
        estado = TransicionesDeRed.Siguiente(estado, SenalDeRed.SaludFalla, perfilMedido: true);
        Assert.That(TransicionesDeRed.MotivoDe(estado, renovador.Reconectando), Is.EqualTo("Reconectando…"));

        estado = TransicionesDeRed.Siguiente(estado, SenalDeRed.SaludOk, perfilMedido: true);
        renovador.AlChequeoBueno();
        Assert.Multiple(() =>
        {
            Assert.That(estado, Is.EqualTo(EstadoDeRed.EnLineaMedida));
            Assert.That(renovador.Reconectando, Is.False);
            Assert.That(TransicionesDeRed.MotivoDe(EstadoDeRed.RedSinServidor, renovador.Reconectando),
                Is.EqualTo(TransicionesDeRed.MotivoDe(EstadoDeRed.RedSinServidor)), "una falla posterior vuelve al texto de siempre");
        });
    }
}
