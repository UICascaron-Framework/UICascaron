using System.Reflection;
using System.Text;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Contenido;

namespace UICascaron.Content.Bridge;

/// <summary>
/// Lo que este paquete de contenido sabe de sí mismo: su versión y lo que declara necesitar.
/// </summary>
public static class ContentInfo
{
    /// <summary>
    /// T1-7 — El ensamblado de la app (en Blazor WebAssembly, el de entrada). La librería no sabe de qué app es: la
    /// versión, el nombre y la declaración los pone cada app en su .csproj.
    /// </summary>
    private static Assembly DeLaApp => Assembly.GetEntryAssembly() ?? typeof(ContentInfo).Assembly;

    /// <summary>
    /// El nombre que muestran la cabecera, la puerta de sesión y los títulos: el AssemblyMetadata «NombreDeLaApp» del
    /// .csproj de la app («UICascaron» si no lo pone).
    /// </summary>
    public static string NombreDeLaApp { get; } = Metadato("NombreDeLaApp") ?? "UICascaron";

    /// <summary>
    /// P7 — SemVer del contenido, con +commit si el empaquetador lo pasó: el AssemblyMetadata «ContenidoVersion» del
    /// .csproj de la app (versionado/contenido.json o -p:ContenidoVersion).
    /// </summary>
    public static VersionSemantica Version { get; } = VersionSemantica.Parse(
        Metadato("ContenidoVersion") ?? throw new InvalidOperationException("La app no declara el AssemblyMetadata «ContenidoVersion»."));

    /// <summary>P3, P12 — declaracion-del-contenido.json, embebido en el ensamblado de la app.</summary>
    public static DeclaracionDelContenido Declaracion { get; } = LeerDeclaracion();

    private static string? Metadato(string clave) =>
        DeLaApp.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == clave)?.Value;

    private static DeclaracionDelContenido LeerDeclaracion()
    {
        using var stream = DeLaApp.GetManifestResourceStream("declaracion-del-contenido.json")
            ?? throw new InvalidOperationException("declaracion-del-contenido.json no está embebido en el contenido de la app.");
        using var lector = new StreamReader(stream, Encoding.UTF8);
        return JsonDelContrato.Leer<DeclaracionDelContenido>(lector.ReadToEnd());
    }
}

/// <summary>
/// La parte del manifiesto del paquete que escribe quien programa el contenido (el empaquetador le suma la
/// versión y el motor mínimo para formar <see cref="ManifiestoContenido"/>).
/// </summary>
/// <param name="CompatibleConPuente">Rango con techo de versiones del puente con las que este contenido funciona.</param>
/// <param name="Capabilities">P12 — requires: sin ellas el actualizador no activa el paquete; optional: el contenido degrada.</param>
public sealed record DeclaracionDelContenido(RangoDeVersion CompatibleConPuente, CapacidadesDelContenido Capabilities);
