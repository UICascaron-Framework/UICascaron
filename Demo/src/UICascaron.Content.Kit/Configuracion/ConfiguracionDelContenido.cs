using System.Text.Json;
using UICascaron.Content.Bridge;
using UICascaron.Core.Contracts;

namespace UICascaron.Content.Configuracion;

/// <summary>
/// ADR-0005 en borrador — Lo que el contenido sabe de la configuración: la última respuesta de config.get, que se vuelve
/// a pedir cuando llega config.changed. Las pantallas la leen para mostrar cada ajuste con su candado o su «sugerido».
/// El contenido NO resuelve: muestra lo que resolvió el cascarón (K2-1).
/// </summary>
public sealed class ConfiguracionDelContenido : IDisposable
{
    private readonly BridgeSession _sesion;
    private Task? _inicio;

    public ConfiguracionDelContenido(BridgeSession sesion, BridgeClient puente)
    {
        _sesion = sesion;
        Puente = puente;
        _sesion.EventoRecibido += AlRecibirEvento;
    }

    public BridgeClient Puente { get; }

    /// <summary>null mientras no se sepa, o si el cascarón no trae config.managed.</summary>
    public ConfiguracionInformada? Actual { get; private set; }

    /// <summary>El último config.changed que llegó, o null.</summary>
    public CambioDeConfiguracionInformado? UltimoCambio { get; private set; }

    public event Action? Cambio;

    /// <summary>El ajuste de una clave, o null si no está.</summary>
    public AjusteDelPuente? Ajuste(string clave) =>
        Actual?.Ajustes.FirstOrDefault(a => string.Equals(a.Clave, clave, StringComparison.Ordinal));

    /// <summary>Pide config.get una vez por arranque del contenido; después llega por config.changed.</summary>
    public Task IniciarAsync() => _inicio ??= LeerAsync();

    /// <summary>config.set y, si el cascarón lo aceptó, config.get otra vez. Negado, deja pasar la BridgeException (con su motivo).</summary>
    public async Task<AjusteDelPuente> FijarAsync(string clave, object? valor)
    {
        var ajuste = await Puente.ConfigSetAsync(clave, valor);
        await LeerAsync();
        return ajuste;
    }

    private async Task LeerAsync()
    {
        await _sesion.IniciarAsync();
        if (_sesion.Estado != EstadoDelPuente.Listo || !_sesion.Capacidad("config.managed").Disponible) return;
        try
        {
            Actual = await Puente.ConfigGetAsync();
        }
        catch (BridgeException)
        {
            // Un cascarón anterior a 2.5: la página dice que no hay configuración.
            Actual = null;
        }
        Cambio?.Invoke();
    }

    private void AlRecibirEvento(string metodo, JsonElement parametros)
    {
        if (metodo != "config.changed") return;
        UltimoCambio = parametros.Deserialize<CambioDeConfiguracionInformado>(JsonDelContrato.Opciones);
        _ = LeerAsync();
    }

    public void Dispose() => _sesion.EventoRecibido -= AlRecibirEvento;
}
