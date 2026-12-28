namespace UICascaron.Shell.Estilo;

/// <summary>
/// T1-12 — Los tokens de UICascaron como recursos del cascarón. Tokens.xaml se genera con scripts/tokens.py desde
/// estilo/tokens.json, la misma fuente de la hoja del contenido; App los suma a sus recursos antes de la primera pantalla.
/// </summary>
public partial class Tokens : ResourceDictionary
{
    public Tokens() => InitializeComponent();

    /// <summary>Un color de los tokens desde código, una vez sumados a la app. El PO, 20/12/2026 (pregunta 5): con el
    /// tema oscuro en uso devuelve el par «…Oscuro».</summary>
    public static Color Color(string clave) => ColorPorClave(Application.Current?.RequestedTheme == AppTheme.Dark ? clave + "Oscuro" : clave);

    /// <summary>Un color por su clave exacta, sin mirar el tema (para armar un AppThemeBinding desde código).</summary>
    public static Color ColorPorClave(string clave) =>
        Application.Current?.Resources.TryGetValue(clave, out var valor) == true && valor is Color color
            ? color
            : throw new InvalidOperationException($"Tokens: no está el color «{clave}». ¿App sumó Estilo.Tokens a sus recursos?");
}
