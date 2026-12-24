using System.Text.Json;
using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Core.Configuracion;

/// <summary>Qué pasó con una configuración recibida (K2-3, K2-4).</summary>
public enum ResultadoDeRecepcion
{
    /// <summary>Quedó pendiente hasta el próximo punto seguro.</summary>
    Pendiente,
    /// <summary>Es la misma versión que ya rige o que ya espera: no hace nada ni genera un acuse nuevo.</summary>
    Igual,
    /// <summary>Se rechazó: sigue rigiendo la última válida y el rechazo sale en el acuse.</summary>
    Rechazada
}

/// <summary>Lo que lleva el evento config.changed: las claves cuyo valor, modo o motivo cambió, y la versión aplicada.</summary>
public sealed record CambioDeConfiguracion(IReadOnlyList<string> Claves, VersionDeConfiguracion Version);

/// <summary>La respuesta de config.get. <paramref name="Version"/> falta si nunca se aplicó una configuración.</summary>
public sealed record RespuestaDeConfiguracion(
    IReadOnlyList<AjusteResuelto> Ajustes, VersionDeConfiguracion? Version, string Acceso, IReadOnlyList<AvisoDeConfiguracion> Avisos);

/// <summary>
/// La respuesta de config.set: el ajuste que rige después, o el error del puente (<see cref="CodigosDeError.AjusteFijo"/>,
/// <see cref="CodigosDeError.AjusteDesconocido"/> o <see cref="CodigosDeError.ValorInvalido"/>) con su motivo y el texto para mostrar.
/// </summary>
public sealed record ResultadoDeFijar(AjusteResuelto? Ajuste, int? CodigoDeError, string? Motivo, string? Mensaje)
{
    public bool Exito => CodigoDeError is null;
    internal static ResultadoDeFijar Ok(AjusteResuelto a) => new(a, null, null, null);
    internal static ResultadoDeFijar Error(int codigo, string? motivo, string mensaje) => new(null, codigo, motivo, mensaje);
}

