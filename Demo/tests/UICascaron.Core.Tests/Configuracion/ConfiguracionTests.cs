using System.Text.Json;
using UICascaron.Core.Configuracion;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Core.Tests.Configuracion;

/// <summary>ADR-0005 en borrador — Una prueba por regla de la configuración en dos capas (K2-1 a K2-22).</summary>
[TestFixture]
public class ConfiguracionTests
{
    private static readonly VersionSemantica App = VersionSemantica.Parse("1.0.0");
    private AlmacenDeAjustesEnMemoria _almacen = null!;
    private DuenoDeElecciones _dueno = null!;

    [SetUp]
    public void Preparar()
    {
        _almacen = new AlmacenDeAjustesEnMemoria();
        _dueno = DuenoDeElecciones.Instalacion("inst-1");
    }

    private ServicioDeConfiguracion Servicio(EsquemaDeAjustes? esquema = null) =>
        new(esquema ?? EsquemaDeAjustes.Demo(App), _almacen, () => _dueno);

    private static JsonElement J(object valor) => JsonSerializer.SerializeToElement(valor);

    private static CapaDelAdministrador Capa(long numero, params AjusteDelAdministrador[] ajustes) =>
        new(new(1, numero), ajustes);

    private static AjusteDelAdministrador Fijo(string clave, object valor, string motivo = "Política del área") =>
        new(clave, J(valor), ModoDelAdministrador.Fijo, motivo);

    private static AjusteDelAdministrador Sugerido(string clave, object valor) =>
        new(clave, J(valor), ModoDelAdministrador.Sugerido, "Recomendado");

    private static EsquemaDeAjustes Esquema(bool volver, bool enServidor) => EsquemaDeAjustes.Leer($$"""
        { "volverASugerido": {{(volver ? "true" : "false")}}, "eleccionesEnElServidor": {{(enServidor ? "true" : "false")}},
          "ajustes": [
            { "clave": "sync.red", "tipo": "opcion", "opciones": ["solo_wifi", "cualquiera"], "defecto": "solo_wifi", "fijable": true, "versionDeAlta": "1.0.0" },
            { "clave": "ui.tema", "tipo": "opcion", "opciones": ["sistema", "oscuro"], "defecto": "sistema", "libre": true, "versionDeAlta": "1.0.0" },
            { "clave": "vieja", "tipo": "bool", "defecto": false, "fijable": true, "versionDeAlta": "0.1.0", "versionDeRetiro": "1.0.0" }
          ] }
        """, App);

    // K2-1: fijo > elección del usuario > sugerido > defecto.
    [TestCase(true, true, true, ModoDeAjuste.Fijo, "cualquiera")]
    [TestCase(false, true, true, ModoDeAjuste.Usuario, "sistema")]
    [TestCase(false, false, true, ModoDeAjuste.Sugerido, "solo_wifi")]
    [TestCase(false, false, false, ModoDeAjuste.Defecto, "solo_wifi")]
    [TestCase(true, false, false, ModoDeAjuste.Fijo, "cualquiera")]
    public void Precedencia_en_tabla(bool fijo, bool eleccion, bool sugerido, ModoDeAjuste modo, string valor)
    {
        var ajustes = new List<AjusteDelAdministrador>();
        if (fijo) ajustes.Add(Fijo("sync.red", "cualquiera"));
        if (sugerido) ajustes.Add(Sugerido("sync.red", "solo_wifi"));
        var elecciones = new Dictionary<string, EleccionDelUsuario>();
        if (eleccion) elecciones["sync.red"] = new("sync.red", J("sistema"), DateTimeOffset.UnixEpoch);

        var r = ResolucionDeAjustes.Resolver(EsquemaDeAjustes.Demo(App), Capa(1, [.. ajustes]), elecciones).Buscar("sync.red")!;

        Assert.That(r.Modo, Is.EqualTo(modo));
        Assert.That(r.Valor.GetString(), Is.EqualTo(valor));
    }

    [Test] // K2-3: un fijo sobre una clave no fijable no rige y sale en el acuse.
    public void Fijo_sobre_no_fijable_no_rige()
    {
        var r = ResolucionDeAjustes.Resolver(EsquemaDeAjustes.Demo(App), Capa(1, Fijo("ui.tema", "oscuro")), new Dictionary<string, EleccionDelUsuario>());
        Assert.That(r.Buscar("ui.tema")!.Modo, Is.EqualTo(ModoDeAjuste.Defecto));
        Assert.That(r.ClavesQueNoRigen, Is.EqualTo(new[] { "ui.tema" }));
    }

