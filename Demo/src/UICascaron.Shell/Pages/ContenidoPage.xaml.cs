using UICascaron.Core.Fotos;
using UICascaron.Core.Auth;
using UICascaron.Core.Contracts;
using UICascaron.Core.Update;
using UICascaron.Shell.Actualizacion;
using UICascaron.Shell.Bridge;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Sync;
using UICascaron.Shell.Auth;

namespace UICascaron.Shell.Pages;

public partial class ContenidoPage : ContentPage
{
    /// <summary>Si el contenido no avisa «Listo» en este tiempo, la consulta del arranque en frío se lanza igual.</summary>
    private static readonly TimeSpan EsperaMaximaDelListo = TimeSpan.FromSeconds(10);

    private readonly ConsultasDelCanal _consultas;
    private readonly DespachadorDelPuente _despachador;
    private readonly SincronizadorDelOutbox _sincronizador;
    private readonly ProveedorDelActualizador _proveedor;
    private readonly ContenidoActivo _contenido;
    private readonly HybridWebView _vista;
    private int _consultaLanzada;
    private int _marcaLeida;
    private int _cargaIniciada;
    private int _listoRecibido;

    public ContenidoPage(ContenidoActivo contenido, ServidorDeContenido servidor, PuenteDelCascaron puente,
        EmisorDeEventos emisor, DespachadorDelPuente despachador, ConsultasDelCanal consultas, SincronizadorDelOutbox sincronizador,
        ProveedorDelActualizador proveedor, IMedidorDeEspacio espacio, ConfiguracionDelCascaron configuracion)
    {
        InitializeComponent();
        _espacio = espacio;
        _umbralDeEspacioMb = configuracion.UmbralDeEspacioMb;
        _consultas = consultas;
        _despachador = despachador;
        _sincronizador = sincronizador;
        _proveedor = proveedor;
        _contenido = contenido;
        Title = TitulosDelCascaron.DelContenido(Microsoft.Maui.ApplicationModel.AppInfo.Current.Name, contenido.Version);   // R-0008

        // C-1 de E01 — un único HybridWebView; el contenido lo sirve WebResourceRequested desde content/versions/vN.
        // HybridRoot apunta a una página de reserva del APK («hwv»): nunca se usa para el contenido descargado.
        servidor.Raiz = contenido.Directorio;
        servidor.CargaIniciada += AlIniciarLaCarga;
        var vista = new HybridWebView { HybridRoot = "hwv", DefaultFile = "index.html" };
        _vista = vista;
        vista.WebResourceRequested += servidor.AlPedirRecurso;
        vista.SetInvokeJavaScriptTarget(puente);   // P3 — un solo objeto, un solo método: Call(sobre)
        emisor.Conectar(vista);
        Contenedor.Children.Add(vista);
#if IOS
        // iOS — sin esto el puente sólo anda desde «/» (MAUI exige el Referer exacto): Platforms/iOS/Hosting/RefererDelPuente.cs.
        vista.HandlerChanged += (_, _) => RefererDelPuente.Instalar(vista);
#endif
#if ANDROID
        // Sin autocompletado del sistema en el contenido (el Ingreso del contenido es HTML, no el Entry de IngresoPage):
        // con noExcludeDescendants en el WebView, el servicio de autocompletado no recibe ninguno de sus campos. En el
        // HTML va además autocomplete="off", que los gestores de claves pueden ignorar en un ingreso.
        // Segunda vuelta: noExcludeDescendants no frena el aviso que el WebView hace por su cuenta al enfocar un campo; la
        // ventana de MainActivity.CreandoWebViewSinAutocompletado le deja a Chromium un AutofillManager nulo (ver MainActivity).
        vista.HandlerChanging += (_, _) => MainActivity.CreandoWebViewSinAutocompletado = true;
        vista.HandlerChanged += (_, _) =>
        {
            MainActivity.CreandoWebViewSinAutocompletado = false;
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && vista.Handler?.PlatformView is Android.Webkit.WebView web)
                web.ImportantForAutofill = Android.Views.ImportantForAutofill.NoExcludeDescendants;
        };
        // Primera entrada: el enlace de alta llega con la app al frente pero sin vista con foco (document.hasFocus() da
        // false), y un focus() de la página sin gesto del usuario no abre el teclado del WebView. En frío, además, el
        // enlace llega antes de esta página y el contenido carga unos 10 s después. Se consulta cada 250 ms, hasta 30 s:
        // sin foco nativo se lo pide; con un campo de texto enfocado en la página («Clave nueva»), muestra el teclado y
        // termina. Si el enlace llegó antes de suscribirse (en frío), arranca acá.
        EnlaceDeAlta.Llego += () => MainThread.BeginInvokeOnMainThread(() => MostrarElTecladoAlEnfocar(vista));
        if (EnlaceDeAlta.HayPendiente) MostrarElTecladoAlEnfocar(vista);
#endif
        Bitacora.Log($"contenido: hybridwebview agregado ({contenido.Version})");

