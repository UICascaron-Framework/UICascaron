using System.Globalization;
using UICascaron.Core.Auth;

namespace UICascaron.Receptor.IngresoApi;

/// <summary>
/// El panel de la demo (el PO, 20/12/2026: el administrador genera el código de alta, resetea la cuenta, ve con qué
/// forma, cuándo y desde qué equipo entró cada persona y revoca un equipo). Son comandos del receptor, como
/// «cuenta-nueva»; corren en otro proceso y el receptor en marcha relee el archivo de cuentas cuando cambia. La imagen del
/// QR la arma el panel del producto: acá se imprimen el código y el enlace que el QR lleva.
/// </summary>
internal static class ComandosDeCuentas
{
    /// <summary>
    /// 72 h por defecto: alcanza para entregar el código un viernes y canjearlo el lunes, por el medio que elija el
    /// administrador, sin dejar vivo más de lo necesario un código que abre una cuenta (sirve una vez y otro lo anula).
    /// </summary>
    public const int HorasPorDefecto = 72;

    /// <summary>El esquema del enlace del QR, por defecto el de la app de la demo (-p:FcEsquemaDeAlta, por defecto su ApplicationId).</summary>
    public const string EsquemaPorDefecto = "com.uicascaron.demo";

    /// <summary>La salida del comando, o null si <paramref name="args"/> no es uno de estos comandos.</summary>
    public static int? Ejecutar(string[] args, TextWriter salida, TextWriter error, DateTimeOffset? ahora = null)
    {
        if (args.Length == 0 || args[0] is not ("alta-nueva" or "cuenta-reseteo" or "cuenta-equipos" or "cuenta-revocar")) return null;
        // «--opcion valor» a mano: este archivo también compila en las pruebas de la compuerta, sin el host web.
        var opciones = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < args.Length; i++)
            if (args[i].StartsWith("--", StringComparison.Ordinal))
                opciones[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "";
        var archivo = opciones.GetValueOrDefault("cuentas");
        var usuario = opciones.GetValueOrDefault("usuario");
        var momento = ahora ?? DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(archivo) || string.IsNullOrWhiteSpace(usuario))
        {
            error.WriteLine($"uso: uicascaron-receptor {args[0]} --cuentas <archivo.json> --usuario <usuario> …  (uicascaron-receptor --help)");
            return 2;
        }
        try
        {
            switch (args[0])
            {
                case "alta-nueva":
                case "cuenta-reseteo":
                {
                    var horas = opciones.GetValueOrDefault("vence-horas") is { } h ? double.Parse(h, CultureInfo.InvariantCulture) : HorasPorDefecto;
                    if (horas <= 0) throw new ArgumentException("--vence-horas tiene que ser mayor que cero.");
                    var resetear = args[0] == "cuenta-reseteo";
                    var (cuenta, codigo) = CuentasDelReceptor.NuevoCodigo(archivo, usuario, opciones.GetValueOrDefault("nombre"), TimeSpan.FromHours(horas), momento, resetear);
                    salida.WriteLine(resetear
                        ? $"cuenta «{cuenta.Usuario}» (id {cuenta.Id}) reseteada: la clave y las sesiones anteriores dejan de servir; lo pendiente en el teléfono se conserva."
                        : $"cuenta «{cuenta.Usuario}» (id {cuenta.Id}) con código de alta en {Path.GetFullPath(archivo)}");
                    salida.WriteLine($"código de alta (se muestra una sola vez; vence {cuenta.Alta!.Vence:yyyy-MM-dd HH:mm}Z): {codigo}");
                    salida.WriteLine($"enlace (lo que lleva el QR): {CodigoDeAlta.Enlace(opciones.GetValueOrDefault("esquema") ?? EsquemaPorDefecto, codigo)}");
                    return 0;
                }
                case "cuenta-equipos":
                {
                    var cuenta = CuentasDelReceptor.LeerCuentas(archivo).FirstOrDefault(c => CuentasDelReceptor.Normalizar(c.Usuario) == CuentasDelReceptor.Normalizar(usuario));
                    if (cuenta is null) { error.WriteLine($"cuenta-equipos: no hay una cuenta «{usuario}»."); return 1; }
                    salida.WriteLine($"cuenta «{cuenta.Usuario}» (id {cuenta.Id}), generación {cuenta.Generacion}, {(cuenta.Clave is null ? "sin clave (alta pendiente)" : "con clave")}");
                    salida.WriteLine("fecha (UTC)          forma   equipo");
                    foreach (var i in cuenta.Ingresos)
                        salida.WriteLine($"{i.Cuando:yyyy-MM-dd HH:mm:ss}  {i.Forma,-6}  {(i.Equipo.Length > 0 ? i.Equipo : "(sin equipo)")}{(cuenta.RevocacionesDe(i.Equipo) > 0 ? "  (revocado)" : "")}");
                    // El PO, 21/12/2026, K3 1 — Qué equipos tienen credencial propia y cuándo la usaron por última vez.
                    salida.WriteLine(cuenta.Credenciales.Count == 0 ? "ningún equipo tiene credencial" : "credencial de equipo — último uso (UTC)");
                    foreach (var (equipo, credencial) in cuenta.Credenciales)
                        salida.WriteLine($"{equipo}  con credencial, último uso {credencial.UltimoUso:yyyy-MM-dd HH:mm:ss}");
                    return 0;
                }
                default:
                {
                    if (opciones.GetValueOrDefault("equipo") is not { Length: > 0 } equipo) { error.WriteLine("cuenta-revocar: falta --equipo <id>."); return 2; }
                    if (CuentasDelReceptor.Revocar(archivo, usuario, equipo) is not { } cuenta) { error.WriteLine($"cuenta-revocar: no hay una cuenta «{usuario}»."); return 1; }
                    salida.WriteLine($"equipo {equipo} revocado para «{cuenta.Usuario}»: sus tokens dejan de servir (401 en la renovación y en las respuestas).");
                    return 0;
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or IOException)
        {
            error.WriteLine($"{args[0]}: {ex.Message}");
            return 2;
        }
    }
}
