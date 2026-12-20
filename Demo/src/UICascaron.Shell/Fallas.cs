using UICascaron.Core.Fallas;

namespace UICascaron.Shell;

/// <summary>
/// La captura de fallas del cascarón (Core/Fallas/), al alcance de todo el proceso: la usan los manejadores de
/// excepciones sin manejar, que corren antes del contenedor de servicios o cuando ya no sirve, y la bitácora.
///
/// Dónde queda: la carpeta «fallas» de los datos privados de la app (FileSystem.AppDataDirectory), fuera de la base.
///   fallas.jsonl y fallas.1.jsonl   el registro, una falla por línea, rotado a 256 KiB
///   reportes.json                   la cola local de reportes con su estado (sin puerto de envío, quedan pendientes)
///   cierre-anterior.json            el último cierre inesperado, si ya se vio, y la última salida que informó el sistema
///
/// Nada de acá puede tirar abajo la app: si escribir falla, se pierde esa falla y sigue.
/// </summary>
public static class Fallas
{
    private static CapturaDeFallas? _captura;
    private static int _sinManejoAnotada;

    /// <summary>null hasta <see cref="Iniciar"/>.</summary>
    public static CapturaDeFallas? Captura => _captura;

    public static string Carpeta => Path.Combine(FileSystem.AppDataDirectory, "fallas");

    /// <summary>
    /// Crea la captura (una vez por proceso) y engancha las excepciones sin manejar de .NET y las tareas no observadas.
    /// En Android, MainApplication engancha además AndroidEnvironment.UnhandledExceptionRaiser.
    /// </summary>
    public static CapturaDeFallas Iniciar()
    {
        if (_captura is not null) return _captura;
        var captura = new CapturaDeFallas(Carpeta);
        if (Interlocked.CompareExchange(ref _captura, captura, null) is null)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex) SinManejo("sinManejo", ex);
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
                Anotar("tareaNoObservada", e.Exception.GetBaseException().Message, e.Exception, reportar: true);
            // Los errores manejados (Bitacora.Error) van sólo al registro, sin la cola de reportes.
            Bitacora.ErrorAnotado = (mensaje, ex) => Anotar("error", $"{mensaje}: {ex.GetType().Name}: {ex.Message}", ex);
        }
        return _captura ?? captura;
    }

    /// <summary>Anota una falla del cascarón. Con <paramref name="reportar"/>, va también a la cola de reportes.</summary>
    public static void Anotar(string tipo, string mensaje, Exception? excepcion = null, bool reportar = false)
    {
        try
        {
            _captura?.Anotar(OrigenDeFalla.Cascaron, tipo, mensaje, excepcion?.ToString(), reportar: reportar);
        }
        catch (Exception ex)
        {
            Bitacora.Log($"fallas: no se pudo anotar ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>
    /// Una excepción sin manejar, con el proceso por morir. Se anota una sola vez por proceso: en Android la misma
    /// excepción llega por AndroidEnvironment y por AppDomain.
    /// </summary>
    public static void SinManejo(string tipo, Exception excepcion)
    {
        if (Interlocked.Exchange(ref _sinManejoAnotada, 1) == 1) return;
        Bitacora.Log($"FALLA SIN MANEJAR ({tipo}): {excepcion.GetType().Name}: {excepcion.Message}");
        try
        {
            _captura?.AnotarSinManejo(tipo, excepcion);
        }
        catch (Exception ex)
        {
            Bitacora.Log($"fallas: no se pudo anotar la falla sin manejar ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>Al arrancar: la última salida que informó el sistema (null si no informa). Devuelve el estado que quedó.</summary>
    public static EstadoDelCierre? AlArrancar(SalidaDelSistema? salida)
    {
        try
        {
            var estado = _captura?.AlArrancar(salida);
            if (estado?.HaySinVer == true)
                Bitacora.Log($"fallas: cierre anterior sin ver: {estado.Cierre!.Clase} ({estado.Cierre.Codigo?.ToString() ?? "anotado por el cascarón"})");
            return estado;
        }
        catch (Exception ex)
        {
            Bitacora.Log($"fallas: no se pudo procesar la salida anterior ({ex.GetType().Name}: {ex.Message})");
            return null;
        }
    }

    /// <summary>Una pasada de la cola, sólo si la app registró un puerto de reporte. El framework no trae ninguno.</summary>
    public static async Task ReportarSiHayPuertoAsync(IServiceProvider servicios)
    {
        if (_captura is null || servicios.GetService<IPuertoDeReporte>() is not { } puerto) return;
        try
        {
            var enviadas = await _captura.Cola.ProcesarAsync(puerto);
            Bitacora.Log($"fallas: {enviadas} reportes enviados; quedan {_captura.Cola.Pendientes}");
        }
        catch (Exception ex)
        {
            Bitacora.Log($"fallas: la cola de reportes no se procesó ({ex.GetType().Name}: {ex.Message})");
        }
    }
}
