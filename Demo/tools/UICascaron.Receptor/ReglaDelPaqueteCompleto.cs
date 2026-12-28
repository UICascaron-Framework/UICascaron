using System.Security.Cryptography;
using UICascaron.Core.Contracts.Encuestas;

namespace UICascaron.Receptor;

/// <summary>
/// ADR-0004, K2-8 — La regla del paquete completo del lado del receptor, sin HTTP (se prueba en Gate.Tests): un
/// registro cuenta sólo cuando el receptor tiene sus datos y todos sus adjuntos, cada uno con los bytes y la huella que
/// declaró el teléfono en el manifiesto. Lo completo lo deduce el servidor a partir de lo que guardó, no una marca del
/// teléfono, así que no hay un estado guardado que se desincronice: <see cref="Estado"/> se calcula cada vez.
///
/// Una sola instancia del receptor: el paso a Completo al aceptar el último adjunto se apoya en el candado de
/// <see cref="AlmacenDeRespuestas"/> (un proceso, un archivo). Con varias instancias, dos adjuntos que llegan a la vez a
/// procesos distintos se pisarían; eso no está diseñado (Propuesta del expediente 0003, §3.3, costo; ADR-0004 §5).
/// </summary>
/// <param name="Encendida">
/// ADR-0004, regla 10 — La pieza «paquete completo», por app (cada app corre su receptor), con el argumento
/// <c>--paquete-completo</c> (encendida por defecto; <c>--paquete-completo false</c> la apaga).
/// <list type="bullet">
/// <item><b>Qué resuelve:</b> que el servidor no dé por recibida una respuesta a la que le falta una foto o un audio, y
/// que el teléfono sepa cuáles reponer (K2-8; respuestas 12, 13 y 14 del PO).</item>
/// <item><b>Cómo se activa:</b> el administrador arranca el receptor con <c>--paquete-completo</c> (o sin nada); la
/// cifra de «trabado» va en <c>--trabado-horas</c>. El teléfono no tiene interruptor: se adapta a la respuesta.</item>
/// <item><b>Qué cuesta:</b> en el servidor, calcular la huella de cada adjunto y guardar el último contacto (una
/// escritura más por pedido); en el teléfono, espacio, porque guarda los archivos hasta el Completo (K2-1). Sólo
/// funciona con una instancia del receptor.</item>
/// <item><b>Qué pasa si se apaga:</b> vuelve lo de antes: el receptor acepta la respuesta antes que sus adjuntos, no
/// verifica bytes ni huella contra el manifiesto, no contesta <c>paquete</c> (<c>{estado, faltan}</c>) y no muestra
/// completas ni incompletas; el teléfono, sin <c>paquete</c>, borra cada foto al aceptarla, así que una perdida no se repone.</item>
/// </list>
/// </param>
/// <param name="PlazoDeTrabado">Respuesta 13 del PO — Desde el último contacto del teléfono, cuánto tiene que pasar para
/// marcar «trabado» un incompleto. La cifra se fija con el uso; mientras, <see cref="PlazoDeTrabadoPorDefecto"/>.</param>
internal sealed record ReglaDelPaqueteCompleto(bool Encendida, TimeSpan PlazoDeTrabado)
{
    /// <summary>Respuesta 13 del PO — 48 horas: un valor inicial (dos jornadas sin noticias del teléfono), no medido.</summary>
    public static readonly TimeSpan PlazoDeTrabadoPorDefecto = TimeSpan.FromHours(48);

    public static ReglaDelPaqueteCompleto PorDefecto { get; } = new(true, PlazoDeTrabadoPorDefecto);

    /// <summary>Los ids que la respuesta declara: el manifiesto si vino; si no, la forma vieja <c>fotos</c>.</summary>
    public static IReadOnlyList<string> Declarados(EnvioDeRespuesta envio) =>
        envio.Manifiesto is { } manifiesto
            ? [.. manifiesto.Select(a => a.Id).Distinct(StringComparer.Ordinal)]
            : [.. (envio.Fotos ?? []).Distinct(StringComparer.Ordinal)];

