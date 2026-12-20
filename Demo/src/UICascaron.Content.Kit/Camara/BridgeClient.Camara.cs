using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Content.Bridge;

// Puente 2.2: la cámara («camera.capture» 1.0.0, opcional en la declaración del contenido). Una función por fila.
//
// La foto completa nunca cruza el puente: queda en el cascarón, que la sube junto con la respuesta que la nombra
// (el id va en «envio.fotos»). El contenido sólo recibe el id, las medidas y una miniatura para mostrar.
public sealed partial class BridgeClient
{
    /// <summary>Lado mayor, en píxeles, que usa el cascarón si el contenido no lo pide (rango: 256 a 4096).</summary>
    public const int MaxLadoPorDefecto = 1600;

    /// <summary>Calidad JPEG que usa el cascarón si el contenido no la pide (rango: 30 a 95).</summary>
    public const int CalidadPorDefecto = 80;

    /// <summary>
    /// camera.capture — Abre la cámara del teléfono. Devuelve la foto, o null si la persona canceló (no es un error).
    /// </summary>
    /// <param name="maxLado">El cascarón achica la foto hasta que su lado mayor no pase de este valor. De 256 a 4096;
    /// fuera de rango, ParametrosInvalidos.</param>
    /// <param name="calidad">Calidad JPEG, de 30 a 95; fuera de rango, ParametrosInvalidos.</param>
    /// <exception cref="BridgeException">
    /// <see cref="BridgeException.EsPermisoDenegado"/>: la persona no dio permiso para la cámara; <see cref="BridgeException.Mensaje"/>
    /// es el texto del cascarón para mostrarle (puede decirle que lo active en Ajustes). Con la app bloqueada,
    /// <see cref="CodigosDeError.AccionBloqueada"/>; sin cámara en el teléfono, <see cref="BridgeException.EsCapacidadNoDisponible"/>
    /// con su mensaje.
    /// </exception>
    public async Task<FotoCapturada?> CameraCaptureAsync(int maxLado = MaxLadoPorDefecto, int calidad = CalidadPorDefecto) =>
        (await CallAsync<ResultadoDeCaptura>("camera.capture", new { maxLado, calidad })).Foto;

    /// <summary>
    /// camera.discard — El cascarón borra una foto que no se va a enviar (la persona la quitó o salió sin registrar).
    /// </summary>
    public Task CameraDiscardAsync(string id) => CallAsync("camera.discard", new { id });

    /// <summary>
    /// camera.pending (puente 2.4) — La foto que estaba sacando la persona cuando el sistema cerró la app con la cámara
    /// abierta. <see cref="CapturaInterrumpida.Foto"/> trae la recuperada (como la de camera.capture; desde esta llamada
    /// deja de estar pendiente); <see cref="CapturaInterrumpida.Perdida"/> dice que la cámara no llegó a guardarla. Sin
    /// captura interrumpida, ninguna de las dos. Con un puente anterior a <see cref="PuenteConFallas"/> no se llama: ese
    /// cascarón contesta MetodoInexistente (<see cref="BridgeSession.PuedeRecuperarCapturas"/>).
    /// </summary>
    public async Task<CapturaInterrumpida> CameraPendingAsync()
    {
        var resultado = await CallAsync<ResultadoDePendiente>("camera.pending", new { });
        return new CapturaInterrumpida(resultado.Foto, resultado.Perdida == true);
    }

    private sealed record ResultadoDeCaptura(FotoCapturada? Foto);

    private sealed record ResultadoDePendiente(FotoCapturada? Foto, bool? Perdida);
}

/// <summary>Lo que devuelve camera.pending: la foto recuperada, que no llegó, o nada.</summary>
public sealed record CapturaInterrumpida(FotoCapturada? Foto, bool Perdida)
{
    public bool HayAlgo => Foto is not null || Perdida;
}

/// <summary>
/// Una foto que sacó el cascarón (respuesta de <c>camera.capture</c>). La foto completa queda en el teléfono; acá
/// viajan su id (el que va en «envio.fotos»), sus medidas y una miniatura.
/// </summary>
/// <param name="Id">Lo asigna el cascarón; con él se envía (en «envio.fotos») o se descarta.</param>
/// <param name="Tipo">«image/jpeg».</param>
/// <param name="Ancho">De la foto guardada, en píxeles.</param>
/// <param name="Alto">De la foto guardada, en píxeles.</param>
/// <param name="Bytes">Tamaño de la foto guardada.</param>
/// <param name="Miniatura">Data URL JPEG chico, para mostrar en la página.</param>
public sealed record FotoCapturada(string Id, string Tipo, int Ancho, int Alto, long Bytes, string Miniatura);
