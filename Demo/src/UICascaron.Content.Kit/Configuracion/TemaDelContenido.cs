using System.Text.Json;
using Microsoft.JSInterop;
using UICascaron.Content.Bridge;

namespace UICascaron.Content.Configuracion;

/// <summary>
/// El PO, 20/12/2026 (pregunta 5) — «El tema es del usuario, por accesibilidad»: el valor resuelto de ui.tema
/// (sugerencia del administrador más la elección del usuario, que el administrador no puede fijar) pone o quita
/// html[data-theme="dark"] con js/tema.js. Cambia sin reiniciar: escucha <see cref="ConfiguracionDelContenido.Cambio"/>,
/// que llega con config.set desde Ajustes y con config.changed del cascarón.
/// </summary>
public sealed class TemaDelContenido(ConfiguracionDelContenido configuracion, IJSRuntime js) : IDisposable
{
    public const string Clave = "ui.tema";
    private Task? _inicio;

    public Task IniciarAsync() => _inicio ??= IniciarUnaVezAsync();

    /// <summary>«claro» u «oscuro» tal cual; cualquier otra cosa (o sin configuración) es «sistema».</summary>
    public static string Resolver(AjusteDelPuente? ajuste) =>
        ajuste is { Valor.ValueKind: JsonValueKind.String } a && a.Valor.GetString() is "claro" or "oscuro" ? a.Valor.GetString()! : "sistema";

    private async Task IniciarUnaVezAsync()
    {
        configuracion.Cambio += AlCambiar;
        await configuracion.IniciarAsync();
        await AplicarAsync();
    }

    private void AlCambiar() => _ = AplicarAsync();

    private async Task AplicarAsync()
    {
        // Sin configuración del cascarón (anterior a 2.5) no se toca lo guardado: el guion ya pintó desde ahí.
        if (configuracion.Actual is null) return;
        try { await js.InvokeVoidAsync("uicascaronTema.aplicar", Resolver(configuracion.Ajuste(Clave))); }
        catch (JSException) { /* sin js/tema.js en la página: el contenido queda en el tema claro */ }
    }

    public void Dispose() => configuracion.Cambio -= AlCambiar;
}
