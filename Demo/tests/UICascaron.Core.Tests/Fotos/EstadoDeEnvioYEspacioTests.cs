using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Fotos;
using UICascaron.Core.Outbox;

namespace UICascaron.Core.Tests.Fotos;

/// <summary>
/// Puente 2.5.0, 02 §2.8 — outbox.items: el estado de cada envío, sus adjuntos desde el paquete (K2-1, K2-8), el recibo
/// de 24 h y sólo el dueño visible (P4). K2-1, respuesta 7 del PO — El aviso de espacio, con un medidor falso.
/// </summary>
[TestFixture]
public class EstadoDeEnvioYEspacioTests
{
    private string _raiz = "";

    [SetUp]
    public void Preparar() => _raiz = Directory.CreateTempSubdirectory("estados-").FullName;

    [TearDown]
    public void Limpiar() => Directory.Delete(_raiz, recursive: true);

    private sealed class MedidorFalso(long? libre) : IMedidorDeEspacio
    {
        public long? LibreBytes() => libre;
    }

    private const long Mb = 1024L * 1024L;
    private const string F1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", F2 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Test]
    [Description("02 §2.8 — pendiente → enviando → enviado; con paquete incompleto la fila sigue Pendiente y se informa pendiente, sin sumar intentos")]
    public void El_paso_de_pendiente_a_enviado()
    {
        Assert.That(EstadosDeEnvio.Desde("k1", "Pendiente", 0, null, null, enviando: false).Estado, Is.EqualTo("pendiente"));
        Assert.That(EstadosDeEnvio.Desde("k1", "Pendiente", 0, null, null, enviando: true).Estado, Is.EqualTo("enviando"));
        // K2-8 — Incompleto: el sincronizador deja la fila Pendiente sin contar intento (EnvioConFotos.CuentaIntento).
        Assert.That(EnvioConFotos.CuentaIntento(ResultadoDeEnvio.Incompleto), Is.False);
        Assert.That(EstadosDeEnvio.Desde("k1", "Pendiente", 0, null, "paquete Incompleto, faltan f2", enviando: false),
            Is.EqualTo(new EstadoDeEnvio("k1", "pendiente", 0)));
        var enviado = EstadosDeEnvio.Desde("k1", "Enviada", 1, 1_700_000_000_000, null, enviando: false);
        Assert.That(enviado, Is.EqualTo(new EstadoDeEnvio("k1", "enviado", 1, 1_700_000_000_000)));
    }

