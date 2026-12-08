namespace UICascaron.Content;

/// <summary>
/// El cambio visible de la v2 de la PoC (contenido 1.1.0 o mayor): tarjeta de novedades en el Inicio y otro color de
/// cabecera. Lo enciende el .csproj con la constante CONTENIDO_NOVEDADES. En un producto real la v2 sería simplemente
/// otro código; acá se compilan las dos variantes desde el mismo fuente. Es de la app, no del framework (T1-7).
/// </summary>
public static class VarianteDeLaPoc
{
    public static bool ConNovedades { get; } =
#if CONTENIDO_NOVEDADES
        true;
#else
        false;
#endif
}
