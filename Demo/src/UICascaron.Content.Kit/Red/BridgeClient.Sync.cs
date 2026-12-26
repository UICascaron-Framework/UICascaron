using UICascaron.Core.Sync;

namespace UICascaron.Content.Bridge;

// ADR-0004 — Filas del puente 2.5 de la sincronización con comprobante (Propuesta del expediente 0003, §3.2). Una
// función por fila, como el resto de BridgeClient.
public sealed partial class BridgeClient
{
    /// <summary>sync.run — «Sincronizar» (SoloEnLinea: sin servidor, BridgeException con AccionBloqueada).</summary>
    public async Task<Comprobante> SyncRunAsync(bool subir = true, bool bajar = true) =>
        (await CallAsync<ResultadoDeSincronizar>("sync.run", new { subir, bajar })).Comprobante;

    /// <summary>sync.status — Último comprobante, red de la automática, desfase, aviso de hora y novedades.</summary>
    public Task<EstadoDeSincronizacion> SyncStatusAsync() => CallAsync<EstadoDeSincronizacion>("sync.status");

    /// <summary>sync.setAutomatic — "apagada", "wifi" o "wifiYDatos".</summary>
    public async Task<string> SyncSetAutomaticAsync(string red) =>
        (await CallAsync<ResultadoDeAutomatica>("sync.setAutomatic", new { red })).Automatica;

    private sealed record ResultadoDeSincronizar(Comprobante Comprobante);
    private sealed record ResultadoDeAutomatica(string Automatica);
}

/// <summary>Respuesta de sync.status.</summary>
public sealed record EstadoDeSincronizacion(Comprobante? Ultimo, string Automatica, int? DesfaseSeg = null,
    string? AvisoDeHora = null, IReadOnlyList<string>? Novedades = null);
