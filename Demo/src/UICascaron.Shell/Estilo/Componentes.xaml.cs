namespace UICascaron.Shell.Estilo;

/// <summary>
/// ADR-0003 — Los estilos de las pantallas propias del cascarón (Componentes.xaml), hechos sólo con las claves de
/// <see cref="Tokens"/>. App los suma a sus recursos después de los tokens.
/// </summary>
public partial class Componentes : ResourceDictionary
{
    public Componentes() => InitializeComponent();

    /// <summary>Un estilo de los componentes desde código (por ejemplo, las filas de DiagnosticoPage).</summary>
    public static Style Estilo(string clave) =>
        Application.Current?.Resources.TryGetValue(clave, out var valor) == true && valor is Style estilo
            ? estilo
            : throw new InvalidOperationException($"Componentes: no está el estilo «{clave}». ¿App sumó Estilo.Componentes a sus recursos?");
}
