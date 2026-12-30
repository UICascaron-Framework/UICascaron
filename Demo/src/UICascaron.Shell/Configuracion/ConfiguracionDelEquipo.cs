using System.Text.Json;
using System.Threading.Channels;
using UICascaron.Core.Auth;
using UICascaron.Core.Configuracion;
using UICascaron.Core.Contracts;
using UICascaron.Core.Red;
using UICascaron.Shell.Bridge;
using UICascaron.Shell.Data;
using UICascaron.Shell.Red;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Configuracion;

/// <summary>
/// ADR-0005 — La persistencia del núcleo sobre la tabla «ajustes». Las lecturas salen de una copia en memoria
/// cargada al arrancar; las escrituras se encolan en orden y se aplican de a una (la interfaz del núcleo es sincrónica y
/// el puente no espera al disco). Filas: («admin», vigente|pendiente|acuse), («volver», id), («aviso», id) y
/// (dueño, clave) para las elecciones, con dueño «cuenta:…» o «instalacion:…» (respuesta 8 del PO).
/// </summary>
public sealed class AlmacenDeAjustesSqlite : IAlmacenDeAjustes
{
    private const string Admin = "admin", Volver = "volver", Aviso = "aviso";
    private static readonly JsonSerializerOptions Opciones = new(JsonSerializerDefaults.Web);
    private readonly IDb _db;
    private readonly Dictionary<(string Dueno, string Clave), string> _filas = [];
    private readonly Lock _cerrojo = new();
    private readonly Channel<Func<Task>> _escrituras = Channel.CreateUnbounded<Func<Task>>(new() { SingleReader = true });

    private AlmacenDeAjustesSqlite(IDb db, IEnumerable<FilaDeAjuste> filas)
    {
        _db = db;
        foreach (var f in filas) _filas[(f.Dueno, f.Clave)] = f.Valor;
        _ = Task.Run(EscribirEnOrdenAsync);
    }

    public static async Task<AlmacenDeAjustesSqlite> CargarAsync(IDb db, CancellationToken ct = default) =>
        new(db, await db.ListarAjustesAsync(ct));

    public CapaDelAdministrador? LeerVigente() => Leer<CapaDelAdministrador>(Admin, "vigente");
    public void GuardarVigente(CapaDelAdministrador capa) => Guardar(Admin, "vigente", capa);
    public CapaDelAdministrador? LeerPendiente() => Leer<CapaDelAdministrador>(Admin, "pendiente");
    public void GuardarPendiente(CapaDelAdministrador? capa) => Guardar(Admin, "pendiente", capa);
    public RegistroDeAcuse? LeerAcuse() => Leer<RegistroDeAcuse>(Admin, "acuse");
    public void GuardarAcuse(RegistroDeAcuse registro) => Guardar(Admin, "acuse", registro);

    public IReadOnlyDictionary<string, EleccionDelUsuario> LeerElecciones(DuenoDeElecciones dueno)
    {
        lock (_cerrojo)
            return _filas.Where(f => f.Key.Dueno == dueno.Clave)
                .ToDictionary(f => f.Key.Clave, f => JsonSerializer.Deserialize<EleccionDelUsuario>(f.Value, Opciones)!);
    }

    public void GuardarEleccion(DuenoDeElecciones dueno, EleccionDelUsuario eleccion) => Guardar(dueno.Clave, eleccion.Clave, eleccion);

    public void BorrarEleccionDeTodos(string clave)
    {
        lock (_cerrojo)
            foreach (var k in _filas.Keys.Where(k => k.Clave == clave && (k.Dueno.StartsWith("cuenta:") || k.Dueno.StartsWith("instalacion:"))).ToList())
                _filas.Remove(k);
        _escrituras.Writer.TryWrite(() => _db.BorrarEleccionesDeClaveAsync(clave));
    }

    public bool VolverASugeridoYaAplicado(string id) { lock (_cerrojo) return _filas.ContainsKey((Volver, id)); }
    public void MarcarVolverASugerido(string id) => Guardar(Volver, id, true);

    public IReadOnlyList<AvisoDeConfiguracion> LeerAvisos()
    {
        lock (_cerrojo)
            return [.. _filas.Where(f => f.Key.Dueno == Aviso).Select(f => JsonSerializer.Deserialize<AvisoDeConfiguracion>(f.Value, Opciones)!).OrderBy(a => a.Fecha)];
    }

    public void AgregarAviso(AvisoDeConfiguracion aviso) => Guardar(Aviso, aviso.Id, aviso);

