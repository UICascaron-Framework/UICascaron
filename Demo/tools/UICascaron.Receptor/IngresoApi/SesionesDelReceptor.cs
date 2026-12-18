using System.Security.Cryptography;
using UICascaron.Core.Update;

namespace UICascaron.Receptor.IngresoApi;

/// <summary>Lo que devuelven el ingreso y la renovación (la forma 200 del contrato de la ADR-0002).</summary>
internal sealed record SesionEmitida(string AccessToken, int ExpiraEn, string Renovacion, int RenovacionExpiraEn, string UsuarioId, string? Nombre)
{
    // El registro del receptor nunca muestra tokens.
    public override string ToString() => $"SesionEmitida {{ UsuarioId = {UsuarioId}, ExpiraEn = {ExpiraEn} }}";
}

/// <summary>Quién es el dueño de un token de acceso válido: «sub» = id de la cuenta.</summary>
internal sealed record IdentidadDelToken(string UsuarioId, string? Nombre);

internal enum ResultadoDelIngreso { Aceptado, Credenciales, Frenado }

/// <summary>
/// ADR-0002, pieza B — Los tokens del ingreso Api en el receptor didáctico. NO es una referencia para producción: todo
/// vive en memoria y se pierde al reiniciar (las sesiones vuelven a pedir la cuenta).
///
///   — tokens opacos aleatorios (32 bytes): el acceso vale <see cref="VidaDelAcceso"/> y la renovación
///     <see cref="VidaDeLaRenovacion"/> desde el ingreso, sin extenderse al renovar;
///   — rotación (RFC 9700 §4.14.2): cada renovación entrega una nueva y la vieja deja de valer; si alguien vuelve a
///     presentar una vieja, se revoca toda la sesión («one of them will present an invalidated refresh token, which
///     will inform the authorization server of the breach»);
///   — el cierre revoca el acceso y la renovación;
///   — freno a la prueba de claves: <see cref="IntentosPermitidos"/> fallas seguidas para un usuario → 429 durante
///     <see cref="Freno"/> (RFC 6585 §4, con Retry-After).
/// </summary>
internal sealed class SesionesDelReceptor(CuentasDelReceptor cuentas, IReloj reloj)
{
    public static readonly TimeSpan VidaDelAcceso = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan VidaDeLaRenovacion = TimeSpan.FromHours(8);
    public static readonly TimeSpan Freno = TimeSpan.FromSeconds(30);
    public const int IntentosPermitidos = 5;

    private sealed class Familia
    {
        public required string UsuarioId { get; init; }
        public required string? Nombre { get; init; }
        public required DateTimeOffset RenovacionVence { get; init; }
        public string Acceso { get; set; } = "";
        public DateTimeOffset AccesoVence { get; set; }
        public string Renovacion { get; set; } = "";
        public bool SucesorUsado { get; set; }
    }

    private sealed class Intentos
    {
        public int Fallas { get; set; }
        public DateTimeOffset? FrenadoHasta { get; set; }
        public DateTimeOffset UltimoIntento { get; set; }
    }

    /// <summary>Una renovación ya rotada: a qué sesión pertenecía, cuándo se rotó y qué par se entregó en su lugar.</summary>
    private sealed record Retirada(Familia Familia, DateTimeOffset Cuando, SesionEmitida Sucesor);

    /// <summary>
    /// Si la respuesta de una renovación se pierde, el teléfono reintenta con la vieja: dentro de esta ventana, y si el
    /// sucesor todavía no se usó, se le devuelve el mismo par en vez de tomarlo como reuso.
    /// </summary>
    public static readonly TimeSpan GraciaDeLaRenovacion = TimeSpan.FromSeconds(30);

    /// <summary>Lo que se guarda de los intentos de un usuario sin freno vigente se olvida después de esto.</summary>
    public static readonly TimeSpan OlvidoDeIntentos = TimeSpan.FromMinutes(15);

    private readonly object _cerrojo = new();
    private readonly Dictionary<string, Familia> _porAcceso = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Familia> _porRenovacion = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Retirada> _retiradas = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Intentos> _intentos = new(StringComparer.Ordinal);

    /// <summary>POST /sesion/ingreso. Con <see cref="ResultadoDelIngreso.Frenado"/>, <c>Esperar</c> es el Retry-After.</summary>
    public (ResultadoDelIngreso Resultado, SesionEmitida? Sesion, TimeSpan Esperar) Ingresar(string? usuario, string? clave)
    {
        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrEmpty(clave)) return (ResultadoDelIngreso.Credenciales, null, TimeSpan.Zero);
        var nombreNormalizado = CuentasDelReceptor.Normalizar(usuario);
        var ahora = reloj.Ahora;
        lock (_cerrojo)
        {
            // El intento se anota ANTES del PBKDF2: con pedidos en paralelo, cada uno cuenta y el freno salta igual.
            var intentos = _intentos.TryGetValue(nombreNormalizado, out var i) ? i : _intentos[nombreNormalizado] = new Intentos();
            if (intentos.FrenadoHasta is { } hasta)
            {
                if (hasta > ahora) return (ResultadoDelIngreso.Frenado, null, hasta - ahora);
                intentos.FrenadoHasta = null;
                intentos.Fallas = 0;
            }
            intentos.UltimoIntento = ahora;
            if (++intentos.Fallas >= IntentosPermitidos) intentos.FrenadoHasta = ahora + Freno;
        }

