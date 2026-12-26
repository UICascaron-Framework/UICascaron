using System.Text.Json;
using System.Text.Json.Serialization;

namespace UICascaron.Core.Outbox;

/// <summary>
/// El PO, 20/12/2026 — «Una vez guardada, la encuesta no se edita: se anula». El motivo de outbox.anular (puente 2.5.0,
/// 02 §2.9): <c>codigo</c> es un texto estable que define cada app (por ejemplo <c>ya_respondio</c>); el framework no
/// lo interpreta, sólo lo valida y lo lleva. <c>texto</c>, opcional, con palabras del encuestador.
/// </summary>
public sealed record MotivoDeAnulacion(string Codigo, string? Texto = null);

/// <summary>
/// 02 §2.9 — La anulación de un envío en outbox.items (campo <c>anulada</c> de la original): el motivo, <c>el</c>
/// (cuándo se anuló, ms Unix), la clave de la que la reemplaza, si se informó, y si la anulación ya salió.
/// </summary>
public sealed record AnulacionDelEnvio(string Codigo, string? Texto, long El, string? ReemplazadaPor, bool Enviada);

/// <summary>
/// 07 §2.9 — El cuerpo de <c>POST /respuestas/{clave}/anulacion</c>, y la carga de la fila del outbox que lo
/// lleva. <c>firma</c> es quién anuló (la identidad presente en el teléfono): el PO pidió la traza de quién, cuándo,
/// con qué motivo y qué la reemplazó.
/// </summary>
public sealed record CuerpoDeAnulacion(string Codigo, string? Texto, long El, string? ReemplazadaPor, string Firma)
{
    private static readonly JsonSerializerOptions Opciones = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string Escribir() => JsonSerializer.Serialize(this, Opciones);

    public static CuerpoDeAnulacion? Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<CuerpoDeAnulacion>(json, Opciones); }
        catch (JsonException) { return null; }
    }
}

/// <summary>Qué hace outbox.anular frente a lo que ya había (02 §2.9).</summary>
public enum DecisionDeAnulacion
{
    /// <summary>No estaba anulada: entra una fila nueva al outbox.</summary>
    Nueva,
    /// <summary>La misma anulación otra vez: no cambia nada.</summary>
    Repetida,
    /// <summary>Ya estaba anulada sin <c>reemplazadaPor</c> y ahora llega: se completa y vuelve a salir.</summary>
    Completa
}

/// <summary>
/// El PO, 20/12/2026 (pregunta 8) — La anulación de una encuesta guardada, como el talón anulado del facturero: la
/// original no se toca ni se borra; la anulación es una fila más del outbox que la referencia y sale DESPUÉS de ella.
/// Las reglas viven acá, sin la base, para probarlas solas.
/// </summary>
public static class AnulacionDeEnvio
{
    /// <summary>La acción de la fila del outbox que lleva una anulación.</summary>
    public const string Accion = "respuestas.anular";

    /// <summary>La clave de idempotencia de la anulación es la de la original con este sufijo: una por original.</summary>
    public const string Sufijo = "#anulacion";

    public const int LargoMaximoDelCodigo = 64;
    public const int LargoMaximoDelTexto = 500;

    public static string ClaveDe(string claveOriginal) => claveOriginal + Sufijo;

    public static bool EsAnulacion(string clave) => clave.EndsWith(Sufijo, StringComparison.Ordinal);

    public static string OriginalDe(string claveDeAnulacion) =>
        EsAnulacion(claveDeAnulacion) ? claveDeAnulacion[..^Sufijo.Length] : claveDeAnulacion;

    /// <summary>La ruta del receptor: <c>respuestas/{clave}/anulacion</c>, relativa como las demás.</summary>
    public static string RutaDe(string claveOriginal) => "respuestas/" + Uri.EscapeDataString(claveOriginal) + "/anulacion";

    /// <summary>
    /// 02 §2.9 — El código no se interpreta: no vacío, hasta <see cref="LargoMaximoDelCodigo"/> caracteres y sin
    /// espacios. Devuelve el error con palabras de la persona, o null si vale. Lo usan el puente y el receptor.
    /// </summary>
    public static string? ErrorDelCodigo(string? codigo) =>
        string.IsNullOrEmpty(codigo) ? "El motivo no trae código."
        : codigo.Length > LargoMaximoDelCodigo ? $"El código del motivo pasa de {LargoMaximoDelCodigo} caracteres."
        : codigo.Any(char.IsWhiteSpace) ? "El código del motivo no puede tener espacios."
        : null;

    /// <summary>Valida el pedido de outbox.anular; tira ArgumentException con el motivo.</summary>
    public static void Validar(string claveOriginal, MotivoDeAnulacion motivo, string? reemplazadaPor)
    {
        if (ErrorDelCodigo(motivo.Codigo) is { } error) throw new ArgumentException(error);
        if (motivo.Texto is { Length: > LargoMaximoDelTexto })
            throw new ArgumentException($"El texto del motivo pasa de {LargoMaximoDelTexto} caracteres.");
        if (reemplazadaPor is not null && (reemplazadaPor.Length == 0 || reemplazadaPor == claveOriginal))
            throw new ArgumentException("«reemplazadaPor» tiene que ser la clave de otra encuesta.");
    }

    /// <summary>
    /// 02 §2.9 — Frente a la anulación que ya había (<paramref name="previa"/>, null si no había): la misma da
    /// <see cref="DecisionDeAnulacion.Repetida"/>; la misma con <c>reemplazadaPor</c> nuevo, <see cref="DecisionDeAnulacion.Completa"/>.
    /// Un motivo distinto, o un <c>reemplazadaPor</c> que cambia uno ya informado, tira InvalidOperationException.
    /// </summary>
    public static DecisionDeAnulacion Decidir(CuerpoDeAnulacion? previa, MotivoDeAnulacion motivo, string? reemplazadaPor)
    {
        if (previa is null) return DecisionDeAnulacion.Nueva;
        if (previa.Codigo != motivo.Codigo || previa.Texto != motivo.Texto)
            throw new InvalidOperationException("La encuesta ya está anulada con otro motivo.");
        if (reemplazadaPor is null || reemplazadaPor == previa.ReemplazadaPor) return DecisionDeAnulacion.Repetida;
        if (previa.ReemplazadaPor is not null)
            throw new InvalidOperationException("La anulación ya informa otra encuesta que la reemplaza.");
        return DecisionDeAnulacion.Completa;
    }

    /// <summary>
    /// Decisión 2 de la presidencia — La anulación sale DESPUÉS de la original, nunca antes: no sale mientras la
    /// original esté pendiente (<paramref name="estadoDeLaOriginal"/> = «Pendiente»). Enviada, en revisión, rechazada o
    /// en carta muerta (Error), o ya fuera del teléfono (null): sale, y el receptor decide.
    /// </summary>
    public static bool PuedeSalir(string? estadoDeLaOriginal) => estadoDeLaOriginal != "Pendiente";

    /// <summary>
    /// Decisión 5 — Un 404 del receptor (la respuesta todavía no llegó) no es un rechazo: se reintenta como cualquier fila.
    /// </summary>
    public static bool SeReintenta(int codigoHttp) => codigoHttp == 404;

    /// <summary>02 §2.9 — El campo <c>anulada</c> de la original en outbox.items, desde la fila de la anulación.</summary>
    public static AnulacionDelEnvio? Informar(string? payloadDeLaAnulacion, bool enviada) =>
        CuerpoDeAnulacion.Leer(payloadDeLaAnulacion) is { } c ? new(c.Codigo, c.Texto, c.El, c.ReemplazadaPor, enviada) : null;
}
