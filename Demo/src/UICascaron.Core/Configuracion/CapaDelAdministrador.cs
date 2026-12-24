using System.Text.Json;

namespace UICascaron.Core.Configuracion;

/// <summary>
/// ADR-0005 en borrador, K2-4 — La versión de una configuración: mayor época gana, con cualquier número; en la misma
/// época, mayor número. La época sale del canal autenticado, no de la configuración.
/// </summary>
public sealed record VersionDeConfiguracion(long Epoca, long Numero) : IComparable<VersionDeConfiguracion>
{
    public int CompareTo(VersionDeConfiguracion? otra) =>
        otra is null ? 1 : Epoca != otra.Epoca ? Epoca.CompareTo(otra.Epoca) : Numero.CompareTo(otra.Numero);

    public override string ToString() => $"{Epoca}.{Numero}";
}

/// <summary>La capa del administrador tiene dos modos: el fijo manda; el sugerido es el valor inicial (K2-1, K2-13).</summary>
public enum ModoDelAdministrador { Fijo, Sugerido }

/// <summary>Un ajuste que baja del servidor. <paramref name="Motivo"/> se muestra con el candado («Lo definió el administrador: …»).</summary>
public sealed record AjusteDelAdministrador(string Clave, JsonElement Valor, ModoDelAdministrador Modo, string? Motivo = null);

/// <summary>Pieza 2.2 de la segunda parte — «Volver a lo sugerido» de una clave. Se aplica una sola vez por <paramref name="Id"/>.</summary>
public sealed record PedidoVolverASugerido(string Id, string Clave);

/// <summary>Una elección de la persona, con su fecha (la más nueva gana entre el teléfono y el servidor, respuesta 8 del PO).</summary>
public sealed record EleccionDelUsuario(string Clave, JsonElement Valor, DateTimeOffset Fecha);

/// <summary>
/// Respuesta 8 del PO, K2-21 — El dueño de las elecciones: la cuenta de la sesión o, en el modo sin cuenta, la
/// instalación. Otra cuenta en el mismo equipo no ve ni hereda las elecciones de la primera.
/// </summary>
public sealed record DuenoDeElecciones(bool EsCuenta, string Id)
{
    public static DuenoDeElecciones Cuenta(string id) => new(true, id);
    public static DuenoDeElecciones Instalacion(string id) => new(false, id);

    /// <summary>Clave estable para guardar (por ejemplo, la columna «dueno» de la tabla).</summary>
    public string Clave => (EsCuenta ? "cuenta:" : "instalacion:") + Id;
}

/// <summary>
/// ADR-0005 en borrador, K2-1 en el teléfono y K2-4 — La única capa del administrador que recibe el teléfono, ya
/// resuelta en el servidor entre perfiles (el teléfono nunca resuelve un perfil contra otro). Sin ajustes, tiene que
/// decir <paramref name="Vacia"/> = true; si no, se rechaza. <paramref name="EleccionesDeLaCuenta"/> sólo cuenta con la
/// pieza «eleccionesEnElServidor» encendida (K2-22).
/// </summary>
public sealed record CapaDelAdministrador(
    VersionDeConfiguracion Version,
    IReadOnlyList<AjusteDelAdministrador> Ajustes,
    bool Vacia = false,
    IReadOnlyList<PedidoVolverASugerido>? VolverASugerido = null,
    IReadOnlyList<EleccionDelUsuario>? EleccionesDeLaCuenta = null);
