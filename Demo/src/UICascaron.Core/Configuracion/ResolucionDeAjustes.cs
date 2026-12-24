using System.Text.Json;

namespace UICascaron.Core.Configuracion;

/// <summary>De qué capa sale el valor que rige. En el puente va en minúsculas: fijo, sugerido, usuario, defecto.</summary>
public enum ModoDeAjuste { Fijo, Sugerido, Usuario, Defecto }

/// <summary>
/// El «Ajuste» del puente (config.get, config.set): el valor que rige, de qué capa sale, el motivo del administrador
/// si es fijo, la fecha de la elección si es del usuario, y si la clave es libre (nunca se niega).
/// </summary>
public sealed record AjusteResuelto(string Clave, JsonElement Valor, ModoDeAjuste Modo, string? Motivo, DateTimeOffset? Fecha, bool Libre)
{
    /// <summary>El modo como va en el puente.</summary>
    public string ModoEnElPuente => Modo.ToString().ToLowerInvariant();
}

/// <summary>
/// El resultado de resolver: un ajuste por clave vigente del esquema, más lo que el acuse informa (K2-5): las claves
/// del administrador que el esquema no conoce (o ya retiró) y los ajustes del administrador que no rigen (un fijo
/// sobre una clave no fijable, o un valor que no es del tipo).
/// </summary>
public sealed record ResultadoDeResolucion(
    IReadOnlyList<AjusteResuelto> Ajustes,
    IReadOnlyList<string> ClavesDesconocidas,
    IReadOnlyList<string> ClavesQueNoRigen)
{
    public AjusteResuelto? Buscar(string clave) => Ajustes.FirstOrDefault(a => a.Clave == clave);
}

/// <summary>
/// ADR-0005 en borrador, K2-1 en el teléfono y K2-13 — La resolución, función pura: por clave, fijo &gt; usuario &gt;
/// sugerido &gt; defecto. Un fijo sobre una clave no fijable no rige; tampoco una clave que el esquema no conoce o ya
/// retiró; las dos cosas salen en el resultado para el acuse. Un sugerido nunca pisa la elección del usuario, porque
/// el usuario está antes en el orden. La clave de acceso no admite elección del usuario (respuesta 9 del PO).
/// </summary>
public static class ResolucionDeAjustes
{
    public static ResultadoDeResolucion Resolver(
        EsquemaDeAjustes esquema, CapaDelAdministrador? capa, IReadOnlyDictionary<string, EleccionDelUsuario> elecciones)
    {
        var desconocidas = new List<string>();
        var noRigen = new List<string>();
        var fijos = new Dictionary<string, AjusteDelAdministrador>(StringComparer.Ordinal);
        var sugeridos = new Dictionary<string, AjusteDelAdministrador>(StringComparer.Ordinal);

        foreach (var a in capa?.Ajustes ?? [])
        {
            var d = esquema.Buscar(a.Clave);
            if (d is null) { Agregar(desconocidas, a.Clave); continue; }
            if (!d.Admite(a.Valor) || (a.Modo == ModoDelAdministrador.Fijo && !d.Fijable)) { Agregar(noRigen, a.Clave); continue; }
            (a.Modo == ModoDelAdministrador.Fijo ? fijos : sugeridos)[a.Clave] = a;
        }

        var ajustes = new List<AjusteResuelto>();
        foreach (var d in esquema.Vigentes)
        {
            if (fijos.TryGetValue(d.Clave, out var f))
                ajustes.Add(new(d.Clave, f.Valor, ModoDeAjuste.Fijo, f.Motivo, null, d.Libre));
            else if (d.Clave != EsquemaDeAjustes.ClaveDeAcceso && elecciones.TryGetValue(d.Clave, out var e) && d.Admite(e.Valor))
                ajustes.Add(new(d.Clave, e.Valor, ModoDeAjuste.Usuario, null, e.Fecha, d.Libre));
            else if (sugeridos.TryGetValue(d.Clave, out var s))
                ajustes.Add(new(d.Clave, s.Valor, ModoDeAjuste.Sugerido, s.Motivo, null, d.Libre));
            else
                ajustes.Add(new(d.Clave, d.Defecto, ModoDeAjuste.Defecto, null, null, d.Libre));
        }

        return new(ajustes, desconocidas, noRigen);
    }

    private static void Agregar(List<string> lista, string clave)
    {
        if (!lista.Contains(clave)) lista.Add(clave);
    }
}
