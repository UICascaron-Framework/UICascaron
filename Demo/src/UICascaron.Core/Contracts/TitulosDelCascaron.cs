namespace UICascaron.Core.Contracts;

/// <summary>
/// R-0008 — Los títulos que muestra el cascarón llevan el nombre de la app (su <c>ApplicationTitle</c>), no el del
/// framework. La plantilla «uicascaron-app» copia el código del cascarón sin procesar (<c>copyOnly</c>, para no
/// romper los <c>#if ANDROID</c>): un texto fijo llegaría igual a cada app hecha con ella.
/// </summary>
public static class TitulosDelCascaron
{
    /// <summary>El nombre que se muestra si la plataforma no informa el de la app.</summary>
    public const string PorDefecto = "UICascaron";

    /// <summary>El nombre de la app tal como lo informa la plataforma, o <see cref="PorDefecto"/> si viene vacío.</summary>
    public static string Nombre(string? nombreDeLaApp) =>
        string.IsNullOrWhiteSpace(nombreDeLaApp) ? PorDefecto : nombreDeLaApp.Trim();

    /// <summary>La barra de la pantalla del contenido: «Nombre · contenido 1.2.0+abc»; sin versión, sólo el nombre.</summary>
    public static string DelContenido(string? nombreDeLaApp, VersionSemantica? versionDelContenido) =>
        versionDelContenido is null ? Nombre(nombreDeLaApp) : $"{Nombre(nombreDeLaApp)} · contenido {versionDelContenido}";
}