/// <summary>
/// ADR-0005 en borrador (K2-1, K2-3, K2-4, K2-5, K2-13, K2-15) y respuestas 8 y 9 del PO — La configuración en dos
/// capas, sin MAUI. Es el punto de entrada del cascarón: <see cref="Recibir"/> cuando baja la capa del administrador,
/// <see cref="AplicarPendiente"/> en un punto seguro (al arrancar, al volver al frente o al terminar una ronda de
/// sincronización) y, si devuelve un cambio, el evento config.changed; <see cref="Obtener"/> y <see cref="Fijar"/>
/// atienden config.get y config.set; <see cref="AcusePendiente"/> y <see cref="ConfirmarAcuseEnviado"/>, el acuse.
/// </summary>
/// <param name="duenoActual">El dueño de las elecciones ahora: la cuenta de la sesión o la instalación (K2-21).</param>
public sealed class ServicioDeConfiguracion(
    EsquemaDeAjustes esquema, IAlmacenDeAjustes almacen, Func<DuenoDeElecciones> duenoActual, TimeProvider? reloj = null)
{
    public const string MotivoCerrada = "configuracion_cerrada";
    public const string MotivoAcceso = "solo_administrador";
    public const string MotivoVersionMenor = "version_menor";
    public const string MotivoVaciaSinBandera = "vacia_sin_bandera";

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;

    public EsquemaDeAjustes Esquema => esquema;

    /// <summary>
    /// K2-4 y K2-3 — Recibe la capa del administrador. Se rechaza la de versión menor que la última aplicada y la que
    /// viene sin ajustes y sin vacia = true; la igual no hace nada (la misma configuración baja en cada contacto); si
    /// no, queda pendiente hasta <see cref="AplicarPendiente"/>. Un rechazo repetido de la misma versión no arma otro acuse.
    /// </summary>
    public ResultadoDeRecepcion Recibir(CapaDelAdministrador capa)
    {
        var vigente = almacen.LeerVigente();
        if (capa.Ajustes.Count == 0 && !capa.Vacia) return Rechazar(capa.Version, MotivoVaciaSinBandera);
        if (vigente is not null && capa.Version.CompareTo(vigente.Version) < 0) return Rechazar(capa.Version, MotivoVersionMenor);

        var pendiente = almacen.LeerPendiente();
        if ((pendiente ?? vigente)?.Version == capa.Version) return ResultadoDeRecepcion.Igual;
        almacen.GuardarPendiente(capa);
        return ResultadoDeRecepcion.Pendiente;
    }

    /// <summary>
    /// K2-3 — Aplica lo pendiente: «volver a lo sugerido» (pieza 2.2, una sola vez por id), las elecciones de la cuenta
    /// que bajan (si la pieza está encendida y no hay una elección más nueva en el teléfono), la capa nueva como vigente
    /// y el acuse. Devuelve las claves cambiadas para config.changed, o null si no había nada pendiente.
    /// </summary>
    public CambioDeConfiguracion? AplicarPendiente()
    {
        var pendiente = almacen.LeerPendiente();
        if (pendiente is null) return null;

        var dueno = duenoActual();
        var antes = ResolucionDeAjustes.Resolver(esquema, almacen.LeerVigente(), almacen.LeerElecciones(dueno));
        var ahora = _reloj.GetUtcNow();

        var aplicados = new List<string>();
        var ignorados = new List<string>();
        foreach (var pedido in pendiente.VolverASugerido ?? [])
        {
            if (almacen.VolverASugeridoYaAplicado(pedido.Id)) continue;
            if (!esquema.VolverASugerido) { ignorados.Add(pedido.Id); continue; }
            almacen.BorrarEleccionDeTodos(pedido.Clave);
            almacen.MarcarVolverASugerido(pedido.Id);
            almacen.AgregarAviso(new(pedido.Id, pedido.Clave, "El administrador volvió este ajuste a lo sugerido.", ahora));
            aplicados.Add(pedido.Id);
        }

        if (esquema.EleccionesEnElServidor && dueno.EsCuenta)
        {
            var locales = almacen.LeerElecciones(dueno);
            foreach (var e in pendiente.EleccionesDeLaCuenta ?? [])
            {
                var d = esquema.Buscar(e.Clave);
                if (d is null || e.Clave == EsquemaDeAjustes.ClaveDeAcceso || !d.Admite(e.Valor)) continue;
                if (locales.TryGetValue(e.Clave, out var local) && local.Fecha >= e.Fecha) continue;
                almacen.GuardarEleccion(dueno, e);
            }
        }

        almacen.GuardarVigente(pendiente);
        almacen.GuardarPendiente(null);
        var despues = ResolucionDeAjustes.Resolver(esquema, pendiente, almacen.LeerElecciones(dueno));

        var cambiadas = despues.Ajustes
            .Where(a => antes.Buscar(a.Clave) is not { } b || b.Modo != a.Modo || b.Motivo != a.Motivo || !JsonElement.DeepEquals(b.Valor, a.Valor))
            .Select(a => a.Clave).ToList();

        almacen.GuardarAcuse(new(new AcuseDeConfiguracion(pendiente.Version, EstadoDeAcuse.Aplicada, null,
            despues.ClavesDesconocidas, despues.ClavesQueNoRigen, aplicados, ignorados, EleccionesQueSuben(dueno)), Enviado: false));
        return new(cambiadas, pendiente.Version);
    }

    /// <summary>config.get — Los ajustes que rigen (todos, o los pedidos que el esquema conoce), la versión aplicada, el acceso y los avisos.</summary>
    public RespuestaDeConfiguracion Obtener(IReadOnlyList<string>? claves = null)
    {
        var vigente = almacen.LeerVigente();
        var resolucion = ResolucionDeAjustes.Resolver(esquema, vigente, almacen.LeerElecciones(duenoActual()));
        var ajustes = claves is null ? resolucion.Ajustes : [.. resolucion.Ajustes.Where(a => claves.Contains(a.Clave))];
        return new(ajustes, vigente?.Version, Acceso(resolucion), almacen.LeerAvisos());
    }

    /// <summary>
    /// config.set — Guarda la elección del dueño actual. Falla con AjusteFijo si la configuración está cerrada (motivo
    /// configuracion_cerrada, K2-15 y respuesta 9 del PO: las claves libres nunca se niegan), si la clave está fija
    /// (motivo del administrador) o si es config.acceso (siempre); con AjusteDesconocido si el esquema no la conoce o ya
    /// la retiró, y con ValorInvalido si el valor no es del tipo.
    /// </summary>
    public ResultadoDeFijar Fijar(string clave, JsonElement valor)
    {
        var d = esquema.Buscar(clave);
        if (d is null) return ResultadoDeFijar.Error(CodigosDeError.AjusteDesconocido, null, $"La app no tiene el ajuste «{clave}».");
        if (clave == EsquemaDeAjustes.ClaveDeAcceso)
            return ResultadoDeFijar.Error(CodigosDeError.AjusteFijo, MotivoAcceso, "El acceso a la configuración lo define el administrador.");
        if (!d.Admite(valor)) return ResultadoDeFijar.Error(CodigosDeError.ValorInvalido, null, $"El valor no sirve para «{clave}».");

        var dueno = duenoActual();
        var vigente = almacen.LeerVigente();
        if (!d.Libre)
        {
            var actual = ResolucionDeAjustes.Resolver(esquema, vigente, almacen.LeerElecciones(dueno));
            if (Acceso(actual) == EsquemaDeAjustes.AccesoCerrada)
                return ResultadoDeFijar.Error(CodigosDeError.AjusteFijo, MotivoCerrada, "El administrador cerró la configuración.");
            if (actual.Buscar(clave) is { Modo: ModoDeAjuste.Fijo } fijo)
                return ResultadoDeFijar.Error(CodigosDeError.AjusteFijo, fijo.Motivo, $"Lo definió el administrador: {fijo.Motivo}");
        }

        almacen.GuardarEleccion(dueno, new(clave, valor.Clone(), _reloj.GetUtcNow()));
        return ResultadoDeFijar.Ok(ResolucionDeAjustes.Resolver(esquema, vigente, almacen.LeerElecciones(dueno)).Buscar(clave)!);
    }

    /// <summary>El acuse que falta enviar, o null.</summary>
    public AcuseDeConfiguracion? AcusePendiente() => almacen.LeerAcuse() is { Enviado: false } r ? r.Acuse : null;

    /// <summary>El cascarón confirma que el servidor recibió el acuse de esa versión.</summary>
    public void ConfirmarAcuseEnviado(VersionDeConfiguracion version)
    {
        if (almacen.LeerAcuse() is { Enviado: false } r && r.Acuse.Version == version) almacen.GuardarAcuse(r with { Enviado = true });
    }

    /// <summary>El contenido ya mostró los avisos de «volver a lo sugerido».</summary>
    public void DescartarAvisos() => almacen.BorrarAvisos();

    private ResultadoDeRecepcion Rechazar(VersionDeConfiguracion version, string motivo)
    {
        if (almacen.LeerAcuse() is not { Acuse: { Estado: EstadoDeAcuse.Rechazada } previo } || previo.Version != version || previo.Motivo != motivo)
            almacen.GuardarAcuse(new(new AcuseDeConfiguracion(version, EstadoDeAcuse.Rechazada, motivo, [], [], [], [],
                EleccionesQueSuben(duenoActual())), Enviado: false));
        return ResultadoDeRecepcion.Rechazada;
    }

    private IReadOnlyList<EleccionDelUsuario>? EleccionesQueSuben(DuenoDeElecciones dueno) =>
        esquema.EleccionesEnElServidor && dueno.EsCuenta ? [.. almacen.LeerElecciones(dueno).Values.OrderBy(e => e.Clave, StringComparer.Ordinal)] : null;

    private static string Acceso(ResultadoDeResolucion r) =>
        r.Buscar(EsquemaDeAjustes.ClaveDeAcceso)?.Valor is { ValueKind: JsonValueKind.String } v ? v.GetString()! : EsquemaDeAjustes.AccesoAbierta;
}