    [Test] // K2-5: una clave que la app no conoce, o que ya se retiró en esta versión, se ignora y se informa.
    public void Clave_desconocida_y_retirada_se_informan()
    {
        var r = ResolucionDeAjustes.Resolver(Esquema(true, false), Capa(1, Fijo("x.nueva", true), Fijo("vieja", true)), new Dictionary<string, EleccionDelUsuario>());
        Assert.That(r.ClavesDesconocidas, Is.EqualTo(new[] { "x.nueva", "vieja" }));
        Assert.That(r.Buscar("vieja"), Is.Null);
    }

    [Test] // K2-1: el sugerido no pisa una elección del usuario.
    public void Sugerido_no_pisa_la_eleccion()
    {
        var s = Servicio();
        Assert.That(s.Fijar("sync.red", J("cualquiera")).Exito);
        s.Recibir(Capa(1, Sugerido("sync.red", "solo_wifi")));
        s.AplicarPendiente();
        var r = s.Obtener(["sync.red"]).Ajustes.Single();
        Assert.That((r.Modo, r.Valor.GetString()), Is.EqualTo((ModoDeAjuste.Usuario, "cualquiera")));
    }

    [Test] // K2-7 y respuesta del PO: con el acceso cerrado sólo quedan las libres (tema, letra, idioma).
    public void Acceso_cerrado_deja_solo_las_libres()
    {
        var s = Servicio();
        s.Recibir(Capa(1, Fijo(EsquemaDeAjustes.ClaveDeAcceso, EsquemaDeAjustes.AccesoCerrada)));
        s.AplicarPendiente();

        var red = s.Fijar("sync.red", J("cualquiera"));
        Assert.That((red.CodigoDeError, red.Motivo), Is.EqualTo(((int?)CodigosDeError.AjusteFijo, ServicioDeConfiguracion.MotivoCerrada)));
        Assert.That(s.Fijar("ui.tema", J("oscuro")).Exito);
        Assert.That(s.Obtener().Acceso, Is.EqualTo(EsquemaDeAjustes.AccesoCerrada));
    }

    [Test] // K2-6: config.set sobre un fijo devuelve AjusteFijo con el motivo del administrador.
    public void Set_sobre_un_fijo()
    {
        var s = Servicio();
        s.Recibir(Capa(1, Fijo("sync.red", "cualquiera", "Plan de datos")));
        s.AplicarPendiente();
        var r = s.Fijar("sync.red", J("solo_wifi"));
        Assert.That((r.CodigoDeError, r.Motivo), Is.EqualTo(((int?)CodigosDeError.AjusteFijo, "Plan de datos")));
    }

    [Test] // K2-7: config.acceso sólo lo define el administrador.
    public void Set_sobre_config_acceso()
    {
        var r = Servicio().Fijar(EsquemaDeAjustes.ClaveDeAcceso, J(EsquemaDeAjustes.AccesoCerrada));
        Assert.That((r.CodigoDeError, r.Motivo), Is.EqualTo(((int?)CodigosDeError.AjusteFijo, ServicioDeConfiguracion.MotivoAcceso)));
    }

    [Test] // K2-5: clave desconocida y valor inválido en config.set.
    public void Set_desconocido_e_invalido()
    {
        var s = Servicio();
        Assert.That(s.Fijar("no.existe", J(true)).CodigoDeError, Is.EqualTo(CodigosDeError.AjusteDesconocido));
        Assert.That(s.Fijar("sync.red", J("satelital")).CodigoDeError, Is.EqualTo(CodigosDeError.ValorInvalido));
    }

    [Test] // K2-4: versión menor se rechaza, igual no hace nada, una época mayor gana aunque el número sea menor.
    public void Versiones_menor_igual_y_epoca_mayor()
    {
        var s = Servicio();
        s.Recibir(new(new(1, 5), [Sugerido("sync.red", "cualquiera")]));
        s.AplicarPendiente();

        Assert.That(s.Recibir(new(new(1, 4), [Sugerido("sync.red", "solo_wifi")])), Is.EqualTo(ResultadoDeRecepcion.Rechazada));
        Assert.That(s.AcusePendiente()!.Motivo, Is.EqualTo(ServicioDeConfiguracion.MotivoVersionMenor));
        Assert.That(s.Recibir(new(new(1, 5), [Sugerido("sync.red", "cualquiera")])), Is.EqualTo(ResultadoDeRecepcion.Igual));
        Assert.That(s.Recibir(new(new(2, 1), [Sugerido("sync.red", "solo_wifi")])), Is.EqualTo(ResultadoDeRecepcion.Pendiente));
        Assert.That(s.Obtener().Version, Is.EqualTo(new VersionDeConfiguracion(1, 5)), "lo pendiente no rige hasta el punto seguro");
        Assert.That(s.AplicarPendiente()!.Version, Is.EqualTo(new VersionDeConfiguracion(2, 1)));
    }

