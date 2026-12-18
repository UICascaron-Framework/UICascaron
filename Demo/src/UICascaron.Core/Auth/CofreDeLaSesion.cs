using System.Security.Cryptography;
using System.Text;

namespace UICascaron.Core.Auth;

// ADR-0002, pieza A — El cofre que aguanta la rotación de la renovación. Dos claves:
//
//   — la clave del sistema (Keystore en Android, Keychain en iOS), atada a la autenticación del usuario: cada uso pide
//     la huella, el rostro, el PIN o el patrón. Sólo sella la clave de datos (ISelloDelSistema, en el Shell);
//   — la clave de datos: AES-256-GCM al azar, 32 bytes. Sellada por la del sistema queda en la tabla de configuración;
//     abierta queda en memoria (CofreDeLaSesion) mientras la app está desbloqueada, y nunca en disco en claro. El
//     arreglo de bytes se pone en cero al bloquear, pero al sellar y al abrir la clave cruza ISelloDelSistema como
//     texto base64, y esos strings de .NET no se pueden poner en cero: quedan en memoria hasta que los junte el
//     recolector. Es una limitación declarada (pasar el sello a byte[] la achica; no se hizo).
//
// Con cuenta, la renovación se guarda cifrada con la clave de datos (SobreDelCofre). Cuando la API o el emisor la rotan,
// se vuelve a cifrar con la clave de memoria, sin pedir la huella. Sin cuenta no hay nada que cifrar: abrir la clave de
// datos es la prueba de que la persona está (la puerta, ADR-0002 §2); lo guardado queda con la protección del sistema.

/// <summary>
/// La clave del sistema ya no sirve: se quitó el bloqueo de pantalla, se restauró una copia en otro teléfono, o lo
/// sellado no corresponde a esta clave. Con cuenta, se pide la cuenta; sin cuenta, se vuelve a configurar el cofre.
/// </summary>
public sealed class ClaveInvalidadaException(string mensaje, Exception? causa = null) : Exception(mensaje, causa);

/// <summary>
/// ADR-0002 §2 — Con -p:FcDesbloqueo=Sistema el teléfono no cumple <see cref="ReglaDelDesbloqueo"/> (Android 11 o más y
/// bloqueo de pantalla): la app no abre y el cascarón muestra su pantalla propia con <see cref="Exception.Message"/>.
/// </summary>
public sealed class TelefonoSinDesbloqueoException(string motivo) : Exception(motivo);

/// <summary>
/// La clave del sistema operativo que sella la clave de datos. La implementa el Shell por plataforma
/// (Auth/CofreDeSesion.cs en Android, Platforms/iOS/Auth/CofreDeSesion.cs en iOS). Cada llamada a sellar o abrir
/// muestra el diálogo del sistema.
/// </summary>
public interface ISelloDelSistema
{
    /// <summary>Crea una clave del sistema nueva (borra la anterior) y sella <paramref name="texto"/> después del diálogo.</summary>
    /// <exception cref="ExcepcionDeAutenticacion">La persona canceló, o el sistema no pudo autenticar.</exception>
    Task<string> SellarAsync(string texto, CancellationToken ct);

    /// <summary>Abre lo sellado después del diálogo del sistema.</summary>
    /// <exception cref="ClaveInvalidadaException">La clave no está, se invalidó o no corresponde.</exception>
    /// <exception cref="ExcepcionDeAutenticacion">La persona canceló, o el sistema no pudo autenticar.</exception>
    Task<string> AbrirAsync(string sellado, CancellationToken ct);

    /// <summary>Borra la clave del sistema. Lo sellado que quede es ilegible.</summary>
    void Borrar();
}

/// <summary>
/// El formato de lo que se cifra con la clave de datos: «v1.{nonce}.{cifrado}.{etiqueta}», cada parte en base64.
/// AES-256-GCM con nonce de 12 bytes al azar y etiqueta de 16 (los tamaños que AesGcm admite en todas las plataformas
/// del cascarón). El propósito («fc.sesion.renovacion») va como dato asociado: un sobre no se puede usar para otra cosa.
/// Función pura; se prueba en Core.Tests/Auth.
/// </summary>
public static class SobreDelCofre
{
    public const string Version = "v1";
    public const int BytesDeClave = 32;
    public const int BytesDeNonce = 12;
    public const int BytesDeEtiqueta = 16;

    /// <summary>El dato asociado de la renovación cifrada.</summary>
    public const string PropositoDeLaRenovacion = "fc.sesion.renovacion";

    public static string Cifrar(ReadOnlySpan<byte> clave, string texto, string proposito)
    {
        ValidarClave(clave);
        var nonce = RandomNumberGenerator.GetBytes(BytesDeNonce);
        var claro = Encoding.UTF8.GetBytes(texto);
        var cifrado = new byte[claro.Length];
        var etiqueta = new byte[BytesDeEtiqueta];
        using (var aes = new AesGcm(clave, BytesDeEtiqueta))
            aes.Encrypt(nonce, claro, cifrado, etiqueta, Encoding.UTF8.GetBytes(proposito));
        CryptographicOperations.ZeroMemory(claro);
        return string.Join('.', Version, Convert.ToBase64String(nonce), Convert.ToBase64String(cifrado), Convert.ToBase64String(etiqueta));
    }