    /// <summary>Lo que el manifiesto declara para un id; null si no hay manifiesto o no lo nombra.</summary>
    public static AdjuntoDelManifiesto? Declarado(EnvioDeRespuesta envio, string id) =>
        envio.Manifiesto?.FirstOrDefault(a => a.Id == id);

    /// <summary>¿La respuesta nombra ese adjunto (en el manifiesto o en <c>fotos</c>)?</summary>
    public static bool Nombra(EnvioDeRespuesta envio, string id) => Declarados(envio).Contains(id, StringComparer.Ordinal);

    /// <summary>Los ids declarados que todavía no llegaron bien.</summary>
    public static IReadOnlyList<string> Faltan(RespuestaRecibida r) =>
        [.. Declarados(r.Envio).Where(id => r.FotosRecibidas?.Any(f => f.Id == id) != true)];

    /// <summary>
    /// K2-8 — El estado del paquete. La carta muerta manda; después la versión retirada en revisión (K3 3: el registro la
    /// guarda como estado propio); después el cierre a mano (respuesta 14 del PO); después, Completo si no falta nada
    /// (una respuesta sin adjuntos pasa directo).
    /// </summary>
    public static EstadoDelPaquete Estado(RespuestaRecibida r) =>
        r.Estado == EstadoDeRecepcion.CartaMuerta ? EstadoDelPaquete.CartaMuerta
            : r.Estado == EstadoDeRecepcion.VersionRetirada ? EstadoDelPaquete.VersionRetirada
            : r.Cierre is not null ? EstadoDelPaquete.CerradoSinAdjunto
            : Faltan(r).Count == 0 ? EstadoDelPaquete.Completo
            : EstadoDelPaquete.Incompleto;

    /// <summary>
    /// Lo que se contesta en <c>paquete</c>; null con la pieza apagada (el teléfono hace lo de siempre). K3 3 — Una
    /// VersionRetirada también lleva <c>faltan</c>: sus adjuntos se reciben igual mientras el administrador decide.
    /// </summary>
    public RespuestaDelPaquete? Contestar(RespuestaRecibida? r) =>
        !Encendida || r is null ? null
            : new(Estado(r), Estado(r) is EstadoDelPaquete.Incompleto or EstadoDelPaquete.VersionRetirada ? Faltan(r) : []);

    /// <summary>Respuesta 12 del PO — Sólo Completo y CerradoSinAdjunto cuentan en totales y exportes.</summary>
    public static bool Cuenta(RespuestaRecibida r) => Estado(r) is EstadoDelPaquete.Completo or EstadoDelPaquete.CerradoSinAdjunto;

    /// <summary>
    /// Respuesta 13 del PO — Un incompleto está «trabado» si desde el último contacto del teléfono (no desde que llegaron
    /// los datos) pasó al menos <see cref="PlazoDeTrabado"/>.
    /// </summary>
    public bool Trabado(RespuestaRecibida r, DateTimeOffset ahora) =>
        Estado(r) == EstadoDelPaquete.Incompleto && ahora - (r.UltimoContacto ?? r.RecibidaEn) >= PlazoDeTrabado;

    /// <summary>
    /// K2-8 — Un adjunto contra lo que declaró el manifiesto: el tipo, los bytes y la huella, para todo tipo. null = coincide
    /// (o no hay manifiesto, o la pieza está apagada: no hay contra qué verificar). Si no coincide, el motivo: el adjunto
    /// se rechaza y sigue en <c>faltan</c>.
    /// </summary>
    public string? Verificar(AdjuntoDelManifiesto? declarado, string? tipo, byte[] cuerpo) =>
        Verificar(declarado, tipo, cuerpo.LongLength, Huella(cuerpo));

    /// <summary>
    /// K2-8 y K2-12 — Lo mismo con el largo y la huella ya medidos: la subida por partes los mide leyendo el archivo como
    /// flujo, sin juntarlo en memoria (un video no entra en un byte[]).
    /// </summary>
    public string? Verificar(AdjuntoDelManifiesto? declarado, string? tipo, long bytes, string huella)
    {
        if (!Encendida || declarado is null) return null;
        if (!MismoTipo(declarado.Tipo, tipo)) return $"el adjunto va como {declarado.Tipo}, como lo declaró el manifiesto (llegó {tipo ?? "sin tipo"})";
        if (bytes != declarado.Bytes) return $"llegaron {bytes} bytes y el manifiesto declaró {declarado.Bytes}";
        return huella == declarado.Sha256 ? null : $"la huella SHA-256 no coincide con la del manifiesto (llegó {huella})";
    }