    [Test] // K2-4: una capa sin ajustes tiene que decir vacia = true.
    public void Vacia_sin_bandera_se_rechaza()
    {
        var s = Servicio();
        Assert.That(s.Recibir(new(new(1, 1), [])), Is.EqualTo(ResultadoDeRecepcion.Rechazada));
        Assert.That(s.AcusePendiente()!.Motivo, Is.EqualTo(ServicioDeConfiguracion.MotivoVaciaSinBandera));
        Assert.That(s.Recibir(new(new(1, 1), [], Vacia: true)), Is.EqualTo(ResultadoDeRecepcion.Pendiente));
    }

    [Test] // K2-10 y pieza 2.2: volver a lo sugerido borra la elección una sola vez y deja un aviso.
    public void Volver_a_lo_sugerido_una_sola_vez()
    {
        var s = Servicio();
        s.Fijar("sync.red", J("cualquiera"));
        s.Recibir(Capa(1, Sugerido("sync.red", "solo_wifi")) with { VolverASugerido = [new("v-1", "sync.red")] });
        s.AplicarPendiente();
        Assert.That(s.Obtener(["sync.red"]).Ajustes.Single().Modo, Is.EqualTo(ModoDeAjuste.Sugerido));
        Assert.That(s.Obtener().Avisos.Select(a => a.Id), Is.EqualTo(new[] { "v-1" }));
        Assert.That(s.AcusePendiente()!.VolverASugeridoAplicados, Is.EqualTo(new[] { "v-1" }));

        s.Fijar("sync.red", J("cualquiera"));
        s.Recibir(Capa(2, Sugerido("sync.red", "solo_wifi")) with { VolverASugerido = [new("v-1", "sync.red")] });
        s.AplicarPendiente();
        Assert.That(s.Obtener(["sync.red"]).Ajustes.Single().Modo, Is.EqualTo(ModoDeAjuste.Usuario), "el mismo pedido no se repite");
    }

    [Test] // K2-10: con la pieza apagada el pedido se ignora y se informa.
    public void Volver_a_lo_sugerido_con_la_pieza_apagada()
    {
        var s = Servicio(Esquema(volver: false, enServidor: false));
        s.Fijar("sync.red", J("cualquiera"));
        s.Recibir(Capa(1, Sugerido("sync.red", "solo_wifi")) with { VolverASugerido = [new("v-1", "sync.red")] });
        s.AplicarPendiente();
        Assert.That(s.Obtener(["sync.red"]).Ajustes.Single().Modo, Is.EqualTo(ModoDeAjuste.Usuario));
        Assert.That(s.AcusePendiente()!.VolverASugeridoIgnorados, Is.EqualTo(new[] { "v-1" }));
    }

    [Test] // K2-20: las elecciones son de la cuenta; sin cuenta, de la instalación.
    public void Elecciones_por_cuenta_y_sin_cuenta()
    {
        var s = Servicio();
        _dueno = DuenoDeElecciones.Cuenta("ana");
        s.Fijar("ui.tema", J("oscuro"));
        _dueno = DuenoDeElecciones.Instalacion("inst-1");
        Assert.That(s.Obtener(["ui.tema"]).Ajustes.Single().Modo, Is.EqualTo(ModoDeAjuste.Defecto));
        _dueno = DuenoDeElecciones.Cuenta("ana");
        Assert.That(s.Obtener(["ui.tema"]).Ajustes.Single().Valor.GetString(), Is.EqualTo("oscuro"));
    }

    [Test] // K2-22: con eleccionesEnElServidor apagada las elecciones no suben en el acuse.
    public void Elecciones_en_el_servidor_apagada_no_suben()
    {
        _dueno = DuenoDeElecciones.Cuenta("ana");
        var s = Servicio(Esquema(volver: true, enServidor: false));
        s.Fijar("ui.tema", J("oscuro"));
        s.Recibir(Capa(1, Sugerido("sync.red", "cualquiera")));
        s.AplicarPendiente();
        Assert.That(s.AcusePendiente()!.Elecciones, Is.Null);
    }

