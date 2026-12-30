using System.Text.Json;

namespace UICascaron.Core.Configuracion;

/// <summary>
/// El PO, 20/12/2026 (pregunta 5) — «El tema es del usuario, por accesibilidad». Lo que el cascarón decide del tema sin
/// depender de MAUI, para poder probarlo: el valor resuelto de ui.tema, si se ve oscuro, las claves de color de las
/// barras del sistema y el aviso al contenido cuando el sistema cambia de tema con la app abierta.
/// </summary>
public static class ResolucionDelTema
{
    public const string Clave = "ui.tema";
    public const string Sistema = "sistema";
    public const string Claro = "claro";
    public const string Oscuro = "oscuro";

    /// <summary>Función de js/tema.js (Content.Kit) que recibe el tema del sistema que ve el cascarón.</summary>
    public const string FuncionDelContenido = "uicascaronTema.sistema";

    /// <summary>«claro» u «oscuro» tal cual; cualquier otra cosa (o sin valor) es «sistema».</summary>
    public static string Resolver(string? valor) => valor is Claro or Oscuro ? valor : Sistema;

    /// <summary>El valor que rige de ui.tema (el usuario elige; el administrador sólo sugiere: la clave no es fijable).</summary>
    public static string Resolver(ServicioDeConfiguracion? servicio) =>
        servicio?.Obtener([Clave]).Ajustes.SingleOrDefault() is { Valor.ValueKind: JsonValueKind.String } a
            ? Resolver(a.Valor.GetString())
            : Sistema;

    /// <summary>Si la app se ve oscura: «oscuro», o «sistema» con el sistema oscuro.</summary>
    public static bool EsOscuro(string valor, bool sistemaOscuro) =>
        Resolver(valor) switch { Oscuro => true, Claro => false, _ => sistemaOscuro };

    /// <summary>
    /// Las claves exactas de Tokens.xaml para la barra de estado y la de navegación. Son claves exactas, no la base de
    /// un par: Tokens.Color() ya suma «Oscuro», y pasarle «SurfaceOscuro» pedía «SurfaceOscuroOscuro», que no existe.
    /// </summary>
    public static (string Estado, string Navegacion) ClavesDeLasBarras(bool oscuro) =>
        oscuro ? ("SurfaceOscuro", "BgOscuro") : ("PrimarioDeep", "Bg");

    /// <summary>
    /// El script que el cascarón evalúa en la vista cuando el sistema cambia de tema con la app abierta, o null si no
    /// hay que avisar. En Android la actividad no se recrea al cambiar el modo de la interfaz, y el WebView sigue
    /// respondiendo prefers-color-scheme con el tema del arranque: con «sistema», el contenido recibe el tema que ve
    /// el cascarón. Con «claro» u «oscuro» elegidos por el usuario, el cambio del sistema no mueve nada.
    /// </summary>
    public static string? ScriptAlContenido(string valor, bool sistemaOscuro) =>
        Resolver(valor) == Sistema
            ? $"(window.uicascaronTema && window.{FuncionDelContenido}({(sistemaOscuro ? "true" : "false")}), true)"
            : null;
}
