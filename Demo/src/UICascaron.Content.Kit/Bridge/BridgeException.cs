using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Content.Bridge;

/// <summary>
/// El cascarón contestó un sobre con «error», el contenido corre fuera del cascarón (sin puente), o el transporte falló
/// (<see cref="EsDelTransporte"/>).
/// <see cref="Code"/> es uno de <see cref="CodigosDeError"/>; las páginas lo usan para elegir qué decir.
/// </summary>
public sealed class BridgeException(string metodo, int code, string mensaje, Exception? causa = null)
    : Exception($"{metodo}: {mensaje} ({code})", causa)
{
    /// <summary>Texto que puente.js pone en el error cuando no encuentra window.HybridWebView.</summary>
    internal const string MarcaSinPuente = "SIN_PUENTE";

    public string Metodo { get; } = metodo;

    public int Code { get; } = code;

    /// <summary>El mensaje del cascarón, sin el método ni el código: es el texto para la persona.</summary>
    public string Mensaje { get; } = mensaje;

    /// <summary>No hay cascarón: el contenido se abrió en un navegador común.</summary>
    public bool EsSinPuente { get; private init; }

    public bool EsConflicto => Code == CodigosDeError.ConflictoDeVersion;

    /// <summary>
    /// La persona no dio permiso (por ejemplo, para la cámara). <see cref="Mensaje"/> es el texto del cascarón para
    /// mostrarle tal cual: puede decirle que lo active en Ajustes. No es una falla del contenido.
    /// </summary>
    public bool EsPermisoDenegado => Code == CodigosDeError.PermisoDenegado;

    /// <summary>
    /// El cascarón no tiene la capacidad (CapacidadNoDisponible): por ejemplo, el teléfono no tiene una cámara que la app
    /// pueda usar. <see cref="Mensaje"/> es el texto para la persona.
    /// </summary>
    public bool EsCapacidadNoDisponible => Code == CodigosDeError.CapacidadNoDisponible;

    /// <summary>La app está bloqueada o la acción no se permite ahora (AccionBloqueada). <see cref="Mensaje"/> dice qué hacer.</summary>
    public bool EsBloqueada => Code == CodigosDeError.AccionBloqueada;

    /// <summary>La llamada no llegó a tener respuesta del cascarón (el transporte del puente falló). Código ErrorInterno.</summary>
    public bool EsDelTransporte { get; private init; }

    /// <summary>Puente 2.5 — data.motivo del error, si vino (AjusteFijo: el motivo del administrador, ADR-0005 en borrador, §2).</summary>
    public string? Motivo { get; init; }

    /// <summary>Puente 2.5 — config.set negado porque la clave está fija o la configuración está cerrada.</summary>
    public bool EsAjusteFijo => Code == CodigosDeError.AjusteFijo;

    internal static string? MotivoDe(System.Text.Json.JsonElement? data) =>
        data is { ValueKind: System.Text.Json.JsonValueKind.Object } d && d.TryGetProperty("motivo", out var m)
            && m.ValueKind == System.Text.Json.JsonValueKind.String ? m.GetString() : null;

    internal static BridgeException DelTransporte(string metodo, Exception causa) =>
        new(metodo, CodigosDeError.ErrorInterno, "El cascarón no respondió a la llamada. Probá de nuevo.", causa) { EsDelTransporte = true };

    internal static BridgeException SinPuente() =>
        new("bridge", 0, "No hay puente: este contenido sólo corre dentro del cascarón.") { EsSinPuente = true };
}
