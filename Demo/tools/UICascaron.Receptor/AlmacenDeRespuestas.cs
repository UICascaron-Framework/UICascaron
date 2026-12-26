using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;

namespace UICascaron.Receptor;

/// <summary>Cómo quedó una respuesta en el receptor.</summary>
public enum EstadoDeRecepcion
{
    /// <summary>Se tomó con una definición publicada y no retirada, y sus valores son válidos.</summary>
    Aceptada,

    /// <summary>
    /// No se pudo aceptar (definición retirada o nunca publicada, o valores inválidos). NO se borra: queda
    /// visible, para que el usuario la vea en el teléfono y alguien decida qué hacer (P5, P13.5).
    /// </summary>
    CartaMuerta,

    /// <summary>
    /// ADR-0004, K3 3 — Se tomó con una versión de la definición que ya se retiró, pero sus valores cumplen esa versión.
    /// Queda guardada y visible, en revisión: no cuenta en «completas», ni en totales ni en exportes, y no está en
    /// «aceptadas» (K2-9). La decide el administrador (POST /respuestas/{clave}/decision).
    /// </summary>
    VersionRetirada
}

/// <param name="Version">Versión del recurso: el ETag. Sube en cada modificación con If-Match (D-04).</param>
/// <param name="Reenvios">Cuántas veces llegó de nuevo la misma respuesta y no se duplicó.</param>
/// <param name="Dueno">Folio 038, P4 — «sub» del token con que llegó (null si el receptor corre sin --oidc-emisor).</param>
/// <param name="Usuario">preferred_username del mismo token, para que el operador lo lea.</param>
/// <param name="FotosRecibidas">camera.capture — Las fotos que ya llegaron (FotosRecibidas.cs); null si no llegó ninguna.
/// Con el manifiesto (ADR-0004, K2-8) guarda también los adjuntos de otro tipo, ya verificados.</param>
/// <param name="UltimoContacto">Respuesta 13 del PO — La última vez que el teléfono pidió algo sobre esta respuesta (la
/// respuesta, un reenvío o un adjunto, aunque se rechace). «Trabado» se cuenta desde acá; null = desde RecibidaEn.</param>
/// <param name="Cierre">Respuesta 14 del PO — El cierre a mano sin un adjunto (CerradoSinAdjunto); null si no se cerró.</param>
/// <param name="Decision">ADR-0004, K3 3 — La decisión del administrador sobre una VersionRetirada; null si no se decidió.</param>
public sealed record RespuestaRecibida(
    string Clave,
    int Version,
    EstadoDeRecepcion Estado,
    string? Motivo,
    IReadOnlyDictionary<string, string>? Errores,
    string? Aviso,
    DateTimeOffset RecibidaEn,
    DateTimeOffset? ModificadaEn,
    int Reenvios,
    EnvioDeRespuesta Envio,
    string? Dueno = null,
    string? Usuario = null,
    IReadOnlyList<FotoRecibida>? FotosRecibidas = null,
    DateTimeOffset? UltimoContacto = null,
    CierreSinAdjunto? Cierre = null,
    DecisionDelAdministrador? Decision = null,
    AnulacionRecibida? Anulacion = null);

/// <summary>
/// El PO, 20/12/2026 — «La anulada no se borra»: queda con su motivo y no cuenta. Quién anuló (firma), cuándo (el, ms
/// Unix, del teléfono), con qué motivo y qué la reemplazó; RecibidaEn, la hora del receptor.
/// </summary>
public sealed record AnulacionRecibida(string Codigo, string? Texto, long El, string? ReemplazadaPor, string Firma, DateTimeOffset RecibidaEn);

/// <summary>Respuesta 14 del PO — Quién cerró a mano un registro incompleto, por qué y cuándo.</summary>
public sealed record CierreSinAdjunto(string Motivo, string Firma, DateTimeOffset En);

/// <summary>ADR-0004, K3 3 — Qué decidió el administrador sobre una respuesta de una versión retirada («aceptar» o
/// «rechazar»), por qué, quién firma y cuándo.</summary>
public sealed record DecisionDelAdministrador(string Decision, string Motivo, string Firma, DateTimeOffset En);

/// <summary>
/// Las respuestas recibidas, en memoria y en un archivo JSON (para que sobrevivan a reiniciar el receptor).
/// Un receptor didáctico: un solo proceso, un candado, un archivo. Un servidor real usaría su base.
/// </summary>
internal sealed class AlmacenDeRespuestas
{
    private readonly object _candado = new();
    private readonly string _archivo;
    private readonly Dictionary<string, RespuestaRecibida> _respuestas;

    public AlmacenDeRespuestas(string carpeta)
    {
        Directory.CreateDirectory(carpeta);
        _archivo = Path.Combine(carpeta, "respuestas.json");
        _respuestas = File.Exists(_archivo)
            ? JsonDelContrato.Leer<List<RespuestaRecibida>>(File.ReadAllText(_archivo)).ToDictionary(r => r.Clave)
            : [];
    }

    /// <summary>Todo el trabajo sobre una clave se hace dentro del candado: dos envíos iguales a la vez no duplican.</summary>
    public T Con<T>(Func<Dictionary<string, RespuestaRecibida>, (T Resultado, bool Cambio)> accion)
    {
        lock (_candado)
        {
            var (resultado, cambio) = accion(_respuestas);
            if (cambio) Guardar();
            return resultado;
        }
    }

    public IReadOnlyList<RespuestaRecibida> Todas()
    {
        lock (_candado) return [.. _respuestas.Values.OrderBy(r => r.RecibidaEn)];
    }

    private void Guardar()
    {
        var temporal = _archivo + ".tmp";
        File.WriteAllText(temporal, JsonDelContrato.Escribir(_respuestas.Values.OrderBy(r => r.RecibidaEn).ToList()));
        File.Move(temporal, _archivo, overwrite: true);
    }
}
