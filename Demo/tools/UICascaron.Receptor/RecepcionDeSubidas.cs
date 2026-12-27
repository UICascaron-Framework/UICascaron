using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;
using UICascaron.Core.Contracts;

namespace UICascaron.Receptor;

/// <summary>
/// ADR-0004, K2-12 — La capa HTTP de la subida reanudable (las reglas están en SubidasPorPartes.cs), con la misma
/// autorización que el PUT del adjunto:
///   HEAD   /respuestas/{clave}/adjuntos/{id}/subida   → 200 + Upload-Offset, Upload-Length, Upload-Complete, Upload-Limit; 404
///   PUT    /respuestas/{clave}/adjuntos/{id}/subida   Content-Range: bytes a-b/L → 204; la última, lo del PUT entero; 400/409/413/422
///   DELETE /respuestas/{clave}/adjuntos/{id}/subida   → 204
/// Los encabezados toman los nombres del borrador del IETF (Upload-Offset, Upload-Complete con ?1/?0), pero el protocolo
/// es propio: no hay creación, ni PATCH, ni respuestas 1xx. /fotos/{id} no tiene subida por partes.
/// </summary>
internal static class RecepcionDeSubidas
{
    public const string Ruta = "/respuestas/{clave}/adjuntos/{id}/subida";

    public static void Mapear(WebApplication app, SubidasPorPartes subidas, bool conAutenticacion)
    {
        static string? Dueno(HttpContext http) => http.User.FindFirst("sub")?.Value;

        var consultar = app.MapMethods(Ruta, [HttpMethods.Head], (string clave, string id, HttpContext http) =>
        {
            var r = subidas.Consultar(clave, id, Dueno(http));
            if (r.Status == 200)
            {
                Encabezados(http, r);
                http.Response.Headers["Upload-Complete"] = r.Completo ? "?1" : "?0";
                http.Response.Headers["Upload-Limit"] = string.Create(CultureInfo.InvariantCulture,
                    $"max-size={subidas.MaximoDelAdjunto}, max-append-size={subidas.MaximoDeLaParte}, max-age={(long)(r.Vence ?? SubidasPorPartes.Vencimiento).TotalSeconds}");
            }
            http.Response.Headers.CacheControl = "no-store";
            return Results.StatusCode(r.Status);
        });

        var poner = app.MapPut(Ruta, async (string clave, string id, HttpContext http, ILogger<Program> log) =>
        {
            // K2-4 — Sin mínimo de tasa del cuerpo, como el PUT del adjunto: el corte por falta de avance lo hace el vigía
            // del teléfono. El tope del cuerpo de Kestrel (MaxRequestBodySize) se fija al de una parte, sea cual sea su valor
            // por defecto: una parte más grande no se lee.
            if (http.Features.Get<IHttpMinRequestBodyDataRateFeature>() is { } tasa) tasa.MinDataRate = null;
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } tope) tope.MaxRequestBodySize = subidas.MaximoDeLaParte;

            var rango = http.Request.Headers.ContentRange.ToString();
            var r = await subidas.PonerParteAsync(clave, id, Dueno(http), rango.Length == 0 ? null : rango, http.Request.ContentLength,
                http.Request.Body, http.RequestAborted);
            log.LogInformation("subida por partes: {Clave}/{Id} {Rango} → {Status} {Detalle} (confirmados {Offset} de {Largo})",
                clave, id, rango, r.Status, r.Detalle, r.Desplazamiento, r.Largo);
            Encabezados(http, r);
            if (r.Completo) http.Response.Headers["Upload-Complete"] = "?1";
            return r.Status == 204
                ? Results.NoContent()
                : Results.Json(new { status = r.Status, detalle = r.Detalle, clave, id, paquete = r.Paquete }, JsonDelContrato.Opciones, statusCode: r.Status);
        });

        var descartar = app.MapDelete(Ruta, (string clave, string id, HttpContext http) =>
        {
            var r = subidas.Descartar(clave, id, Dueno(http));
            Encabezados(http, r);
            return r.Status == 204 ? Results.NoContent() : Results.Json(new { status = r.Status, detalle = r.Detalle, clave, id },
                JsonDelContrato.Opciones, statusCode: r.Status);
        });

        if (conAutenticacion)
        {
            consultar.RequireAuthorization(AutenticacionDelReceptor.PoliticaDeSubida);
            poner.RequireAuthorization(AutenticacionDelReceptor.PoliticaDeSubida);
            descartar.RequireAuthorization(AutenticacionDelReceptor.PoliticaDeSubida);
        }
    }

    private static void Encabezados(HttpContext http, RespuestaDeSubida r)
    {
        if (r.Desplazamiento is { } n) http.Response.Headers["Upload-Offset"] = n.ToString(CultureInfo.InvariantCulture);
        if (r.Largo is { } l) http.Response.Headers["Upload-Length"] = l.ToString(CultureInfo.InvariantCulture);
    }
}