        // PBKDF2 fuera del cerrojo: tarda a propósito y no debe frenar a los demás.
        var cuenta = cuentas.Verificar(usuario, clave);

        lock (_cerrojo)
        {
            if (cuenta is null)
                return _intentos.TryGetValue(nombreNormalizado, out var i) && i.FrenadoHasta is { } hasta && hasta > ahora
                    ? (ResultadoDelIngreso.Frenado, null, hasta - ahora)
                    : (ResultadoDelIngreso.Credenciales, null, TimeSpan.Zero);

            _intentos.Remove(nombreNormalizado);
            Podar(ahora);
            var familia = new Familia { UsuarioId = cuenta.Id, Nombre = cuenta.Nombre ?? cuenta.Usuario, RenovacionVence = ahora + VidaDeLaRenovacion };
            return (ResultadoDelIngreso.Aceptado, Emitir(familia, ahora), TimeSpan.Zero);
        }
    }

    /// <summary>POST /sesion/renovacion. null = 401 (vencida, revocada, desconocida o reusada).</summary>
    public SesionEmitida? Renovar(string? renovacion)
    {
        if (string.IsNullOrEmpty(renovacion)) return null;
        var ahora = reloj.Ahora;
        lock (_cerrojo)
        {
            Podar(ahora);
            if (_porRenovacion.TryGetValue(renovacion, out var familia))
            {
                Quitar(familia);
                if (familia.RenovacionVence <= ahora) return null;
                var sucesor = Emitir(familia, ahora);
                _retiradas[renovacion] = new Retirada(familia, ahora, sucesor);
                return sucesor;
            }
            if (_retiradas.TryGetValue(renovacion, out var retirada))
            {
                // La respuesta pudo perderse: mismo par si es reciente y nadie usó el sucesor.
                if (ahora - retirada.Cuando <= GraciaDeLaRenovacion && !retirada.Familia.SucesorUsado
                    && retirada.Familia.Renovacion == retirada.Sucesor.Renovacion && _porRenovacion.ContainsKey(retirada.Sucesor.Renovacion))
                    return retirada.Sucesor;
                // RFC 9700 §4.14.2 — Una renovación ya rotada que vuelve: alguien la copió. Se revoca la sesión entera.
                Quitar(retirada.Familia);
            }
            return null;
        }
    }

    /// <summary>POST /sesion/cierre: revoca acceso y renovación. Siempre 204 (no dice si la renovación existía).</summary>
    public void Cerrar(string? renovacion)
    {
        if (string.IsNullOrEmpty(renovacion)) return;
        lock (_cerrojo)
        {
            if (_porRenovacion.TryGetValue(renovacion, out var familia)) Quitar(familia);
        }
    }

    /// <summary>Authorization: Bearer — la identidad del token de acceso, si es uno vigente.</summary>
    public IdentidadDelToken? Validar(string? acceso)
    {
        if (string.IsNullOrEmpty(acceso)) return null;
        lock (_cerrojo)
        {
            if (!_porAcceso.TryGetValue(acceso, out var f) || f.AccesoVence <= reloj.Ahora) return null;
            f.SucesorUsado = true;
            return new IdentidadDelToken(f.UsuarioId, f.Nombre);
        }
    }

    private SesionEmitida Emitir(Familia familia, DateTimeOffset ahora)
    {
        familia.Acceso = TokenNuevo();
        familia.AccesoVence = ahora + VidaDelAcceso;
        familia.Renovacion = TokenNuevo();
        familia.SucesorUsado = false;
        _porAcceso[familia.Acceso] = familia;
        _porRenovacion[familia.Renovacion] = familia;
        var acceso = (int)VidaDelAcceso.TotalSeconds;
        var renovacion = Math.Max(1, (int)(familia.RenovacionVence - ahora).TotalSeconds);
        return new SesionEmitida(familia.Acceso, Math.Min(acceso, renovacion), familia.Renovacion, renovacion, familia.UsuarioId, familia.Nombre);
    }

    /// <summary>La sesión deja de valer: su acceso y su renovación vigentes salen (las retiradas quedan para detectar el reuso).</summary>
    private void Quitar(Familia familia)
    {
        _porAcceso.Remove(familia.Acceso);
        _porRenovacion.Remove(familia.Renovacion);
    }

    /// <summary>Lo vencido no se guarda para siempre: el receptor de una demo puede correr días.</summary>
    private void Podar(DateTimeOffset ahora)
    {
        foreach (var (token, _) in _retiradas.Where(p => p.Value.Familia.RenovacionVence <= ahora).ToList()) _retiradas.Remove(token);
        foreach (var (usuario, _) in _intentos.Where(p => p.Value.FrenadoHasta is not { } h || h <= ahora)
                     .Where(p => ahora - p.Value.UltimoIntento > OlvidoDeIntentos).ToList())
            _intentos.Remove(usuario);
        foreach (var familia in _porRenovacion.Values.Where(f => f.RenovacionVence <= ahora).ToList()) Quitar(familia);
    }

    private static string TokenNuevo() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
