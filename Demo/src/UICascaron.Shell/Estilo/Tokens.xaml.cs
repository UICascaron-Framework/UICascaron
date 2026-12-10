namespace UICascaron.Shell.Estilo;

/// <summary>
/// T1-12 — Los tokens de UICascaron como recursos del cascarón. Tokens.xaml se genera con scripts/tokens.py desde
/// estilo/tokens.json, la misma fuente de la hoja del contenido; App los suma a sus recursos antes de la primera pantalla.
/// </summary>
public partial class Tokens : ResourceDictionary
{
    public Tokens() => InitializeComponent();
}
