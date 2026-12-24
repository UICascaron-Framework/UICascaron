namespace UICascaron.Core.Configuracion;

/// <summary>El acuse dice si la configuración se aplicó o se rechazó (K2-4).</summary>
public enum EstadoDeAcuse { Aplicada, Rechazada }

/// <summary>
/// ADR-0005 en borrador, K2-4 y K2-5 — El acuse que sube al servidor después de aplicar o de rechazar una
/// configuración. <paramref name="VolverASugeridoIgnorados"/> lleva los id que no se aplicaron porque la pieza 2.2
/// está apagada. <paramref name="Elecciones"/> sólo va con la pieza «eleccionesEnElServidor» encendida y una cuenta
/// en la sesión (respuesta 8 del PO, K2-22); si no, falta.
/// </summary>
public sealed record AcuseDeConfiguracion(
    VersionDeConfiguracion Version,
    EstadoDeAcuse Estado,
    string? Motivo,
    IReadOnlyList<string> ClavesDesconocidas,
    IReadOnlyList<string> ClavesQueNoRigen,
    IReadOnlyList<string> VolverASugeridoAplicados,
    IReadOnlyList<string> VolverASugeridoIgnorados,
    IReadOnlyList<EleccionDelUsuario>? Elecciones);

/// <summary>El último acuse armado y si el cascarón ya confirmó que lo envió.</summary>
public sealed record RegistroDeAcuse(AcuseDeConfiguracion Acuse, bool Enviado);

/// <summary>Pieza 2.2 de la segunda parte — Aviso para el contenido: el administrador devolvió la clave a lo sugerido.</summary>
public sealed record AvisoDeConfiguracion(string Id, string Clave, string Texto, DateTimeOffset Fecha);

/// <summary>
/// ADR-0005 en borrador, K2-3, K2-4 y respuesta 8 del PO — Lo que la configuración en dos capas guarda en el
/// teléfono. La implementación del cascarón es SQLite (tabla «ajustes» aparte de «configuracion»); la de las pruebas,
/// <see cref="AlmacenDeAjustesEnMemoria"/>. Cada método es una escritura completa: el servicio no deja estados a medias.
/// </summary>
public interface IAlmacenDeAjustes
{
    /// <summary>La capa del administrador aplicada (la última válida: sin señal, rige sin vencimiento).</summary>
    CapaDelAdministrador? LeerVigente();
    void GuardarVigente(CapaDelAdministrador capa);

    /// <summary>La capa recibida que espera un punto seguro (K2-3). null = no hay.</summary>
    CapaDelAdministrador? LeerPendiente();
    void GuardarPendiente(CapaDelAdministrador? capa);

    /// <summary>Las elecciones de un dueño, por clave.</summary>
    IReadOnlyDictionary<string, EleccionDelUsuario> LeerElecciones(DuenoDeElecciones dueno);
    void GuardarEleccion(DuenoDeElecciones dueno, EleccionDelUsuario eleccion);

    /// <summary>Pieza 2.2 — Borra la fila «usuario» de la clave de todos los dueños del equipo.</summary>
    void BorrarEleccionDeTodos(string clave);

    /// <summary>Los id de «volver a lo sugerido» ya aplicados (una sola vez por id).</summary>
    bool VolverASugeridoYaAplicado(string id);
    void MarcarVolverASugerido(string id);

    RegistroDeAcuse? LeerAcuse();
    void GuardarAcuse(RegistroDeAcuse registro);

    IReadOnlyList<AvisoDeConfiguracion> LeerAvisos();
    void AgregarAviso(AvisoDeConfiguracion aviso);
    void BorrarAvisos();
}

/// <summary>El almacén en memoria, para las pruebas y para un cascarón sin base.</summary>
public sealed class AlmacenDeAjustesEnMemoria : IAlmacenDeAjustes
{
    private readonly Dictionary<string, Dictionary<string, EleccionDelUsuario>> _elecciones = new(StringComparer.Ordinal);
    private readonly HashSet<string> _volverAplicados = new(StringComparer.Ordinal);
    private readonly List<AvisoDeConfiguracion> _avisos = [];
    private CapaDelAdministrador? _vigente;
    private CapaDelAdministrador? _pendiente;
    private RegistroDeAcuse? _acuse;

    public CapaDelAdministrador? LeerVigente() => _vigente;
    public void GuardarVigente(CapaDelAdministrador capa) => _vigente = capa;
    public CapaDelAdministrador? LeerPendiente() => _pendiente;
    public void GuardarPendiente(CapaDelAdministrador? capa) => _pendiente = capa;

    public IReadOnlyDictionary<string, EleccionDelUsuario> LeerElecciones(DuenoDeElecciones dueno) =>
        _elecciones.TryGetValue(dueno.Clave, out var d) ? new Dictionary<string, EleccionDelUsuario>(d) : new Dictionary<string, EleccionDelUsuario>();

    public void GuardarEleccion(DuenoDeElecciones dueno, EleccionDelUsuario eleccion)
    {
        if (!_elecciones.TryGetValue(dueno.Clave, out var d)) _elecciones[dueno.Clave] = d = new(StringComparer.Ordinal);
        d[eleccion.Clave] = eleccion;
    }

    public void BorrarEleccionDeTodos(string clave)
    {
        foreach (var d in _elecciones.Values) d.Remove(clave);
    }

    public bool VolverASugeridoYaAplicado(string id) => _volverAplicados.Contains(id);
    public void MarcarVolverASugerido(string id) => _volverAplicados.Add(id);
    public RegistroDeAcuse? LeerAcuse() => _acuse;
    public void GuardarAcuse(RegistroDeAcuse registro) => _acuse = registro;
    public IReadOnlyList<AvisoDeConfiguracion> LeerAvisos() => [.. _avisos];
    public void AgregarAviso(AvisoDeConfiguracion aviso) => _avisos.Add(aviso);
    public void BorrarAvisos() => _avisos.Clear();
}
