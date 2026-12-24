using System.Text.Json;
using UICascaron.Core.Configuracion;

namespace UICascaron.Content.Bridge;

// ADR-0005 en borrador — Filas del puente 2.5 de configuración en dos capas. Una función por fila, como el resto de
// BridgeClient. Un cascarón anterior a 2.5 contesta MetodoInexistente (BridgeException).
public sealed partial class BridgeClient
{
    /// <summary>config.get — los ajustes que rigen (todos, o los de <paramref name="claves"/>), la versión, el acceso y los avisos.</summary>
    public Task<ConfiguracionInformada> ConfigGetAsync(IReadOnlyList<string>? claves = null) =>
        CallAsync<ConfiguracionInformada>("config.get", claves is null ? null : new { claves });

    /// <summary>
    /// config.set — la persona elige un valor. Negado, sale BridgeException: con <see cref="BridgeException.EsAjusteFijo"/>
    /// y el motivo del administrador en <see cref="BridgeException.Motivo"/> (ADR-0005 en borrador, §2), o AjusteDesconocido o ValorInvalido.
    /// </summary>
    public async Task<AjusteDelPuente> ConfigSetAsync(string clave, object? valor) =>
        (await CallAsync<UnAjuste>("config.set", new { clave, valor })).Ajuste;

    private sealed record UnAjuste(AjusteDelPuente Ajuste);
}

/// <summary>
/// El «Ajuste» del puente: el valor que rige, el modo (fijo, sugerido, usuario o defecto), el motivo del administrador
/// si es fijo, la fecha si es del usuario y libre (nunca se niega: tema, tamaño de letra e idioma, respuesta 9 del PO).
/// </summary>
public sealed record AjusteDelPuente(string Clave, JsonElement Valor, string Modo, string? Motivo = null, DateTimeOffset? Fecha = null, bool Libre = false)
{
    public bool EsFijo => Modo == "fijo";
    public bool EsSugerido => Modo == "sugerido";
}

/// <summary>Respuesta de config.get. Version falta si nunca se aplicó una configuración; Acceso es «abierta» o «cerrada».</summary>
public sealed record ConfiguracionInformada(
    IReadOnlyList<AjusteDelPuente> Ajustes, VersionDeConfiguracion? Version, string Acceso, IReadOnlyList<AvisoDeConfiguracion> Avisos)
{
    public bool Cerrada => Acceso == "cerrada";
}

/// <summary>Parámetros de config.changed: las claves que cambiaron de valor, de modo o de motivo, y la versión aplicada.</summary>
public sealed record CambioDeConfiguracionInformado(IReadOnlyList<string> Claves, VersionDeConfiguracion Version);
