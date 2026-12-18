using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Contenido;

namespace UICascaron.Core.Update;

/// <summary>
/// P3 — El predicado único de compatibilidad, evaluado antes de activar un paquete:
///
///   puente ∈ compatibleConPuente
///   ∧ ∀ r ∈ requires: r.id ∈ catálogo ∧ versión(catálogo[r.id]) ∈ r.rango
///   ∧ motor ≥ mínimo
///   ∧ ∀ p ∈ requisitos propios del cascarón: p.id ∈ requires ∧ piso(requires[p.id]) ≥ p.mínima   (ADR-0002 §3)
///
/// Evalúa las tres dimensiones siempre, aunque la primera ya falle, para que el diagnóstico diga TODO lo que falta.
/// <c>optional</c> no entra: lo resuelve el contenido con el handshake (P12).
/// </summary>
public sealed class PredicadoDeCompatibilidad : IPredicadoDeCompatibilidad
{
    public ResultadoDeCompatibilidad Evaluar(ManifiestoContenido manifiesto, IEntornoDelCascaron entorno)
    {
        var motivos = MotivosDelContrato(manifiesto, entorno);

        // El mínimo es el mayor entre lo que pide el paquete y el piso del producto (C-3 de E01): un paquete no puede
        // pedir MENOS que 94. Si no se pudo leer la versión del WebView, no se activa: no se sabe si alcanza.
        var minimo = Math.Max(manifiesto.Motor.AndroidWebView, ParametrosDeProducto.WebViewMinimo);
        if (entorno.VersionMayorDelWebView is not int webView)
            motivos.Add($"motor: no se pudo leer la versión del WebView (mínimo {minimo})");
        else if (webView < minimo)
            motivos.Add($"motor: WebView {webView} < mínimo {minimo}");

        return new ResultadoDeCompatibilidad(motivos.Count == 0, motivos);
    }

    public ResultadoDeCompatibilidad EvaluarContrato(ManifiestoContenido manifiesto, IEntornoDelCascaron entorno)
    {
        var motivos = MotivosDelContrato(manifiesto, entorno);
        return new ResultadoDeCompatibilidad(motivos.Count == 0, motivos);
    }

    private static List<string> MotivosDelContrato(ManifiestoContenido manifiesto, IEntornoDelCascaron entorno)
    {
        var motivos = new List<string>();

        if (!manifiesto.CompatibleConPuente.Contiene(entorno.VersionDelPuente))
            motivos.Add($"puente {entorno.VersionDelPuente} fuera de {manifiesto.CompatibleConPuente}");

        foreach (var requisito in manifiesto.Capabilities.Requires)
        {
            var entrada = entorno.Catalogo.FirstOrDefault(e => string.Equals(e.Id, requisito.Id, StringComparison.Ordinal));
            if (entrada is null)
                motivos.Add($"requires «{requisito.Id}»: el catálogo del cascarón no la tiene");
            else if (!requisito.Rango.Contiene(entrada.Version))
                motivos.Add($"requires «{requisito.Id}»: versión {entrada.Version} fuera de {requisito.Rango}");
        }

        // ADR-0002 §3 «El puente» — Con una pieza de autenticación nueva (hoy, el ingreso Api) el contenido tiene que
        // declarar en requires la versión de la capacidad que sabe leer sus valores y estados nuevos: un contenido
        // viejo, o uno que la tiene como optional, no se activa (los enums del puente son estrictos). El cascarón
        // sigue con el contenido anterior que sí la declare.
        foreach (var propio in entorno.RequisitosPropios)
        {
            var declarado = manifiesto.Capabilities.Requires.FirstOrDefault(r => string.Equals(r.Id, propio.Id, StringComparison.Ordinal));
            if (declarado is null)
                motivos.Add($"requires «{propio.Id}»: no está declarada y este cascarón exige {propio.Minima} o más ({propio.Motivo})");
            else if (declarado.Rango.Piso < propio.Minima)
                motivos.Add($"requires «{propio.Id}»: pide {declarado.Rango} y este cascarón exige {propio.Minima} o más ({propio.Motivo})");
        }

        return motivos;
    }
}