    public void BorrarAvisos()
    {
        List<string> ids;
        lock (_cerrojo) ids = [.. _filas.Keys.Where(k => k.Dueno == Aviso).Select(k => k.Clave)];
        foreach (var id in ids) Guardar<object>(Aviso, id, null);
    }

    private T? Leer<T>(string dueno, string clave) where T : class
    {
        lock (_cerrojo)
            return _filas.TryGetValue((dueno, clave), out var json) ? JsonSerializer.Deserialize<T>(json, Opciones) : null;
    }

    private void Guardar<T>(string dueno, string clave, T? valor)
    {
        var json = valor is null ? null : JsonSerializer.Serialize(valor, Opciones);
        lock (_cerrojo)
        {
            if (json is null) _filas.Remove((dueno, clave));
            else _filas[(dueno, clave)] = json;
        }
        _escrituras.Writer.TryWrite(() => _db.GuardarAjusteAsync(dueno, clave, json));
    }

    private async Task EscribirEnOrdenAsync()
    {
        await foreach (var escritura in _escrituras.Reader.ReadAllAsync())
        {
            try { await escritura(); }
            catch (Exception ex) { Bitacora.Log("ajustes: no se pudo guardar: " + ex.Message); }
        }
    }
}

/// <summary>
/// ADR-0005 — La configuración de este equipo en el cascarón: lee el esquema de la app al arrancar, decide el
/// dueño de las elecciones (la cuenta de la sesión vigente o, sin cuenta, la instalación: respuesta 8 del PO) y corre el
/// punto seguro (K2-2): al arrancar, al volver al frente y al terminar una ronda de sincronización, nunca a mitad de
/// una subida. La consulta va en esos contactos, aun con la sincronización automática apagada, sin contactos de fondo
/// nuevos.
/// </summary>
public sealed class ConfiguracionDelEquipo(
    IDb db, IdentidadDelDispositivo identidad, ISesionDelUsuario sesion, ClienteDelReceptor cliente,
    EmisorDeEventos emisor, IMonitorDeRed red)
{
    /// <summary>El esquema de ajustes, archivo de la app (Resources/Raw).</summary>
    public const string ArchivoDelEsquema = "ajustes.json";

    private readonly SemaphoreSlim _unPunto = new(1, 1);
    private string _instalacion = "";
    private string? _duenoAnterior;

    /// <summary>
    /// Se aplicó una configuración nueva o cambió el dueño de las elecciones: el trabajo de fondo vuelve a tomar
    /// <c>sync.segundoPlano</c> (D2) en ese momento, sin esperar a la pasada siguiente.
    /// </summary>
    public event Action? Aplicada;

    /// <summary>null hasta que <see cref="IniciarAsync"/> termina.</summary>
    public ServicioDeConfiguracion? Servicio { get; private set; }

    public async Task IniciarAsync()
    {
        _instalacion = await identidad.ObtenerAsync();
        await using var flujo = await FileSystem.OpenAppPackageFileAsync(ArchivoDelEsquema);
        using var lector = new StreamReader(flujo);
        var esquema = EsquemaDeAjustes.Leer(await lector.ReadToEndAsync(), VersionSemantica.Parse(AppInfo.VersionString));
        var almacen = await AlmacenDeAjustesSqlite.CargarAsync(db);
        Servicio = new ServicioDeConfiguracion(esquema, almacen, Dueno);
        _duenoAnterior = Dueno().Clave;
        sesion.Cambio += _ => AlCambiarLaSesion();
        AplicarTema();
    }

    /// <summary>El PO, 20/12/2026 (pregunta 5) — El tema resuelto (ui.tema) en las pantallas nativas y las barras.</summary>
    public void AplicarTema() => Estilo.TemaDelCascaron.Aplicar(Estilo.TemaDelCascaron.Resolver(Servicio),
        script => emisor.EvaluarDelKit("tema en vivo", script));

    /// <summary>Respuesta 8 del PO — Las elecciones son de la cuenta de la sesión; sin cuenta, de la instalación.</summary>
    public DuenoDeElecciones Dueno() =>
        sesion.DuenoVisible is { } cuenta ? DuenoDeElecciones.Cuenta(cuenta) : DuenoDeElecciones.Instalacion(_instalacion);

    /// <summary>Entrar o salir con otra cuenta cambia el dueño: el contenido recibe config.changed con todas las claves.</summary>
    private void AlCambiarLaSesion()
    {
        if (Servicio is not { } s || Dueno().Clave == _duenoAnterior) return;
        _duenoAnterior = Dueno().Clave;
        var r = s.Obtener();
        if (r.Version is { } v) Emitir(new CambioDeConfiguracion([.. r.Ajustes.Select(a => a.Clave)], v));
        else emisor.Emitir("config.changed", new { claves = r.Ajustes.Select(a => a.Clave).ToArray() });
        AplicarTema();
        Aplicada?.Invoke();
    }

    /// <summary>K2-2 — Baja la configuración, la aplica y sube el acuse. Nunca se superpone consigo mismo.</summary>
    public async Task PuntoSeguroAsync(string momento, CancellationToken ct = default)
    {
        if (Servicio is not { } s || !await _unPunto.WaitAsync(0, ct)) return;
        try
        {
            if (red.Actual.ConServidor)
            {
                var token = await TokenAsync(ct);
                var cuenta = Dueno() is { EsCuenta: true } d ? d.Id : null;
                var (capa, detalle) = await cliente.BajarConfiguracionAsync(_instalacion, cuenta, token, ct);
                Bitacora.Log($"configuración ({momento}): {detalle}");
                if (capa is not null) s.Recibir(capa);
            }
            if (s.AplicarPendiente() is { } cambio)
            {
                Emitir(cambio);
                Aplicada?.Invoke();
            }

            if (red.Actual.ConServidor && s.AcusePendiente() is { } acuse)
            {
                var cuenta = Dueno() is { EsCuenta: true } d ? d.Id : null;
                var (enviado, _) = await cliente.EnviarAcuseDeConfiguracionAsync(
                    MensajesDelReceptor.EscribirAcuse(acuse, _instalacion, cuenta), await TokenAsync(ct), ct);
                if (enviado) s.ConfirmarAcuseEnviado(acuse.Version);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Bitacora.Log($"configuración ({momento}): {ex.Message}");
        }
        finally
        {
            _unPunto.Release();
        }
    }

    private void Emitir(CambioDeConfiguracion cambio)
    {
        MainThread.BeginInvokeOnMainThread(() => emisor.Emitir("config.changed",
            new { claves = cambio.Claves, version = new { epoca = cambio.Version.Epoca, numero = cambio.Version.Numero } }));
        AplicarTema();
    }

    private async Task<string?> TokenAsync(CancellationToken ct)
    {
        try { return await sesion.ObtenerAccessTokenAsync(ct); }
        catch (Exception) { return null; }
    }
}

/// <summary>Puente 2.5 — config.get y config.set (ADR-0005, §2, configuración en dos capas).</summary>
public sealed class AtencionDeConfiguracion(ConfiguracionDelEquipo equipo)
{
    public static bool Atiende(string metodo) => metodo is "config.get" or "config.set";

    public Task<object> ResolverAsync(string metodo, JsonElement p, CancellationToken ct)
    {
        var s = equipo.Servicio ?? throw new InvalidOperationException("La configuración todavía no se cargó.");
        if (metodo == "config.get")
        {
            var claves = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("claves", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : null;
            var r = s.Obtener(claves);
            return Task.FromResult<object>(new
            {
                ajustes = r.Ajustes.Select(Ajuste).ToArray(),
                version = r.Version is { } v ? new { epoca = v.Epoca, numero = v.Numero } : null,
                acceso = r.Acceso,
                avisos = r.Avisos.Select(a => new { id = a.Id, clave = a.Clave, texto = a.Texto, fecha = a.Fecha }).ToArray(),
            });
        }
        var resultado = s.Fijar(p.GetProperty("clave").GetString() ?? "", p.GetProperty("valor"));
        if (!resultado.Exito) throw new ExcepcionDeAjuste(resultado.CodigoDeError!.Value, resultado.Mensaje ?? "", resultado.Motivo);
        equipo.AplicarTema();   // el cambio desde Ajustes se ve también en las pantallas nativas, sin reiniciar
        return Task.FromResult<object>(new { ajuste = Ajuste(resultado.Ajuste!) });
    }

    private static object Ajuste(AjusteResuelto a) =>
        new { clave = a.Clave, valor = a.Valor, modo = a.ModoEnElPuente, motivo = a.Motivo, fecha = a.Fecha, libre = a.Libre };
}

/// <summary>AjusteFijo (-32008), AjusteDesconocido (-32009) o ValorInvalido (-32010), con data.motivo cuando lo hay.</summary>
public sealed class ExcepcionDeAjuste(int codigo, string mensaje, string? motivo) : Exception(mensaje)
{
    public int Codigo { get; } = codigo;
    public string? Motivo { get; } = motivo;
}
