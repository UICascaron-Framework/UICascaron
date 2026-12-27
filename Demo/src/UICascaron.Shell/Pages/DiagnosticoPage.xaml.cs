using System.Globalization;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Fallas;
using UICascaron.Core.Fotos;
using UICascaron.Shell.Sync;
using UICascaron.Core.Outbox;
using UICascaron.Core.Red;
using UICascaron.Shell.Actualizacion;
using UICascaron.Shell.Data;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Red;

namespace UICascaron.Shell.Pages;

/// <summary>
/// La pantalla de diagnóstico. Cada línea dice de dónde sale, para que quien reporta un error pueda copiarla tal cual.
/// Las líneas de versión (P7) son: cascarón, puente, contenido y definición; el canal no es una versión, es un puntero.
/// </summary>
public partial class DiagnosticoPage : ContentPage
{
    private readonly IDb _db;
    private readonly ProveedorDelActualizador _proveedor;
    private readonly ConsultasDelCanal _consultas;
    private readonly ContenidoActivo _contenido;
    private readonly ConfiguracionDelCascaron _configuracion;
    private readonly MotorWeb _motor;
    private readonly IMonitorDeRed _red;
    private readonly IGuardiaDeAcciones _guardia;
    private readonly AlmacenDeFotos _fotos;
    private readonly ServicioDeSincronizacion _sincronizacion;
    private readonly IMedidorDeEspacio _espacio;

    public DiagnosticoPage(IDb db, ProveedorDelActualizador proveedor, ConsultasDelCanal consultas,
        ContenidoActivo contenido, ConfiguracionDelCascaron configuracion, MotorWeb motor,
        IMonitorDeRed red, IGuardiaDeAcciones guardia, AlmacenDeFotos fotos, ServicioDeSincronizacion sincronizacion,
        IMedidorDeEspacio espacio)
    {
        InitializeComponent();
        _db = db;
        _proveedor = proveedor;
        _consultas = consultas;
        _contenido = contenido;
        _configuracion = configuracion;
        _motor = motor;
        _red = red;
        _guardia = guardia;
        _fotos = fotos;
        _sincronizacion = sincronizacion;
        _espacio = espacio;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await MostrarAsync();
    }

    private async void AlActualizar(object? sender, EventArgs e) => await MostrarAsync();

    private async Task MostrarAsync()
    {
        Filas.Children.Clear();
        try
        {
            await LlenarAsync();
        }
        catch (Exception ex)
        {
            Fila("Error", ex.Message);
        }
    }

