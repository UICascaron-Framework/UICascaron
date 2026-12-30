using UICascaron.Core.Auth;
using UICascaron.Core.Fotos;
using UICascaron.Core.Red;
using UICascaron.Shell.Actualizacion;
using UICascaron.Shell.Auth;
using UICascaron.Shell.Bridge;
using UICascaron.Shell.Catalogo;
using UICascaron.Shell.Data;
using UICascaron.Shell.Data.Compilado;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Pages;
using UICascaron.Shell.Red;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell;

/// <summary>
/// Composición del cascarón: qué objeto usa cada pieza. Casi todo es singleton porque hay una sola de cada cosa por
/// proceso (una base, un actualizador, un puente, un HybridWebView). Las pantallas se crean cada vez.
/// </summary>
public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // Captura de fallas, lo primero: desde acá una excepción sin manejar o una tarea no observada queda en el
        // registro de fallas (Fallas.cs), aunque el contenedor de servicios todavía no exista.
        var fallas = Fallas.Iniciar();

        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        var s = builder.Services;
        s.AddSingleton(fallas);

        s.AddSingleton<ConfiguracionDelCascaron>();

        // P5 — Datos: EF Core SQLite detrás de IDb, en los datos privados de la app, con el modelo compilado (iOS no
        // permite armarlo en ejecución; Data/Compilado/, scripts/modelo-compilado.sh).
        // El modelo compilado se arma, por defecto, en un hilo aparte que su constructor estático espera (EF lo hace para
        // modelos enormes que agotan la pila). En el runtime de Android y de iOS (Mono) ese hilo queda esperando al mismo
        // constructor estático y la app no pasa de la pantalla de presentación, sin error ni línea en la bitácora (visto en
        // el emulador y en el simulador el 2026-11-01). Este interruptor de EF lo arma en el mismo hilo; el modelo del
        // cascarón tiene cinco tablas y no necesita la pila grande.
        AppContext.SetSwitch("Microsoft.EntityFrameworkCore.Issue31751", true);
        s.AddSingleton<IDb>(_ => new DbSqlite(Path.Combine(FileSystem.AppDataDirectory, EsquemaDelCascaron.NombreDelArchivo),
            ContextoDelCascaronModel.Instance, SqlDeCreacion.Script));
        s.AddSingleton<AlmacenDeDefinicionesSqlite>();

        // P2 — Actualizador (Core) con sus adaptadores de Android.
        s.AddSingleton<MotorWeb>();
        s.AddSingleton<EntornoDelCascaron>();
        s.AddSingleton<ClienteDeCanalHttp>();
        s.AddSingleton<ProveedorDelActualizador>();
        s.AddSingleton<ConsultasDelCanal>();

        // P1, P3 — Servidor de contenido, puente y eventos.
        s.AddSingleton<ContenidoActivo>();
        s.AddSingleton<ServidorDeContenido>();
        s.AddSingleton<EmisorDeEventos>();
        s.AddSingleton<DespachadorDelPuente>();
        s.AddSingleton<PuenteDelCascaron>();

        // Folio 038, borrador §6–§7 — Red combinada y política de acciones (Shell/Red/, DISENO §2 y §4).
        // K2-5 (B2) — Al cambiar de red, recrea los clientes del receptor y del canal y corta el PUT en vuelo.
        s.AddSingleton(_ => new UICascaron.Core.Red.RenovadorDeClientes(Bitacora.Log));
        s.AddSingleton<IMonitorDeRed, MonitorDeRed>();
        // T1-6 — Las acciones del negocio las declara la app (acá, las de la PoC) y los datos de referencia los guarda
        // el cascarón. Una app hecha con la plantilla cambia AccionesDeLaPoc.Declarar() por las suyas.
        s.AddSingleton(TimeProvider.System);
        s.AddSingleton<UICascaron.Core.Sync.RelojDelServidor>();
        s.AddSingleton(AccionesDeLaPoc.Declarar());
        s.AddSingleton<AlmacenDeReferencias>();
        s.AddSingleton<IGuardiaDeAcciones, GuardiaDeAcciones>();
        s.AddSingleton<AtencionDeAcciones>();
        s.AddSingleton<AtencionDeRed>();

        // Folio 038, P4 — Sesión: OIDC + PKCE y desbloqueo con la seguridad del teléfono (Shell/Auth/, DISENO §3).
        s.AddSingleton<CofreDeSesion>();
        s.AddSingleton<ISesionDelUsuario, SesionDelUsuario>();
        s.AddSingleton<AtencionDeSesion>();
        s.AddSingleton<UICascaron.Shell.Configuracion.ConfiguracionDelEquipo>();      // ADR-0005
        s.AddSingleton<UICascaron.Shell.Configuracion.AtencionDeConfiguracion>();

        // Borrador §6 «Actividad» — Todo HttpClient del framework sale de la fábrica, con sus DelegatingHandler.
        s.AddSingleton<FabricaHttp>();

        // P5 — Outbox y sincronización.
        s.AddSingleton<IdentidadDelDispositivo>();
        s.AddSingleton<ClienteDelReceptor>();
        s.AddSingleton<SincronizadorDelOutbox>();
        // ADR-0004, regla 5 y K3 2 y 10 — La hora del servidor y la sincronización con comprobante (sync.*).
        s.AddSingleton<AjustesDeSincronizacion>();
        s.AddSingleton<ServicioDeSincronizacion>();
        // ADR-0004, K2-6; D1 y D4 — El trabajo de fondo de la bandeja y los avisos locales (notifications.local). La
        // credencial del teléfono que lo deja enviar con cuenta (K3 1) es de la otra pieza: acá, sin emitir.
        s.AddSingleton<ICredencialesDeEquipo>(CredencialesDeEquipo.Instancia);   // K3 1: la credencial del teléfono, en SecureStorage
        s.AddSingleton<EstadoDelSegundoPlano>();
        s.AddSingleton<TrabajoDeFondo>();
#if ANDROID
        s.AddSingleton<IProgramadorDelTrabajoDeFondo, UICascaron.Shell.Fondo.ProgramadorDeAndroid>();
        s.AddSingleton<INotificacionesLocales, UICascaron.Shell.Fondo.NotificacionesDeAndroid>();
#else
        s.AddSingleton<IProgramadorDelTrabajoDeFondo, ProgramadorSinFondo>();
        s.AddSingleton<INotificacionesLocales, NotificacionesSinSoporte>();
#endif
        // camera.capture — Las fotos, en el almacenamiento propio del cascarón (con -p:FcDesbloqueo=Sistema, fuera de
        // la copia de seguridad: Platforms/Android/Copia/extraccion_sin_base.xml).
        s.AddSingleton(_ => new AlmacenDeFotos(Path.Combine(FileSystem.AppDataDirectory, "fotos")));
        // K2-1, respuesta 7 del PO — El espacio libre del teléfono, para Diagnóstico y el aviso de espacio.
        s.AddSingleton<IMedidorDeEspacio>(_ => new MedidorDelDisco(FileSystem.AppDataDirectory));
        s.AddSingleton<CamaraDelCascaron>();

        // Pantallas XAML propias del cascarón (P1).
        s.AddTransient<ArranquePage>();
        s.AddTransient<ContenidoPage>();
        s.AddTransient<WebViewViejoPage>();
        s.AddTransient<EstadoTerminalPage>();
        s.AddTransient<DiagnosticoPage>();

        return builder.Build();
    }
}