    /// <exception cref="ClaveInvalidadaException">El sobre no tiene el formato, o no corresponde a la clave o al propósito.</exception>
    public static string Descifrar(ReadOnlySpan<byte> clave, string sobre, string proposito)
    {
        ValidarClave(clave);
        var partes = sobre.Split('.');
        if (partes.Length != 4 || partes[0] != Version)
            throw new ClaveInvalidadaException("La sesión guardada no tiene el formato esperado.");
        byte[] nonce, cifrado, etiqueta;
        try
        {
            nonce = Convert.FromBase64String(partes[1]);
            cifrado = Convert.FromBase64String(partes[2]);
            etiqueta = Convert.FromBase64String(partes[3]);
        }
        catch (FormatException ex)
        {
            throw new ClaveInvalidadaException("La sesión guardada no tiene el formato esperado.", ex);
        }
        if (nonce.Length != BytesDeNonce || etiqueta.Length != BytesDeEtiqueta)
            throw new ClaveInvalidadaException("La sesión guardada no tiene el formato esperado.");

        var claro = new byte[cifrado.Length];
        try
        {
            using var aes = new AesGcm(clave, BytesDeEtiqueta);
            aes.Decrypt(nonce, cifrado, etiqueta, claro, Encoding.UTF8.GetBytes(proposito));
            return Encoding.UTF8.GetString(claro);
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new ClaveInvalidadaException("La sesión guardada no corresponde a la clave de este teléfono.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(claro);
        }
    }

    private static void ValidarClave(ReadOnlySpan<byte> clave)
    {
        if (clave.Length != BytesDeClave) throw new ArgumentException($"La clave de datos tiene {clave.Length} bytes y no {BytesDeClave}.");
    }
}

/// <summary>
/// La clave de datos y su ciclo: se configura (se crea y se sella) o se abre con el diálogo del sistema, queda en
/// memoria mientras la app está desbloqueada, y se olvida al bloquear. Cifrar y descifrar con ella no pide nada.
/// </summary>
public sealed class CofreDeLaSesion(ISelloDelSistema sello)
{
    private readonly object _cerrojo = new();
    private byte[]? _clave;

    /// <summary>¿La clave de datos está en memoria? (después de configurar o abrir, hasta <see cref="Cerrar"/>).</summary>
    public bool Abierto
    {
        get { lock (_cerrojo) return _clave is not null; }
    }

    /// <summary>
    /// Crea una clave de datos nueva y la sella con una clave del sistema nueva (un diálogo). Lo cifrado con la clave
    /// anterior deja de abrirse. Devuelve la clave sellada, que el llamador guarda.
    /// </summary>
    public async Task<string> ConfigurarAsync(CancellationToken ct)
    {
        var nueva = RandomNumberGenerator.GetBytes(SobreDelCofre.BytesDeClave);
        var texto = Convert.ToBase64String(nueva);
        var sellada = await sello.SellarAsync(texto, ct).ConfigureAwait(false);
        Fijar(nueva);
        return sellada;
    }

    /// <summary>Abre la clave sellada con el diálogo del sistema y la deja en memoria.</summary>
    /// <exception cref="ClaveInvalidadaException">La clave del sistema no sirve, o lo abierto no es una clave de datos.</exception>
    public async Task AbrirAsync(string sellada, CancellationToken ct)
    {
        var texto = await sello.AbrirAsync(sellada, ct).ConfigureAwait(false);
        byte[] clave;
        try
        {
            clave = Convert.FromBase64String(texto);
        }
        catch (FormatException ex)
        {
            throw new ClaveInvalidadaException("Lo sellado no es una clave de datos.", ex);
        }
        if (clave.Length != SobreDelCofre.BytesDeClave) throw new ClaveInvalidadaException("Lo sellado no es una clave de datos.");
        Fijar(clave);
    }

    /// <summary>Cifra con la clave de memoria, sin diálogo (la rotación de la renovación).</summary>
    /// <exception cref="InvalidOperationException">El cofre está cerrado.</exception>
    public string Cifrar(string texto, string proposito)
    {
        lock (_cerrojo) return SobreDelCofre.Cifrar(_clave ?? throw new InvalidOperationException("El cofre está cerrado."), texto, proposito);
    }

    /// <exception cref="InvalidOperationException">El cofre está cerrado.</exception>
    /// <exception cref="ClaveInvalidadaException">El sobre no corresponde a esta clave.</exception>
    public string Descifrar(string sobre, string proposito)
    {
        lock (_cerrojo) return SobreDelCofre.Descifrar(_clave ?? throw new InvalidOperationException("El cofre está cerrado."), sobre, proposito);
    }

    /// <summary>Al bloquear: la clave de datos sale de memoria (se pone en cero). Para volver a usarla, <see cref="AbrirAsync"/>.</summary>
    public void Cerrar() => Fijar(null);

    /// <summary>Cierra y borra la clave del sistema: lo sellado queda ilegible.</summary>
    public void Borrar()
    {
        Cerrar();
        sello.Borrar();
    }

    private void Fijar(byte[]? clave)
    {
        lock (_cerrojo)
        {
            if (_clave is not null) CryptographicOperations.ZeroMemory(_clave);
            _clave = clave;
        }
    }
}