    /// <summary>
    /// Respuesta 14 del PO — Cerrar a mano un incompleto sin el adjunto que no va a llegar. Motivo y firma obligatorios
    /// (400); sólo un Incompleto (409). Devuelve el registro cerrado o el rechazo.
    /// </summary>
    public (int Status, string Detalle, RespuestaRecibida? Cerrada) Cerrar(RespuestaRecibida r, string? motivo, string? firma, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(motivo) || string.IsNullOrWhiteSpace(firma))
            return (400, "el cierre sin adjunto pide motivo y firma (respuesta 14 del PO)", null);
        var estado = Estado(r);
        if (estado != EstadoDelPaquete.Incompleto)
            return (409, $"sólo se cierra a mano un registro incompleto; este está {estado}", null);
        return (200, "cerrado sin adjunto", r with { Cierre = new CierreSinAdjunto(motivo.Trim(), firma.Trim(), ahora) });
    }

    /// <summary>
    /// ADR-0004, K3 3 — La decisión del administrador sobre una VersionRetirada, con motivo y firma obligatorios (400, como
    /// el cierre de la respuesta 14 del PO). «aceptar» la devuelve a la regla de siempre (Completo o Incompleto según sus
    /// adjuntos); «rechazar» la pasa a carta muerta con el motivo. Ya decidida, o en otro estado: 409.
    /// </summary>
    public static (int Status, string Detalle, RespuestaRecibida? Decidida) Decidir(RespuestaRecibida r, string? decision, string? motivo, string? firma,
        DateTimeOffset ahora)
    {
        if (decision is not ("aceptar" or "rechazar"))
            return (400, "la decisión es «aceptar» o «rechazar»", null);
        if (string.IsNullOrWhiteSpace(motivo) || string.IsNullOrWhiteSpace(firma))
            return (400, "la decisión pide motivo y firma", null);
        if (r.Decision is { } previa)
            return (409, $"ya se decidió «{previa.Decision}» el {previa.En:yyyy-MM-dd HH:mm}Z", null);
        if (r.Estado != EstadoDeRecepcion.VersionRetirada)
            return (409, $"sólo se decide una respuesta de una versión retirada; esta está {Estado(r)}", null);
        var tomada = new DecisionDelAdministrador(decision, motivo.Trim(), firma.Trim(), ahora);
        return decision == "aceptar"
            ? (200, "aceptada por el administrador", r with { Estado = EstadoDeRecepcion.Aceptada, Decision = tomada })
            : (200, "rechazada por el administrador", r with
            {
                Estado = EstadoDeRecepcion.CartaMuerta,
                Motivo = $"rechazada por el administrador: {tomada.Motivo} ({r.Motivo})",
                Decision = tomada
            });
    }

    public static string Huella(byte[] cuerpo) => Convert.ToHexString(SHA256.HashData(cuerpo)).ToLowerInvariant();

    /// <summary>K2-12 — La huella de un archivo leído como flujo, sin cargarlo en memoria.</summary>
    public static string Huella(Stream flujo) => Convert.ToHexString(SHA256.HashData(flujo)).ToLowerInvariant();

    /// <summary>¿Es JPEG lo que declara el manifiesto (o, sin manifiesto, la forma vieja: sólo fotos)?</summary>
    public static bool EsJpeg(AdjuntoDelManifiesto? declarado) => declarado is null || MismoTipo("image/jpeg", declarado.Tipo);

    /// <summary>El MIME sin parámetros («audio/mp4; codecs=…» = «audio/mp4»), sin mirar mayúsculas.</summary>
    private static bool MismoTipo(string esperado, string? llegado) =>
        llegado is not null && string.Equals(esperado.Split(';')[0].Trim(), llegado.Split(';')[0].Trim(), StringComparison.OrdinalIgnoreCase);
}
