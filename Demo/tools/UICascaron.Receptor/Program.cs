using System.Globalization;
using UICascaron.Core.Update;
using UICascaron.Receptor;
using UICascaron.Receptor.IngresoApi;

// «Receptor didáctico» (P11): un doble de prueba del lado servidor de la demo. Sirve el canal estático
// (CanalEstatico.cs), recibe las respuestas del outbox (RecepcionDeRespuestas.cs) y, con --ingreso-api, hace de API del
// producto para el ingreso con usuario y clave de la ADR-0002 (IngresoApi/). NO es un servidor de producción.
// La ayuda completa: «uicascaron-receptor --help» (Ayuda.Texto, abajo).

if (args.Length > 0 && args[0] is "--help" or "-h" or "ayuda")
{
    Console.WriteLine(Ayuda.Texto);
    return 0;
}

// ADR-0002 — «cuenta-nueva»: crea (o renueva la clave de) una cuenta de demo para --ingreso-api. La clave se genera
// acá, se muestra UNA vez al operador y en el archivo queda sólo su hash (PBKDF2-HMAC-SHA256).
if (args.Length > 0 && args[0] == "cuenta-nueva")
{
    var opciones = new ConfigurationBuilder().AddCommandLine(args[1..]).Build();
    var archivo = opciones["cuentas"];
    var usuario = opciones["usuario"];
    if (string.IsNullOrWhiteSpace(archivo) || string.IsNullOrWhiteSpace(usuario))
    {
        Console.Error.WriteLine("uso: uicascaron-receptor cuenta-nueva --cuentas <archivo.json> --usuario <usuario> [--nombre <nombre visible>] [--clave <clave>]");
        return 2;
    }
    // --clave: una clave elegida (por ejemplo «1234») para cuentas de prueba en desarrollo. No se muestra.
    var claveElegida = opciones["clave"];
    if (claveElegida is not null && claveElegida.Length == 0)
    {
        Console.Error.WriteLine("cuenta-nueva: --clave vino vacía");
        return 2;
    }
    var (cuenta, clave) = CuentasDelReceptor.CrearCuenta(archivo, usuario, opciones["nombre"], claveElegida: claveElegida);
    Console.WriteLine($"cuenta «{cuenta.Usuario}» (id {cuenta.Id}) guardada en {Path.GetFullPath(archivo)}");
    if (claveElegida is null)
        Console.WriteLine($"clave (se muestra una sola vez; si se pierde, se vuelve a correr este comando): {clave}");
    else
        Console.WriteLine("clave: la que pasaste con --clave (no se muestra). Es para cuentas de prueba en desarrollo: una clave corta no sirve fuera de ahí.");
    return 0;
}

// El PO, 20/12/2026 — El panel de la demo: alta-nueva, cuenta-reseteo, cuenta-equipos y cuenta-revocar
// (IngresoApi/ComandosDeCuentas.cs).
if (ComandosDeCuentas.Ejecutar(args, Console.Out, Console.Error) is { } salidaDelComando) return salidaDelComando;

var builder = WebApplication.CreateBuilder(args);
var raizDelCanal = builder.Configuration["canal"] ?? "salida/canal";
var carpetaDeDatos = builder.Configuration["datos"] ?? "salida/receptor";
// T1-6 — Los conjuntos de datos de referencia que sirve GET /referencias/{conjunto} ({conjunto}.json = { version, datos }).
var carpetaDeReferencias = builder.Configuration["referencias"] ?? "referencias";
IReloj reloj = builder.Configuration["ahora"] is { } ahora
    ? new RelojFijo(DateTimeOffset.Parse(ahora, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal))
    : new RelojDelSistema();

