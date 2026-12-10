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
    private static Assembly? _registrado;

    /// <summary>
    /// T1-8 — La app dice cuál es su ensamblado (en Program.cs: <c>ContentInfo.Usar(typeof(App).Assembly)</c>). Sin
    /// registro se usa el ensamblado de entrada, que en Blazor WebAssembly es el de la app; en pruebas o en un
    /// prerender del servidor no lo es, y ahí el registro es necesario.
    /// </summary>
    public static void Usar(Assembly deLaApp) => _registrado = deLaApp;

    private static Assembly DeLaApp => _registrado ?? Assembly.GetEntryAssembly()
        ?? throw new InvalidOperationException("ContentInfo: no hay ensamblado de entrada; registrá el de la app con ContentInfo.Usar(typeof(App).Assembly) en Program.cs.");

    // Cada dato por separado (Lazy): si falta la versión, el nombre igual se puede leer.
    private static readonly Lazy<string> _nombre = new(() => Metadato("NombreDeLaApp") ?? "UICascaron");
    private static readonly Lazy<VersionSemantica> _version = new(() => VersionSemantica.Parse(
        Metadato("ContenidoVersion") ?? throw new InvalidOperationException(
            $"ContentInfo: el ensamblado «{DeLaApp.GetName().Name}» no declara el AssemblyMetadata «ContenidoVersion». ¿Es el de la app? Registralo con ContentInfo.Usar.")));
    private static readonly Lazy<DeclaracionDelContenido> _declaracion = new(LeerDeclaracion);
    private static readonly Lazy<bool> _sinListo = new(() =>
        string.Equals(Metadato("ContenidoSinListo"), "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// El nombre que muestran la cabecera, la puerta de sesión y los títulos: el AssemblyMetadata «NombreDeLaApp» del
    /// .csproj de la app («UICascaron» si no lo pone).
    /// </summary>
    public static string NombreDeLaApp => _nombre.Value;

    /// <summary>
    /// P7 — SemVer del contenido, con +commit si el empaquetador lo pasó: el AssemblyMetadata «ContenidoVersion» del
    /// .csproj de la app (versionado/contenido.json o -p:ContenidoVersion).
    /// </summary>
    public static VersionSemantica Version => _version.Value;

    /// <summary>P3, P12 — declaracion-del-contenido.json, embebido en el ensamblado de la app.</summary>
    public static DeclaracionDelContenido Declaracion => _declaracion.Value;

    /// <summary>
    /// P2, R-0012 — La variante defectuosa a propósito de la demo de la vuelta atrás: se dibuja pero no avisa «Listo».
    /// Es el AssemblyMetadata «ContenidoSinListo» del ensamblado de la app, que deja build/UICascaron.Content.Kit.targets
    /// cuando se compila con -p:ContenidoSinListo=true («guion.sh publicar sin-listo»).
    /// </summary>
    public static bool SinListo => _sinListo.Value;

    private static string? Metadato(string clave) =>
        DeLaApp.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == clave)?.Value;

    private static DeclaracionDelContenido LeerDeclaracion()
    {
        using var stream = DeLaApp.GetManifestResourceStream("declaracion-del-contenido.json")
            ?? throw new InvalidOperationException($"ContentInfo: declaracion-del-contenido.json no está embebido en «{DeLaApp.GetName().Name}».");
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
