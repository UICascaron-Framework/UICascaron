using Microsoft.JSInterop;

namespace UICascaron.Content;

/// <summary>
/// El foco después de una acción (Knowledge-Blazor-WebAssembly §6.1: contrato de foco). Un botón que se deshabilita
/// mientras trabaja pierde el foco: al terminar, la página se lo devuelve, o lo lleva al título si cambió la vista.
/// El módulo es <c>wwwroot/js/foco.js</c>.
/// </summary>
public sealed class Foco(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? _modulo;

    private async ValueTask<IJSObjectReference> ModuloAsync() =>
        _modulo ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/foco.js");

    /// <summary>Enfoca el elemento del selector, sin desplazar.</summary>
    public async Task EnfocarAsync(string selector) => await (await ModuloAsync()).InvokeVoidAsync("enfocar", selector);

    /// <summary>Desplaza al principio y enfoca el título.</summary>
    public async Task AlInicioAsync(string selectorDelTitulo) =>
        await (await ModuloAsync()).InvokeVoidAsync("alInicio", selectorDelTitulo);

    /// <summary>Copia un texto al portapapeles.</summary>
    public async Task<bool> CopiarAsync(string texto) => await (await ModuloAsync()).InvokeAsync<bool>("copiar", texto);

    public async ValueTask DisposeAsync()
    {
        if (_modulo is not null)
        {
            try { await _modulo.DisposeAsync(); }
            catch (JSDisconnectedException) { }
        }
    }
}