    [Test]
    [Description("02 §2.8 — Rechazada y Error son rechazado con su motivo; EnRevision (K3 3) es enRevision, con su hora y sin motivo")]
    public void Rechazado_con_motivo_y_en_revision()
    {
        Assert.That(EstadosDeEnvio.Desde("k", "Rechazada", 2, null, "422 campo inválido", false),
            Is.EqualTo(new EstadoDeEnvio("k", "rechazado", 2, Motivo: "422 campo inválido")));
        var error = EstadosDeEnvio.Desde("k", "Error", 1, null, null, false);
        Assert.That((error.Estado, error.Motivo), Is.EqualTo(("rechazado", "No se pudo enviar y reintentar no lo arregla")));
        Assert.That(EstadosDeEnvio.Desde("k", "EnRevision", 1, 5, null, false), Is.EqualTo(new EstadoDeEnvio("k", "enRevision", 1, 5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => EstadosDeEnvio.Desde("k", "Otro", 0, null, null, false));
    }

    [Test]
    [Description("02 §2.8 — El recibo de lo enviado y de lo que quedó en revisión dura 24 h; lo que no terminó se ve siempre")]
    public void El_recibo_dura_24_horas()
    {
        var ahora = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        long Hace(double horas) => ahora.AddHours(-horas).ToUnixTimeMilliseconds();
        Assert.That(EstadosDeEnvio.SeVe("Enviada", Hace(23.9), ahora), Is.True);
        Assert.That(EstadosDeEnvio.SeVe("Enviada", Hace(24.1), ahora), Is.False);
        Assert.That(EstadosDeEnvio.SeVe("EnRevision", Hace(24.1), ahora), Is.False);
        Assert.That(EstadosDeEnvio.SeVe("Pendiente", null, ahora), Is.True);
        Assert.That(EstadosDeEnvio.SeVe("Rechazada", null, ahora), Is.True);
    }

    [Test]
    [Description("P4 — outbox.items, con y sin claves, lista sólo las filas del dueño visible")]
    public void Solo_el_dueno_visible_con_y_sin_claves()
    {
        var pedidas = new HashSet<string>(["k1"], StringComparer.Ordinal);
        Assert.That(EstadosDeEnvio.Corresponde("ana", "ana", "k1", null), Is.True);
        Assert.That(EstadosDeEnvio.Corresponde("beto", "ana", "k1", null), Is.False);
        Assert.That(EstadosDeEnvio.Corresponde("ana", "ana", "k2", pedidas), Is.False);
        Assert.That(EstadosDeEnvio.Corresponde("beto", "ana", "k1", pedidas), Is.False);
        Assert.That(EstadosDeEnvio.Corresponde("beto", null, "k1", pedidas), Is.True);
    }

    [Test]
    [Description("K2-1, K2-8 — adjuntos {subidos, faltan} salen de las marcas que deja el paquete; sin adjuntos, no hay campo")]
    public async Task Adjuntos_desde_el_paquete()
    {
        var almacen = new AlmacenDeFotos(_raiz);
        await almacen.GuardarSueltaAsync(F1, MuestrasJpeg.Sin);
        await almacen.GuardarSueltaAsync(F2, MuestrasJpeg.Sin);
        almacen.Asociar("k1", [F1, F2]);
        almacen.MarcarEnviada("k1", F1, conservar: true);   // el paquete ya no nombra f1 en «faltan»

        var adjuntos = EstadosDeEnvio.AdjuntosDe("k1", [F1, F2], almacen, terminada: false)!;
        Assert.That((adjuntos.Subidos, adjuntos.Faltan), Is.EqualTo((new[] { F1 }, new[] { F2 })));
        Assert.That(EstadosDeEnvio.AdjuntosDe("k1", [], almacen, terminada: false), Is.Null);
        // Sin paquete, una enviada borra sus fotos: cuentan como subidas.
        almacen.BorrarEnvio("k1");
        Assert.That(EstadosDeEnvio.AdjuntosDe("k1", [F1, F2], almacen, terminada: true)!.Faltan, Is.Empty);

        var (pendientes, enviadas) = almacen.Ocupado();
        Assert.That((pendientes, enviadas), Is.EqualTo((0L, 0L)));
    }

    [Test]
    [Description("K2-1, respuesta 7 del PO — Debajo del umbral, el aviso fijo; en el umbral o sin medir, nada. Diagnóstico suma lo pendiente y lo guardado")]
    public async Task El_umbral_de_espacio_con_un_medidor_falso()
    {
        Assert.That(AvisoDeEspacio.Evaluar(new MedidorFalso(499 * Mb), 500), Is.EqualTo("Queda poco espacio en el teléfono: enviá lo pendiente"));
        Assert.That(AvisoDeEspacio.Evaluar(new MedidorFalso(500 * Mb), 500), Is.Null);
        Assert.That(AvisoDeEspacio.Evaluar(new MedidorFalso(null), 500), Is.Null);

        var almacen = new AlmacenDeFotos(_raiz);
        var jpeg = MuestrasJpeg.Sin;
        await almacen.GuardarSueltaAsync(F1, jpeg);
        await almacen.GuardarSueltaAsync(F2, jpeg);
        almacen.Asociar("k1", [F1]);
        almacen.MarcarEnviada("k1", F1, conservar: true);
        Assert.That(almacen.Ocupado(), Is.EqualTo(((long)jpeg.Length, (long)jpeg.Length)));
    }

    [Test]
    [Description("Puente 2.5.0 — outbox.items con claves opcionales; outbox.status y outbox.changed suman enviando (y claves), opcionales")]
    public void El_contrato_de_outbox()
    {
        var items = TablaDeMetodos.Buscar("outbox.items")!;
        Assert.That(items.Parametros.Single().Opcional, Is.True);
        Assert.That(TablaDeMetodos.Buscar("outbox.status")!.Respuesta.Single(c => c.Nombre == "enviando").Opcional, Is.True);
        var cambio = TablaDeMetodos.Eventos.Single(e => e.Nombre == "outbox.changed");
        Assert.That(cambio.Parametros.Where(c => c.Nombre is "enviando" or "claves").All(c => c.Opcional), Is.True);
    }
}