// ADR-0004, regla 10 y K2-8 — La pieza del paquete completo, por app (cada app corre su receptor): encendida por defecto,
// «--paquete-completo false» la apaga; la cifra de «trabado» en horas (respuesta 13 del PO), por defecto
// ReglaDelPaqueteCompleto.PlazoDeTrabadoPorDefecto. Las cuatro preguntas de la regla 10, en ReglaDelPaqueteCompleto.cs.
var reglaDelPaquete = new ReglaDelPaqueteCompleto(
    builder.Configuration.GetValue("paquete-completo", true),
    builder.Configuration["trabado-horas"] is { } horas
        ? TimeSpan.FromHours(double.Parse(horas, CultureInfo.InvariantCulture))
        : ReglaDelPaqueteCompleto.PlazoDeTrabadoPorDefecto);
// ADR-0004, K2-12 — El tamaño máximo de una parte de la subida reanudable (max-append-size de Upload-Limit), en KiB: por defecto
// los 4 MiB de la parte de la app más 1 MiB de margen (SubidasPorPartes.MaximoDeLaPartePorDefecto).
var maximoDeLaParte = builder.Configuration["parte-max-kib"] is { } kib
    ? long.Parse(kib, CultureInfo.InvariantCulture) * 1024
    : SubidasPorPartes.MaximoDeLaPartePorDefecto;
// Con --ingreso-api (ADR-0002) o --oidc-emisor, las respuestas exigen un token válido (AutenticacionDelReceptor.cs).
var conAutenticacion = AutenticacionDelReceptor.Configurar(builder, reloj);

var app = builder.Build();
AutenticacionDelReceptor.Usar(app, conAutenticacion);

app.MapGet("/salud", () => Results.Ok(new { estado = "ok", canal = Path.GetFullPath(raizDelCanal), ahora = reloj.Ahora }));
CanalEstatico.Mapear(app, raizDelCanal);
var almacenDeRespuestas = new AlmacenDeRespuestas(carpetaDeDatos);
// camera.capture — Las fotos de cada respuesta, junto a ella (FotosRecibidas.cs).
var fotosRecibidas = new FotosRecibidas(almacenDeRespuestas, carpetaDeDatos, reloj, reglaDelPaquete);
// ADR-0004, K2-12 — La subida reanudable, debajo del PUT de cada adjunto (SubidasPorPartes.cs). Lo vencido se barre al arrancar.
// ADR-0004, K3 8 (el video) — El tope de un adjunto entero por partes, en MiB: por defecto 2048, un valor inicial sin
// medir (SubidasPorPartes.MaximoDelAdjuntoPorDefecto). El PUT entero sigue con 10 MB.
var maximoDelAdjunto = builder.Configuration["reanudable-max-mib"] is { } mib
    ? long.Parse(mib, CultureInfo.InvariantCulture) * 1024 * 1024
    : SubidasPorPartes.MaximoDelAdjuntoPorDefecto;
var subidas = new SubidasPorPartes(almacenDeRespuestas, fotosRecibidas, carpetaDeDatos, reloj, reglaDelPaquete, maximoDeLaParte, maximoDelAdjunto);
var vencidas = subidas.BarrerVencidas();
RecepcionDeRespuestas.Mapear(app, almacenDeRespuestas, new RegistroDeDefiniciones(raizDelCanal, reloj), reloj, conAutenticacion, reglaDelPaquete, subidas);
RecepcionDeFotos.Mapear(app, fotosRecibidas, conAutenticacion);
RecepcionDeSubidas.Mapear(app, subidas, conAutenticacion);
RecepcionDeAcciones.Mapear(app, carpetaDeReferencias, carpetaDeDatos, reloj, conAutenticacion);
// ADR-0005 — La configuración en dos capas por equipo (RecepcionDeConfiguracion.cs).
RecepcionDeConfiguracion.Mapear(app, builder.Configuration["configuracion"] ?? "configuracion", carpetaDeDatos, reloj, conAutenticacion);

app.Logger.LogInformation("receptor didáctico: canal en {Canal}, respuestas en {Datos}, reloj {Ahora:yyyy-MM-dd HH:mm}Z",
    Path.GetFullPath(raizDelCanal), Path.GetFullPath(carpetaDeDatos), reloj.Ahora);
