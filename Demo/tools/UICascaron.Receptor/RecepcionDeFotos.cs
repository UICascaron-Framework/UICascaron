using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;

namespace UICascaron.Receptor;

/// <summary>
/// camera.capture — La capa HTTP de las fotos (las reglas están en FotosRecibidas.cs):
///   PUT /respuestas/{clave}/fotos/{id}   image/jpeg → 201 recibida, 200 repetida, 400/403/404/409/413/415/422
///   GET /respuestas/{clave}/fotos/{id}   la foto, para verla (con cuentas, sólo su dueño; ajena = 404)
/// ADR-0004, K2-8 — Con la pieza del paquete completo encendida, el PUT recibe adjuntos de todo tipo según el manifiesto
/// (también como PUT /respuestas/{clave}/adjuntos/{id}) y la contestación suma «paquete» = {estado, faltan}.
/// Con --ingreso-api (ADR-0002) o --oidc-emisor, las dos exigen un token válido, como /respuestas.
/// </summary>
internal static class RecepcionDeFotos
{
    public static void Mapear(WebApplication app, FotosRecibidas fotos, bool conAutenticacion)
    {
        async Task<IResult> Subir(string clave, string id, HttpContext http, ILogger<Program> log)
        {
            var dueno = http.User.FindFirst("sub")?.Value;
            if (fotos.Revisar(clave, id, dueno) is { } antes)
                return Resultado(antes.Status, antes.Detalle, clave, id);
            if (http.Request.ContentLength > FotosRecibidas.LimiteDeBytes)
                return Resultado(413, $"la foto pasa de {FotosRecibidas.LimiteDeBytes / (1024 * 1024)} MB", clave, id);

            // El límite se aplica leyendo, también sin Content-Length: no se junta en memoria más de lo permitido.
            using var cuerpo = new MemoryStream();
            var buffer = new byte[81920];
            int leidos;
            while ((leidos = await http.Request.Body.ReadAsync(buffer, http.RequestAborted)) > 0)
            {
                if (cuerpo.Length + leidos > FotosRecibidas.LimiteDeBytes)
                    return Resultado(413, $"la foto pasa de {FotosRecibidas.LimiteDeBytes / (1024 * 1024)} MB", clave, id);
                cuerpo.Write(buffer, 0, leidos);
            }

            var recibido = fotos.RecibirAdjunto(clave, id, dueno, http.Request.ContentType, cuerpo.ToArray());
            log.LogInformation("adjuntos: {Clave}/{Id} ({Bytes} bytes) → {Status} {Detalle}{Paquete}", clave, id, cuerpo.Length,
                recibido.Status, recibido.Detalle, recibido.Paquete is { } p ? $" · paquete {p.Estado}, faltan {p.Faltan.Count}" : "");
            return Resultado(recibido.Status, recibido.Detalle, clave, id, recibido.Paquete);
        }

        var subir = app.MapPut("/respuestas/{clave}/fotos/{id}", Subir);
        var subirAdjunto = app.MapPut("/respuestas/{clave}/adjuntos/{id}", Subir);

        var ver = app.MapGet("/respuestas/{clave}/fotos/{id}", (string clave, string id, HttpContext http) =>
            fotos.Buscar(clave, id, http.User.FindFirst("sub")?.Value, conAutenticacion) is { } archivo
                ? Results.File(archivo.Ruta, archivo.Tipo)
                : Results.NotFound());

        if (conAutenticacion)
        {
            subir.RequireAuthorization(AutenticacionDelReceptor.Politica);
            subirAdjunto.RequireAuthorization(AutenticacionDelReceptor.Politica);
            ver.RequireAuthorization(AutenticacionDelReceptor.Politica);
        }
    }

    private static IResult Resultado(int status, string detalle, string clave, string id, RespuestaDelPaquete? paquete = null) =>
        Results.Json(new { status, detalle, clave, id, paquete }, JsonDelContrato.Opciones, statusCode: status);
}