    private async Task LlenarAsync()
    {
        // --- Las cuatro versiones (P7) y el canal ---
        Seccion("Versiones");
        Fila("Cascarón", $"{AppInfo.Current.VersionString} (build {AppInfo.Current.BuildString})");
        Fila("Puente", ContratoDelPuente.Version.ToString());
        Fila("Contenido", _contenido.Version?.ToString() ?? "ninguno activo");
        var definiciones = await _db.ListarDefinicionesAsync();
        if (definiciones.Count == 0)
            Fila("Definición", "ninguna guardada");
        foreach (var grupo in definiciones.GroupBy(d => d.EncuestaId))
            Fila($"Definición {grupo.Key}", $"v{grupo.Max(d => d.Version)} (guardadas: {string.Join(", ", grupo.Select(d => "v" + d.Version))})");
        Fila("Canal", $"{_configuracion.Canal} — {_configuracion.CanalUrl}");
        Fila("Huella del contrato", ContratoDelPuente.Huella());

        // --- Actualizador (P2) ---
        Seccion("Actualizador");
        var puntero = await _proveedor.Almacen.LeerPunteroAsync();
        Fila("current / previous", $"{puntero?.Current?.ToString() ?? "—"} / {puntero?.Previous?.ToString() ?? "—"}");
        Fila("Marca «pendiente»", puntero is null ? "—"
            : puntero.Pendiente?.ToString() ?? "no (el contenido avisó Listo)");
        Fila("En staging", (await _proveedor.Almacen.VersionEnStagingAsync())?.ToString() ?? "nada (se activa en el próximo arranque en frío)");
        var fallidas = await _proveedor.Almacen.LeerFallidasAsync();
        Fila("Fallidas en este teléfono", fallidas.Count == 0 ? "ninguna" : string.Join(", ", fallidas));
        Fila("Última consulta exitosa", puntero?.UltimaConsultaExitosa?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "nunca");
        if (_consultas.Ultima is { } ultima)
            Fila("Última consulta", $"{ultima.Cuando:HH:mm:ss} {ultima.Resultado.Estado} {ultima.Resultado.Motivo} — {ultima.Resultado.Detalle}");
        Fila("Semilla del APK", _proveedor.Semilla?.Cargada?.Version.ToString()
            ?? (puntero?.SemillaRevisada is { } revisada ? $"revisada para {revisada}; no se cargó en este arranque" : "no trae o no verificó"));
        if (puntero?.Pendiente is not null)
            Fila("Cargas sin Listo", $"{puntero.CargasSinListo} de {Core.Update.Actualizador.CargasSinListoParaFallar} (con {Core.Update.Actualizador.CargasSinListoParaFallar}, el arranque siguiente vuelve a previous)");
        Fila("Claves embebidas", $"{_proveedor.ClavesEmbebidas} (keyId {_configuracion.KeyId})");
        foreach (var nota in _contenido.NotasDelArranque)
            Fila("Arranque", nota);

        // --- Motor web (C-3) y catálogo (P12) ---
        Seccion("Dispositivo");
        Fila("WebView", $"{_motor.Version ?? "no se pudo leer"} ({_motor.Paquete ?? "—"}); mínimo {Core.Contracts.ParametrosDeProducto.WebViewMinimo}");
        Fila("Catálogo", string.Join(", ", CatalogoDeCapacidades.Entradas.Select(c => $"{c.Id} {c.Version}")));
        Fila("Base local", $"{EsquemaDelCascaron.NombreDelArchivo}, esquema {EsquemaDelCascaron.Version}");

        // --- Red y acciones (folio 038, borrador §6 «Actividad» y §7) ---
        Seccion("Red");
        var red = _red.Actual;
        Fila("Estado", $"{red.Estado}{(red.Motivo is { } motivo ? " — " + motivo : "")}");
        Fila("Sistema", red.Conectado ? "con internet" : "sin internet");
        if (_red is MonitorDeRed monitor)
        {
            Fila("Perfil", monitor.PerfilMedido ? "datos móviles (medido)" : "WiFi, Ethernet o ninguno");
            Fila("Chequeo de salud", monitor.UltimoChequeo is { } chequeo
                ? $"{chequeo.Cuando.ToLocalTime():HH:mm:ss} {(chequeo.Ok ? "respondió" : "no respondió")} ({chequeo.Detalle}) — {monitor.UrlDeSalud}"
                : $"todavía no (o se invalidó) — {monitor.UrlDeSalud}");
        }
        foreach (var e in _guardia.EvaluarTodas())
            Fila($"Acción {e.Accion}", $"{e.Clase}: {(e.Permitida ? e.QuedaPendiente ? "queda pendiente" : "permitida" : "bloqueada")}{(e.Motivo is { } m ? " — " + m : "")}");

        // El registro circular de llamadas (en memoria; las más recientes primero).
        Fila("Llamadas registradas", $"{RegistroDeLlamadas.Total} (máximo {ParametrosDeRed.RegistroDeLlamadas})");
        foreach (var llamada in RegistroDeLlamadas.Ultimas(20))
            Fila($"{llamada.Cuando:HH:mm:ss} {llamada.Cliente}",
                $"{llamada.Metodo} {llamada.Url?.AbsolutePath} → {llamada.Resultado} en {llamada.Duracion.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms, " +
                $"{llamada.BytesEnviados.ToString(CultureInfo.InvariantCulture)} B enviados, {llamada.BytesRecibidos?.ToString(CultureInfo.InvariantCulture) ?? "?"} B recibidos");

        // --- Outbox (P5) ---
        Seccion("Outbox");
        var (pendientes, rechazadas) = await _db.ContarOutboxAsync();
        Fila("Pendientes de envío", pendientes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Fila("En carta muerta", rechazadas.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var fila in (await _db.ListarOutboxSinEnviarAsync()).Where(f => f.Estado is EstadoDeFila.Rechazada or EstadoDeFila.Error))
            Fila($"Carta muerta {fila.EncuestaId} v{fila.VersionDefinicion}", $"{fila.ClaveIdempotencia}: {fila.UltimoError}");
        // K2-4 — Los adjuntos pendientes que ya fallaron: intentos de cada foto (no de la fila), último motivo y bytes;
        // desde TopesDelEnvio.IntentosParaAvisar, el aviso al encuestador.
        var (_, fotosPendientes) = _fotos.Contar();
        Fila("Fotos por subir", fotosPendientes.ToString(CultureInfo.InvariantCulture));
        foreach (var adjunto in _fotos.IntentosPendientes())
            Fila($"Foto {adjunto.Id}", $"{adjunto.Intentos} intento(s), {adjunto.Bytes} bytes — {adjunto.Motivo ?? "sin motivo"}"
                                       + (TopesDelEnvio.AvisoDe(adjunto.Id, adjunto.Intentos) is { } aviso ? $" — {aviso}" : ""));
        // ADR-0004, regla 5 — El desfase con el servidor y su última respuesta (hasta ahora, sólo bitácora y sync.status).
        var (desfase, ultimaRespuesta, fueraDeUmbral) = _sincronizacion.Reloj;
        Fila("Desfase con el servidor", desfase is { } d
            ? $"{d.ToString(CultureInfo.InvariantCulture)} s{(fueraDeUmbral ? $" — sobre el umbral de {_configuracion.UmbralDeDesfaseSeg} s: «Revisá la hora del teléfono»" : "")}"
            : "sin medir");
        Fila("Última respuesta del servidor", ultimaRespuesta?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "ninguna");
        // ADR-0004, K2-6 y regla 6 — El trabajo de fondo: su ajuste, su última corrida y «sin avisos» sin el permiso.
        var servicios = IPlatformApplication.Current?.Services;
        if (servicios?.GetService(typeof(TrabajoDeFondo)) is TrabajoDeFondo fondo
            && servicios.GetService(typeof(EstadoDelSegundoPlano)) is EstadoDelSegundoPlano segundoPlano)
        {
            Fila("Envío con la app cerrada", UICascaron.Core.Sync.PoliticaDelTrabajoDeFondo.Texto(segundoPlano.Ajuste));
            Fila("Última corrida del trabajo de fondo",
                (await fondo.UltimaCorridaAsync())?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "nunca");
        }
        if (servicios?.GetService(typeof(INotificacionesLocales)) is INotificacionesLocales avisos)
            Fila("Avisos", avisos.Permitidas ? "permitidos" : UICascaron.Core.Sync.PoliticaDelTrabajoDeFondo.SinAvisos);
        // K2-1, respuesta 7 del PO — El espacio: libre, lo que ocupan las fotos pendientes y las enviadas que se guardan.
        var (bytesPendientes, bytesEnviadas) = _fotos.Ocupado();
        Fila("Espacio libre", _espacio.LibreBytes() is { } libre
            ? $"{AvisoDeEspacio.EnMb(libre)} (aviso debajo de {_configuracion.UmbralDeEspacioMb} MB, valor inicial sin medir)"
              + (AvisoDeEspacio.Evaluar(_espacio, _configuracion.UmbralDeEspacioMb) is { } avisoDeEspacio ? $" — {avisoDeEspacio}" : "")
            : "no se pudo medir");
        Fila("Ocupan las fotos pendientes", AvisoDeEspacio.EnMb(bytesPendientes));
        Fila("Ocupan las enviadas guardadas", $"{AvisoDeEspacio.EnMb(bytesEnviadas)} (hasta {_configuracion.DiasDeLoEnviado} días después del Completo)");
        foreach (var evento in await _db.UltimosEventosDeContenidoAsync(5))
            Fila("Historial", $"{DateTimeOffset.FromUnixTimeMilliseconds(evento.En).ToLocalTime():MM-dd HH:mm:ss} {evento.Evento} {evento.Version}");

        LlenarFallas();
    }

    // --- Captura de fallas (puente 2.4): el cierre anterior, la última salida que informó el sistema y el registro ---
    private void LlenarFallas()
    {
        Seccion("Fallas");
        if (Fallas.Captura is not { } captura)
        {
            Fila("Registro", "la captura de fallas no arrancó");
            return;
        }
        var estado = captura.LeerEstadoDelCierre();
        Fila("Cierre anterior", estado.Cierre is { } cierre
            ? $"{cierre.Fecha.ToLocalTime():yyyy-MM-dd HH:mm:ss} La app se cerró la última vez: {cierre.Texto} ({cierre.Clase}" +
              $"{(cierre.Codigo is { } codigo ? $", {CausaDeCierre.Nombre(codigo)} {codigo}, estado {cierre.Estado}" : "")}" +
              $"{(cierre.Detalle is { } detalle ? $", {detalle}" : "")}){(estado.Visto ? "" : " — todavía no se avisó")}"
            : "ninguno inesperado");
        Fila("Última salida del sistema", estado.UltimaSalida is { } salida
            ? $"{DateTimeOffset.FromUnixTimeMilliseconds(salida.MarcaMs).ToLocalTime():yyyy-MM-dd HH:mm:ss} {CausaDeCierre.Nombre(salida.Codigo)} " +
              $"(código {salida.Codigo}, estado {salida.Estado}){(salida.Descripcion is { } d ? $": {d}" : "")}"
            : "ninguna informada (Android 11 o posterior la informa)");
        Fila("Registro", $"{captura.Registro.Bytes.ToString(CultureInfo.InvariantCulture)} B en {Fallas.Carpeta}");
        Fila("Reportes pendientes", $"{captura.Cola.Pendientes.ToString(CultureInfo.InvariantCulture)} (sin puerto de reporte, quedan en el teléfono)");
        foreach (var falla in captura.Registro.Leer(10).Reverse())
            Fila($"{falla.Fecha.ToLocalTime():MM-dd HH:mm:ss} {falla.Origen} {falla.Tipo}", falla.Mensaje);
    }

    private void Seccion(string titulo) =>
        Filas.Children.Add(new Label { Text = titulo, Style = Estilo.Componentes.Estilo("CascaronSeccion") });

    private void Fila(string titulo, string valor) =>
        Filas.Children.Add(new Label
        {
            FormattedText = new FormattedString
            {
                Spans =
                {
                    new Span { Text = titulo + ": ", FontAttributes = FontAttributes.Bold },
                    new Span { Text = valor }
                }
            },
            Style = Estilo.Componentes.Estilo("CascaronFila")
        });
}
