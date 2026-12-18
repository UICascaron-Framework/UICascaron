using UICascaron.Core.Contracts;
using UICascaron.Core.Update;

namespace UICascaron.Core.Auth;

/// <summary>
/// ADR-0002 §2 — Las piezas de autenticación con que se compiló el cascarón. Hoy, la pieza B (ingreso con cuenta,
/// -p:FcIngreso=Ninguno|Api|Oidc). La pieza A (desbloqueo con la seguridad del sistema operativo) suma su propiedad
/// acá y su condición en <see cref="RequisitosDelContenido"/>: el predicado de compatibilidad no cambia.
/// </summary>
/// <param name="Ingreso">Dispositivo (FcIngreso=Ninguno), Api u Oidc.</param>
public sealed record PiezasDeAutenticacion(ModoDeSesion Ingreso)
{
    /// <summary>Los valores de -p:FcIngreso. El .csproj del cascarón rechaza cualquier otro al compilar.</summary>
    public static IReadOnlyList<string> ValoresDeIngreso { get; } = ["Ninguno", "Api", "Oidc"];

    /// <summary>ADR-0002 §3 — La versión de auth.session que sabe leer las piezas nuevas (el modo «api» de SesionInformada).</summary>
    public static VersionSemantica SesionPorPiezas { get; } = VersionSemantica.Parse("2.0.0");

    /// <summary>
    /// Lee -p:FcIngreso. Vacío = Ninguno (los valores por defecto son los mínimos, ADR-0002 §2). Sin distinguir
    /// mayúsculas, como las demás propiedades del cascarón. Un valor desconocido no se adivina: <see cref="FormatException"/>.
    /// </summary>
    public static ModoDeSesion LeerIngreso(string? valor) =>
        (valor ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "ninguno" => ModoDeSesion.Dispositivo,
            "api" => ModoDeSesion.Api,
            "oidc" => ModoDeSesion.Oidc,
            var otro => throw new FormatException($"FcIngreso «{otro}» no es Ninguno, Api ni Oidc.")
        };

    /// <summary>
    /// ADR-0002 — El modo de ingreso ya no se configura aparte: Api → Formulario (auth.signInWithPassword), Oidc →
    /// Navegador (auth.signIn, code + PKCE, RFC 8252), sin cuenta → null.
    /// </summary>
    public ModoDeIngreso? ModoDeIngreso => Ingreso switch
    {
        ModoDeSesion.Api => Auth.ModoDeIngreso.Formulario,
        ModoDeSesion.Oidc => Auth.ModoDeIngreso.Navegador,
        _ => null
    };

    /// <summary>
    /// ADR-0002 §3 «El puente» — Con una pieza nueva activa, el cascarón no activa un contenido que no declare
    /// auth.session 2.0.0 o más en requires (lo aplica PredicadoDeCompatibilidad). Oidc ya existía con auth.session 1.x
    /// y no exige nada nuevo.
    /// </summary>
    public IReadOnlyList<RequisitoDelCascaron> RequisitosDelContenido => Ingreso switch
    {
        ModoDeSesion.Api => [new RequisitoDelCascaron("auth.session", SesionPorPiezas, "el ingreso con cuenta contra la API del producto")],
        _ => []
    };
}
