using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UICascaron.Core.Auth;

// La primera entrada con el ingreso Api (el PO, 20/12/2026): «No hay clave provisoria». El administrador habilita una o
// las dos formas de entrar la primera vez: A, el código de alta de un solo uso (con su QR), y B, la cuenta del teléfono
// (ADR-0002, pieza C, pendiente: 07-Red-Y-Autenticacion.md). Con el código, la persona elige su propia clave, que el
// administrador nunca conoce. El reseteo es un código nuevo: la clave y las sesiones anteriores dejan de servir.
//
//   GET  {api}/sesion/formas  → 200 {"codigo": bool, "cuentaDelTelefono": false} (público)
//   POST {api}/sesion/alta    {"codigo","clave","equipo"} → 200 SesionDeLaApi (como /sesion/ingreso)
//                             · 400 {"error":"codigo"} (venció, se usó, fue reemplazado o no existe: no dice cuál)
//                             · 400 {"error":"clave-corta"} · 403 {"error":"forma-no-habilitada"} · 429 + Retry-After

/// <summary>
/// El código de alta: 12 caracteres en base 32 de Crockford (sin I, L, O ni U), agrupados de a 4, de un generador
/// criptográfico (60 bits). El enlace del QR es «{esquema}://alta?codigo=XXXX-XXXX-XXXX»; siempre se puede escribir a mano.
/// </summary>
public static class CodigoDeAlta
{
    /// <summary>Base 32 de Crockford (https://www.crockford.com/base32.html): sin I, L, O ni U.</summary>
    public const string Alfabeto = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>Caracteres del código sin guiones: 12 × 5 bits = 60 bits.</summary>
    public const int Largo = 12;

    /// <summary>La ruta del enlace: {esquema}://alta?codigo=…</summary>
    public const string HostDelEnlace = "alta";

    /// <summary>
    /// El largo mínimo por defecto de la clave que elige la persona al canjear el código: 15, el de NIST SP 800-63B-4
    /// §3.1.1.2 para una clave que es el único factor (8 si sólo se usa junto con otro). El receptor lo toma de
    /// --clave-minima y lo hace cumplir; el teléfono no lo sabe de antemano: lo lee del 400 «clave-corta».
    /// </summary>
    public const int ClaveMinimaPorDefecto = 15;

    /// <summary>Un código nuevo, «XXXX-XXXX-XXXX». Se muestra una sola vez: el receptor guarda sólo su hash.</summary>
    public static string Generar() => Agrupar(RandomNumberGenerator.GetString(Alfabeto, Largo));

    /// <summary>
    /// Lo que la persona escribió, en la forma canónica «XXXX-XXXX-XXXX», o null si no es un código. Ignora mayúsculas,
    /// guiones y espacios; O se toma como 0, e I y L como 1 (Crockford: «accept both upper and lower case»).
    /// </summary>
    public static string? Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpio = new StringBuilder(Largo);
        foreach (var c in texto.ToUpperInvariant())
        {
            if (c == '-' || char.IsWhiteSpace(c)) continue;
            var d = c switch { 'O' => '0', 'I' or 'L' => '1', _ => c };
            if (Alfabeto.IndexOf(d, StringComparison.Ordinal) < 0 || limpio.Length == Largo) return null;
            limpio.Append(d);
        }
        return limpio.Length == Largo ? Agrupar(limpio.ToString()) : null;
    }

    /// <summary>«{esquema}://alta?codigo=XXXX-XXXX-XXXX»: lo que lleva el QR que arma el panel del producto.</summary>
    public static string Enlace(string esquema, string codigo) =>
        $"{esquema}://{HostDelEnlace}?codigo={Normalizar(codigo) ?? throw new ArgumentException("No es un código de alta.", nameof(codigo))}";

    /// <summary>El código de un enlace «{esquema}://alta?codigo=…», o null si el enlace no es de alta o no trae un código.</summary>
    public static string? LeerEnlace(string? enlace, string esquema)
    {
        if (!Uri.TryCreate(enlace, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, esquema, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, HostDelEnlace, StringComparison.OrdinalIgnoreCase))
            return null;
        foreach (var par in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var partes = par.Split('=', 2);
            if (partes.Length == 2 && partes[0] == "codigo") return Normalizar(Uri.UnescapeDataString(partes[1]));
        }
        return null;
    }

    /// <summary>
    /// Lo único que el receptor guarda del código: «sha256${hex}» de la forma canónica. Un hash rápido alcanza porque el
    /// código es aleatorio (60 bits, no una clave elegida), sirve una vez y vence; y permite buscarlo sin probar cuenta
    /// por cuenta.
    /// </summary>
    public static string Hash(string codigo)
    {
        var canonico = Normalizar(codigo) ?? throw new ArgumentException("No es un código de alta.", nameof(codigo));
        return "sha256$" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(canonico.Replace("-", "", StringComparison.Ordinal)))).ToLowerInvariant();
    }

    private static string Agrupar(string c) => $"{c[..4]}-{c[4..8]}-{c[8..]}";
}

/// <summary>
/// GET {api}/sesion/formas — Las formas de la primera entrada que el servidor habilitó; él las decide y las hace cumplir.
/// La cuenta del teléfono (pieza C) se anuncia siempre como no disponible en esta versión.
/// </summary>
public sealed record FormasDeAlta(bool Codigo, bool CuentaDelTelefono)
{
    /// <summary>Sin red (o sin respuesta), la pantalla muestra «Tengo un código de alta» y el servidor decide al canjear.</summary>
    public static readonly FormasDeAlta SinRed = new(true, false);

    /// <summary>Lee la respuesta 200. Lo que falte se toma como no habilitado.</summary>
    public static FormasDeAlta Leer(string json)
    {
        using var documento = JsonDocument.Parse(json);
        var r = documento.RootElement;
        bool Si(string nombre) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.True;
        // La pieza C no existe todavía: aunque un servidor diga que sí, el teléfono no la ofrece.
        return new FormasDeAlta(Si("codigo"), false);
    }
}
