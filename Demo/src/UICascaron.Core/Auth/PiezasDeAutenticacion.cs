using UICascaron.Core.Contracts;
using UICascaron.Core.Update;

namespace UICascaron.Core.Auth;

/// <summary>ADR-0002 §2, pieza A — El desbloqueo con la seguridad del sistema operativo (-p:FcDesbloqueo).</summary>
public enum PiezaDeDesbloqueo
{
    /// <summary>Por defecto: sin desbloqueo. DesbloqueoLocal.NoDisponible en todos los modos y auth.enableUnlock contesta CapacidadNoDisponible.</summary>
    Ninguno,

    /// <summary>
    /// Desbloqueo obligatorio, con cuenta o sin ella: lo activa el cascarón (no se ofrece ni se puede rechazar) y, si
    /// el teléfono no cumple <see cref="ReglaDelDesbloqueo"/>, la app no abre y dice el motivo.
    /// </summary>
    Sistema
}

/// <summary>
/// ADR-0002 §2 — Las piezas de autenticación con que se compiló el cascarón: la pieza B (ingreso con cuenta,
/// -p:FcIngreso=Ninguno|Api|Oidc) y la pieza A (desbloqueo con la seguridad del sistema operativo,
/// -p:FcDesbloqueo=Ninguno|Sistema). Cada una suma su condición en <see cref="RequisitosDelContenido"/>: el predicado
/// de compatibilidad no cambia.
/// </summary>
/// <param name="Ingreso">Dispositivo (FcIngreso=Ninguno), Api u Oidc.</param>
/// <param name="Desbloqueo">Ninguno (por defecto) o Sistema.</param>
public sealed record PiezasDeAutenticacion(ModoDeSesion Ingreso, PiezaDeDesbloqueo Desbloqueo = PiezaDeDesbloqueo.Ninguno)
{
    /// <summary>Los valores de -p:FcIngreso. El .csproj del cascarón rechaza cualquier otro al compilar.</summary>
    public static IReadOnlyList<string> ValoresDeIngreso { get; } = ["Ninguno", "Api", "Oidc"];

    /// <summary>Los valores de -p:FcDesbloqueo. El .csproj del cascarón rechaza cualquier otro al compilar.</summary>
    public static IReadOnlyList<string> ValoresDeDesbloqueo { get; } = ["Ninguno", "Sistema"];

    /// <summary>
    /// ADR-0002 §3 — La versión de auth.session que sabe leer las piezas nuevas (el modo «api» de SesionInformada). La
    /// pieza A exige la misma: un contenido 2.0.0 no sabe que «dispositivo» puede estar bloqueada (eso es del 2.1.0),
    /// pero el cascarón lo tapa con su pantalla de desbloqueo y el despachador le rechaza los datos.
    /// </summary>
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
    /// Lee -p:FcDesbloqueo. Vacío = Ninguno (ADR-0002 §2, los valores por defecto son los mínimos). Sin distinguir
    /// mayúsculas. Un valor desconocido no se adivina: <see cref="FormatException"/>.
    /// </summary>
    public static PiezaDeDesbloqueo LeerDesbloqueo(string? valor) =>
        (valor ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "ninguno" => PiezaDeDesbloqueo.Ninguno,
            "sistema" => PiezaDeDesbloqueo.Sistema,
            var otro => throw new FormatException($"FcDesbloqueo «{otro}» no es Ninguno ni Sistema.")
        };

    /// <summary>Con -p:FcDesbloqueo=Sistema: el desbloqueo es obligatorio y tapa el contenido mientras está bloqueada.</summary>
    public bool ConDesbloqueo => Desbloqueo == PiezaDeDesbloqueo.Sistema;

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
    /// ADR-0002 §3 «El puente» — Con una pieza nueva activa (Api o Sistema), el cascarón no activa un contenido que no
    /// declare auth.session 2.0.0 o más en requires (lo aplica PredicadoDeCompatibilidad). Oidc ya existía con
    /// auth.session 1.x y no exige nada nuevo. Con las dos piezas, un solo requisito que nombra las dos.
    /// </summary>
    public IReadOnlyList<RequisitoDelCascaron> RequisitosDelContenido
    {
        get
        {
            var razones = new List<string>(2);
            if (Ingreso == ModoDeSesion.Api) razones.Add("el ingreso con cuenta contra la API del producto");
            if (ConDesbloqueo) razones.Add("el desbloqueo con la seguridad del teléfono");
            return razones.Count == 0 ? [] : [new RequisitoDelCascaron("auth.session", SesionPorPiezas, string.Join(" y ", razones))];
        }
    }
}
