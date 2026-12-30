namespace UICascaron.Core.Auth;

/// <summary>
/// El PO, 21/12/2026, K3 1 — Las reglas de la credencial propia del teléfono, sin MAUI (las prueba Core.Tests). La
/// credencial la emite la API a una sesión con cuenta, sirve sólo para subir y se guarda en el almacén seguro del
/// sistema (SecureStorage, que usa la Keystore), una por dueño de las filas («api:{usuario.id}»).
/// </summary>
public static class CredencialDelTelefono
{
    /// <summary>La clave del almacén seguro para la credencial de un dueño.</summary>
    public static string ClaveDe(string dueno) => "credencial-de-equipo." + dueno;

    /// <summary>La clave del almacén seguro con los dueños que tienen credencial guardada (el almacén no se puede recorrer).</summary>
    public const string ClaveDelIndice = "credencial-de-equipo.duenos";

    /// <summary>
    /// Se pide después de cada ingreso, alta o renovación con cuenta, sólo si ese dueño no la tiene guardada: pedirla
    /// otra vez reemplaza la anterior en la API, así que no se pide de más.
    /// </summary>
    /// <param name="segundoPlanoEncendido">D3 — La credencial se usa, y por eso se pide, sólo si <c>sync.segundoPlano</c>
    /// no está en <c>apagado</c>.</param>
    public static bool HayQuePedirla(bool conCuentaDeLaApi, bool segundoPlanoEncendido, string? dueno, bool yaLaTiene) =>
        conCuentaDeLaApi && segundoPlanoEncendido && !string.IsNullOrEmpty(dueno) && !yaLaTiene;

    /// <summary>
    /// D3 — La configuración del equipo puede llegar después del ingreso (sin cuenta da 401): cuando el ajuste
    /// <c>sync.segundoPlano</c> deja de estar en <c>apagado</c>, la sesión vuelve a mirar si falta la credencial. Las
    /// demás condiciones (cuenta válida, dueño, que no la tenga) las sigue decidiendo <see cref="HayQuePedirla"/>.
    /// </summary>
    public static bool HayQueRevisarlaAlCambiarElAjuste(UICascaron.Core.Sync.SegundoPlano anterior, UICascaron.Core.Sync.SegundoPlano nuevo) =>
        anterior == UICascaron.Core.Sync.SegundoPlano.Apagado && nuevo != UICascaron.Core.Sync.SegundoPlano.Apagado;

    /// <summary>
    /// Al cerrar sesión, o al revisar después de un envío: la credencial de un dueño se olvida cuando ese dueño ya no es
    /// el de la sesión y no le quedan pendientes. Si le quedan, se guarda hasta que salgan (cerrar la sesión no borra lo
    /// pendiente, P4: el trabajo de fondo lo sigue mandando con ella).
    /// </summary>
    public static bool HayQueOlvidarla(string dueno, string? duenoDeLaSesion, int pendientesDelDueno) =>
        dueno != duenoDeLaSesion && pendientesDelDueno <= 0;

    /// <summary>El índice de dueños, como texto: una lista separada por saltos de línea, sin repetidos.</summary>
    public static IReadOnlyList<string> LeerIndice(string? texto) =>
        (texto ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();

    public static string EscribirIndice(IEnumerable<string> duenos) => string.Join('\n', duenos.Distinct(StringComparer.Ordinal));
}
