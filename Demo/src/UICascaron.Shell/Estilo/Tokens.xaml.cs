namespace UICascaron.Shell.Estilo;

/// <summary>
/// T1-12 — Los tokens de UICascaron como recursos del cascarón. Tokens.xaml se genera con scripts/tokens.py desde
/// estilo/tokens.json, la misma fuente de la hoja del contenido; App los suma a sus recursos antes de la primera pantalla.
/// </summary>
public partial class Tokens : ResourceDictionary
{
    public Tokens() => InitializeComponent();

    /// <summary>Un color de los tokens desde código (por ejemplo, la barra de navegación), una vez sumados a la app.</summary>
    public static Color Color(string clave) =>
        Application.Current?.Resources.TryGetValue(clave, out var valor) == true && valor is Color color
            ? color
            : throw new InvalidOperationException($"Tokens: no está el color «{clave}». ¿App sumó Estilo.Tokens a sus recursos?");
}