if (vencidas > 0) app.Logger.LogInformation("subida por partes: {Vencidas} parciales vencidos (7 días sin avance) se borraron al arrancar", vencidas);
app.Run();
return 0;

internal sealed class RelojDelSistema : IReloj
{
    public DateTimeOffset Ahora => DateTimeOffset.UtcNow;
}

internal sealed class RelojFijo(DateTimeOffset ahora) : IReloj
{
    public DateTimeOffset Ahora { get; } = ahora;
}

internal static class Ayuda
{
    public const string Texto = """
        uicascaron-receptor — receptor didáctico de DESARROLLO de UICascaron. NO es un servidor de producción.

        Uso:
          uicascaron-receptor [--urls http://0.0.0.0:8099] [--canal salida/canal] [--datos salida/receptor]
                              [--referencias referencias] [--configuracion configuracion] [--ahora 2026-12-01T00:00:00Z]
                              [--paquete-completo true|false] [--trabado-horas 48] [--parte-max-kib 5120]
                              [--reanudable-max-mib 2048]
                              [--ingreso-api <cuentas.json> [--formas-de-alta codigo] [--credencial-dias 180]
                               | --oidc-emisor <url> [--oidc-audiencia fc-receptor] [--oidc-ca <ca.crt>]]
          uicascaron-receptor cuenta-nueva --cuentas <cuentas.json> --usuario <usuario> [--nombre <nombre visible>]
                                           [--clave <clave>]
          uicascaron-receptor alta-nueva --cuentas <cuentas.json> --usuario <usuario> [--nombre <nombre visible>]
                                         [--vence-horas 72] [--esquema com.uicascaron.demo]
          uicascaron-receptor cuenta-reseteo --cuentas <cuentas.json> --usuario <usuario> [--vence-horas 72] [--esquema …]
          uicascaron-receptor cuenta-equipos --cuentas <cuentas.json> --usuario <usuario>
          uicascaron-receptor cuenta-revocar --cuentas <cuentas.json> --usuario <usuario> --equipo <id>
          uicascaron-receptor --help

        Opciones:
          --canal         carpeta del canal estático /{canal}/puente-{mayor}/… (por defecto salida/canal)
          --datos         carpeta donde se guardan las respuestas recibidas (por defecto salida/receptor); sus fotos,
                          en {datos}/fotos/{clave}/{id}.jpg (PUT /respuestas/{clave}/fotos/{id})
          --referencias   conjuntos de datos de referencia para GET /referencias/{conjunto} (por defecto referencias)
          --configuracion carpeta de la configuración por equipo para GET /referencias/configuracion: todos.json y
                          {instalacion}.json, la excepción de un equipo (por defecto configuracion)
          --ahora         fija el reloj del receptor (para ver qué pasa después del retiro de una definición)
          --paquete-completo  la regla del paquete completo (ADR-0004, K2-8; encendida por defecto): verifica cada
                          adjunto contra el manifiesto (tipo, bytes y SHA-256), contesta «paquete» = {estado, faltan}
                          a la respuesta y a cada adjunto, suma completas e incompletas a GET /respuestas, la vista
                          GET /respuestas/incompletas y el cierre POST /respuestas/{clave}/cierre {motivo, firma}.
                          «false» vuelve a lo de antes. Pensada para UNA instancia del receptor
          --trabado-horas horas sin contacto del teléfono para marcar «trabado» un incompleto (por defecto 48)
          --parte-max-kib tamaño máximo de una parte de la subida reanudable (ADR-0004, K2-12), en KiB: por defecto
                          5120 (la parte de 4 MiB de la app más un margen). Una parte más grande da 413. La subida
                          por partes (HEAD/PUT/DELETE /respuestas/{clave}/adjuntos/{id}/subida) pide la pieza del
                          paquete completo encendida; lo parcial queda en {datos}/parciales y vence a los 7 días sin avance
          --reanudable-max-mib tope de un adjunto entero por la subida reanudable (ADR-0004, K3 8: el video), en
                          MiB: por defecto 2048, un valor inicial sin medir. Un Upload-Length más grande da 413 en el
                          HEAD y en cada parte. El PUT entero sigue con 10 MB: un adjunto más grande sólo entra por partes
          --ingreso-api   ingreso con usuario y clave de la ADR-0002 (el cascarón compilado con -p:FcIngreso=Api):
                          atiende POST /sesion/ingreso, /sesion/renovacion y /sesion/cierre con las cuentas del archivo,
                          emite tokens opacos en memoria (acceso 5 min, renovación 8 h con rotación; se pierden al
                          reiniciar), frena 30 s después de 5 claves mal seguidas (429 con Retry-After) y exige
                          «Authorization: Bearer» en POST /respuestas, en las fotos y en los GET de respuestas («sub» = id de la cuenta)
          --formas-de-alta  con --ingreso-api, las formas de la primera entrada que habilita el administrador. Hoy
                          sólo «codigo» (POST /sesion/alta); sin la opción, ninguna. GET /sesion/formas las informa
                          ({codigo, cuentaDelTelefono: false}: la cuenta del teléfono todavía no existe)
          --clave-minima    con --ingreso-api, el largo mínimo de la clave nueva al canjear un código (15 por
                          defecto, NIST SP 800-63B-4 §3.1.1.2; 8 sólo si la clave va junto con otro factor). Vuelve
                          en el 400 {"error":"clave-corta","minimo":N}
          --credencial-dias con --ingreso-api, los días sin uso tras los que la credencial del teléfono deja de
                          servir (180 por defecto). La pide una sesión con cuenta en POST /sesion/credencial-de-equipo
                          {"equipo":"<id>"}; va como «Authorization: Equipo <credencial>» y sirve sólo para subir
                          (POST /respuestas, fotos y adjuntos, subida por partes y cierre); en otro punto, 403
          --oidc-emisor   valida el JWT de un emisor OIDC (-p:FcIngreso=Oidc; sin verificar en la demo). Excluyente
                          con --ingreso-api

        Cuentas de demo (--ingreso-api):
          «cuenta-nueva» genera una clave aleatoria, la muestra UNA vez y guarda en el archivo sólo su hash
          (PBKDF2-HMAC-SHA256, 600 000 iteraciones, sal por cuenta). Volver a correrlo con el mismo usuario le da una
          clave nueva y conserva su id (el dueño de lo pendiente en el teléfono es «api:{id}»). No commitees ese archivo.
          Con «--clave <clave>» usa esa clave en vez de generar una y no la muestra: es para cuentas de prueba en
          desarrollo (por ejemplo «--clave 1234»); una clave corta no sirve fuera de ahí.

        Primera entrada con código de alta (--ingreso-api con --formas-de-alta codigo):
          «alta-nueva» crea la cuenta sin clave si no existe y genera un código de alta de un solo uso (12 caracteres
          en base 32 de Crockford, XXXX-XXXX-XXXX) que vence en --vence-horas (72 por defecto: entregarlo un viernes
          y canjearlo el lunes). Imprime UNA vez el código y el enlace del QR, {esquema}://alta?codigo=XXXX-XXXX-XXXX;
          el archivo guarda sólo su hash. Un código nuevo anula el anterior. Al canjearlo, la persona elige su clave.
          «cuenta-reseteo» borra la clave, sube la generación (las sesiones abiertas dejan de servir) e imprime un
          código nuevo; el id no cambia, así que lo pendiente en el teléfono sale al volver a entrar.
          «cuenta-equipos» lista los ingresos (forma clave o codigo, fecha y equipo) y las credenciales de los
          equipos con su último uso. «cuenta-revocar» hace que los tokens y la credencial de ese equipo dejen de
          servir; «cuenta-reseteo», los de todos. El receptor en marcha relee el archivo cuando cambia.
        Para producción, la API del producto tiene que emitir, vencer, revocar y limitar sus tokens por su cuenta
        (ADR-0002 §5); este receptor sólo muestra el contrato del lado del teléfono.
        """;
}

// Hace visible el tipo Program para ILogger<Program>.
public partial class Program;