    [Test] // K2-22: encendida, suben con cuenta y bajan las de la cuenta si son más nuevas.
    public void Elecciones_en_el_servidor_encendida_suben_y_bajan()
    {
        _dueno = DuenoDeElecciones.Cuenta("ana");
        var s = Servicio(Esquema(volver: true, enServidor: true));
        s.Recibir(Capa(1, Sugerido("sync.red", "cualquiera")) with
        {
            EleccionesDeLaCuenta = [new("ui.tema", J("oscuro"), DateTimeOffset.UtcNow.AddMinutes(-1))]
        });
        s.AplicarPendiente();
        Assert.That(s.Obtener(["ui.tema"]).Ajustes.Single().Valor.GetString(), Is.EqualTo("oscuro"));
        Assert.That(s.AcusePendiente()!.Elecciones!.Select(e => e.Clave), Is.EqualTo(new[] { "ui.tema" }));
    }

    [Test] // K2-12: el acuse queda pendiente hasta confirmar el envío; un rechazo repetido no arma otro.
    public void Acuse_pendiente_confirmado_y_rechazo_repetido()
    {
        var s = Servicio();
        s.Recibir(Capa(3, Sugerido("sync.red", "cualquiera"), Fijo("x.nueva", 1)));
        var cambio = s.AplicarPendiente()!;
        Assert.That(cambio.Claves, Is.EqualTo(new[] { "sync.red" }));
        var acuse = s.AcusePendiente()!;
        Assert.That((acuse.Estado, acuse.ClavesDesconocidas.Single()), Is.EqualTo((EstadoDeAcuse.Aplicada, "x.nueva")));

        s.ConfirmarAcuseEnviado(new(1, 3));
        Assert.That(s.AcusePendiente(), Is.Null);

        s.Recibir(Capa(2, Sugerido("sync.red", "solo_wifi")));
        s.ConfirmarAcuseEnviado(new(1, 2));
        s.Recibir(Capa(2, Sugerido("sync.red", "solo_wifi")));
        Assert.That(s.AcusePendiente(), Is.Null, "el mismo rechazo no vuelve a subir");
    }

    [Test] // Forma en el cable de la bajada del receptor.
    public void Mensajes_leen_la_capa_del_receptor()
    {
        using var doc = JsonDocument.Parse("""
            { "version": { "epoca": 2, "numero": 7 }, "vacia": false,
              "ajustes": [ { "clave": "sync.red", "valor": "cualquiera", "modo": "fijo", "motivo": "Plan" },
                           { "clave": "ui.tema", "valor": "oscuro", "modo": "raro" } ],
              "volverASugerido": [ { "id": "v-9", "clave": "sync.red" } ],
              "eleccionesDeLaCuenta": [ { "clave": "ui.tema", "valor": "oscuro", "fecha": "2026-12-01T10:00:00+00:00" } ] }
            """);
        var capa = MensajesDelReceptor.LeerCapa(doc.RootElement);
        Assert.That(capa.Version, Is.EqualTo(new VersionDeConfiguracion(2, 7)));
        Assert.That(capa.Ajustes.Single().Motivo, Is.EqualTo("Plan"));
        Assert.That(capa.VolverASugerido!.Single().Id, Is.EqualTo("v-9"));
        Assert.That(capa.EleccionesDeLaCuenta!.Single().Fecha.Day, Is.EqualTo(1));
        Assert.Throws<FormatException>(() => MensajesDelReceptor.LeerCapa(JsonDocument.Parse("{}").RootElement));
    }

    [Test] // Forma en el cable del acuse.
    public void Mensajes_escriben_el_acuse()
    {
        var acuse = new AcuseDeConfiguracion(new(1, 3), EstadoDeAcuse.Rechazada, "version_menor", ["x"], [], [], [], null);
        var o = MensajesDelReceptor.EscribirAcuse(acuse, "inst-1", null);
        Assert.That(o["estado"]!.GetValue<string>(), Is.EqualTo("rechazada"));
        Assert.That(o["version"]!["numero"]!.GetValue<long>(), Is.EqualTo(3));
        Assert.That(o.ContainsKey("cuenta") || o.ContainsKey("elecciones"), Is.False);
    }
}