        _despachador.ListoRecibido += AlRecibirListo;
        _despachador.DiagnosticoPedido += AlPedirDiagnostico;
        _sincronizador.ConteoCambiado += AlCambiarElOutbox;
        Dispatcher.StartTimer(EsperaMaximaDelListo, () =>
        {
            // P1, folio 042 — Si a los 10 s el WebView ni pidió el contenido, la actividad no llegó al frente (pantalla
            // apagada o bloqueada): no habrá «primer-render» hasta que se vea. Se deja dicho para quien lee el TPR.
            if (Volatile.Read(ref _cargaIniciada) == 0)
                Bitacora.Log("contenido: el WebView no pidió el contenido a los 10 s (¿la app no llegó al frente? pantalla apagada o bloqueada)");
            LanzarConsulta("sin Listo a los 10 s");
            return false;
        });
    }

    private void AlRecibirListo(VersionSemantica version)
    {
        Volatile.Write(ref _listoRecibido, 1);
        LeerLaMarcaDelPrimerRender(version);
        LanzarConsulta("tras Listo");
    }

    /// <summary>JavaScript que devuelve la hora (época, ms) de la marca «primer-render», o null si no está.</summary>
    private const string HoraDeLaMarca =
        "(function(){var m=performance.getEntriesByName('primer-render');return m.length?performance.timeOrigin+m[0].startTime:null;})()";

    // P1 — La marca «primer-render» la pone el contenido (puente.js) y la escribe en la consola del WebView, que un
    // teléfono real no pasa a logcat (moto g42, constancia 047). Al llegar «Listo» (el contenido marca antes de
    // avisar), el cascarón lee la hora de la marca y la escribe en su propia bitácora, con el TPR contado desde el
    // inicio del proceso. No pasa por el contrato del puente: es medición, no un método del contenido.
    private void LeerLaMarcaDelPrimerRender(VersionSemantica version)
    {
        if (Interlocked.Exchange(ref _marcaLeida, 1) == 1) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                var texto = (await ScriptEnLaVista.EvaluarAsync(_vista, HoraDeLaMarca))?.Trim('"');
                if (!double.TryParse(texto, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hora))
                {
                    Bitacora.Log($"contenido: el WebView no tiene la marca primer-render ({version}; devolvió «{texto}»)");
                    return;
                }
                var tpr = (long)Math.Round(hora - InicioDelProcesoEnEpocaMs());
                Bitacora.Log($"{TextoDeLaMarca} contenido={version} tpr={tpr}ms (leída por el cascarón)");
            }
            catch (Exception ex)
            {
                Bitacora.Error("contenido: leer la marca primer-render", ex);
            }
        });
    }

    /// <summary>Texto de la marca en la bitácora: el mismo que escribe puente.js (lo lee «tpr», Tools/LectorDeTpr).</summary>
    private const string TextoDeLaMarca = "FC-MARCA primer-render";

    private static double InicioDelProcesoEnEpocaMs() =>
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Bitacora.MsDesdeArranque();

    // P2 — El WebView empezó a cargar el contenido: recién ahora este arranque cuenta para el rollback por marca.
    // ADR-0002, pieza A — Con la app bloqueada, el cascarón tapa el contenido y le rechaza los datos: si no llega a
    // «Listo», no se le puede atribuir. La carga se anota recién al desbloquear, y sólo si para entonces no llegó
    // «Listo». Un arranque que se cierra bloqueado no cuenta (antes, cada arranque o cierre bloqueado sumaba
    // CargasSinListo y la semilla terminaba como fallida).
    private void AlIniciarLaCarga()
    {
        Volatile.Write(ref _cargaIniciada, 1);
        if (_contenido.Version is not { } version) return;
        if (IPlatformApplication.Current?.Services.GetService<ISesionDelUsuario>() is { Actual.Estado: EstadoDeSesion.Bloqueada } sesion)
        {
            Bitacora.Log($"contenido: carga iniciada con la app bloqueada ({version}); cuenta al desbloquear si no llegó Listo");
            void AlCambiarLaSesion(SesionInformada nueva)
            {
                if (nueva.Estado == EstadoDeSesion.Bloqueada) return;
                sesion.Cambio -= AlCambiarLaSesion;
                if (Volatile.Read(ref _listoRecibido) == 0) AnotarCargaIniciada(version);
            }
            sesion.Cambio += AlCambiarLaSesion;
            return;
        }
        AnotarCargaIniciada(version);
    }

    private void AnotarCargaIniciada(VersionSemantica version)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await (await _proveedor.ObtenerAsync()).AnotarCargaIniciadaAsync(version);
                Bitacora.Log($"contenido: carga iniciada ({version})");
            }
            catch (Exception ex)
            {
                Bitacora.Error("contenido: anotar la carga iniciada", ex);
            }
        });
    }

    // P2 — La consulta del arranque en frío, una vez y fuera del camino crítico del primer render (P1).
    private void LanzarConsulta(string motivo)
    {
        if (Interlocked.Exchange(ref _consultaLanzada, 1) == 1) return;
        Bitacora.Log($"contenido: consulta del arranque en frío ({motivo})");
        _consultas.ConsultarEnSegundoPlano(DisparadorDeConsulta.ArranqueEnFrio);
    }

    private readonly IMedidorDeEspacio _espacio;
    private readonly int _umbralDeEspacioMb;

    // P5 — La carta muerta se muestra al usuario. K2-1, respuesta 7 del PO — Con cada cambio del outbox (y al abrir) se
    // mira el espacio libre: debajo del umbral, el aviso fijo. No se borra nada.
    private void AlCambiarElOutbox(int pendientes, int rechazadas) => MainThread.BeginInvokeOnMainThread(() =>
    {
        var aviso = AvisoDeEspacio.Evaluar(_espacio, _umbralDeEspacioMb);
        AvisoEspacio.IsVisible = aviso is not null;
        TextoEspacio.Text = aviso ?? "";
        AvisoCartaMuerta.IsVisible = rechazadas > 0;
        TextoCartaMuerta.Text = $"{rechazadas} respuesta(s) no se pudieron enviar y quedaron guardadas. Tocá para ver el detalle.";
    });

    private async void AlAbrirDiagnostico(object? sender, EventArgs e) =>
        await Navigation.PushAsync(App.Pantalla<DiagnosticoPage>());

    // diagnostics.open — la opción «Diagnóstico» del menú ⋮ del contenido (puente 2.3). El puente llega fuera del hilo
    // principal: la navegación se hace en él, igual que el toque del aviso.
    private void AlPedirDiagnostico() =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Navigation.NavigationStack.LastOrDefault() is DiagnosticoPage) return;   // dos toques seguidos: una sola
            AlAbrirDiagnostico(this, EventArgs.Empty);
        });

#if ANDROID
    private const string CampoDeTextoEnfocado =
        "(function(){var e=document.activeElement;return !!e&&e.tagName==='INPUT'&&document.hasFocus();})()";

    private void MostrarElTecladoAlEnfocar(HybridWebView vista)
    {
        var vueltas = 0;
        var mostrado = false;
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(250), () =>
        {
            if (mostrado || ++vueltas > 120) return false;
            if (vista.Handler?.PlatformView is not Android.Webkit.WebView web) return true;
            if (!web.HasFocus) web.RequestFocus();
            web.EvaluateJavascript(CampoDeTextoEnfocado, new AlEvaluar(resultado =>
            {
                if (mostrado || resultado != "true") return;
                mostrado = true;
                var teclado = (Android.Views.InputMethods.InputMethodManager?)web.Context?.GetSystemService(
                    Android.Content.Context.InputMethodService);
                teclado?.ShowSoftInput(web, 0);
                Bitacora.Log($"alta: teclado pedido tras el enlace (vuelta {vueltas})");
            }));
            return true;
        });
    }

    private sealed class AlEvaluar(Action<string?> alRecibir) : Java.Lang.Object, Android.Webkit.IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value) => alRecibir(value?.ToString());
    }
#endif
}
