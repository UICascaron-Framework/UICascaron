namespace UICascaron.Core.Fallas;

/// <summary>Las cinco clases en que se agrupan las causas de cierre que informa el sistema.</summary>
public enum ClaseDeCierre
{
    /// <summary>El sistema la cerró porque le faltaba memoria (en Android, el low memory killer).</summary>
    BajoMemoria,

    /// <summary>Falló código nativo (una señal del proceso, no una excepción).</summary>
    FallaNativa,

    /// <summary>La app dejó de responder (ANR) y el sistema la cerró.</summary>
    Anr,

    /// <summary>Una excepción sin manejar en código administrado (Java o .NET).</summary>
    FallaAdministrada,

    /// <summary>Cualquier otra causa.</summary>
    Otro
}

/// <summary>
/// Clasificación pura de los códigos de <c>ApplicationExitInfo.getReason()</c> (Android 11, API 30, o posterior).
/// Los valores son los de la referencia de Android
/// (https://developer.android.com/reference/android/app/ApplicationExitInfo): REASON_UNKNOWN 0, EXIT_SELF 1,
/// SIGNALED 2, LOW_MEMORY 3, CRASH 4, CRASH_NATIVE 5, ANR 6, INITIALIZATION_FAILURE 7, PERMISSION_CHANGE 8,
/// EXCESSIVE_RESOURCE_USAGE 9, USER_REQUESTED 10, USER_STOPPED 11, DEPENDENCY_DIED 12, OTHER 13, FREEZER 14,
/// PACKAGE_STATE_CHANGE 15, PACKAGE_UPDATED 16, MEMORY_LIMITER 17 y ANOMALY 18.
///
/// Un teléfono que no informa LOW_MEMORY (ActivityManager.isLowMemoryKillReportSupported) da SIGNALED con SIGKILL
/// para una muerte por memoria: no se puede distinguir de otra señal, así que queda como <see cref="ClaseDeCierre.Otro"/>.
/// </summary>
public static class CausaDeCierre
{
    public const int Desconocida = 0, SalidaPropia = 1, Senal = 2, BajaMemoria = 3, Excepcion = 4, ExcepcionNativa = 5,
        SinRespuesta = 6, FallaAlIniciar = 7, CambioDePermiso = 8, ExcesoDeRecursos = 9, PedidoDelUsuario = 10,
        UsuarioDetenido = 11, DependenciaCaida = 12, OtraDelSistema = 13, Congelador = 14, CambioDeEstadoDelPaquete = 15,
        PaqueteActualizado = 16, LimiteDeMemoria = 17, Anomalia = 18;

    /// <summary>La clase de un código de ApplicationExitInfo. Un código que no se conoce es <see cref="ClaseDeCierre.Otro"/>.</summary>
    public static ClaseDeCierre Clasificar(int codigo) => codigo switch
    {
        BajaMemoria or LimiteDeMemoria => ClaseDeCierre.BajoMemoria,
        ExcepcionNativa => ClaseDeCierre.FallaNativa,
        SinRespuesta => ClaseDeCierre.Anr,
        Excepcion => ClaseDeCierre.FallaAdministrada,
        _ => ClaseDeCierre.Otro
    };

    /// <summary>
    /// ¿La persona no lo esperaba? Lo que ella misma pidió (forzar la detención, quitarla de recientes, cambiar un
    /// permiso), una actualización de la app y una salida propia con estado 0 no son un cierre inesperado: no se
    /// avisa. Todo lo demás, sí, incluido un código que todavía no se conoce.
    /// </summary>
    /// <param name="codigo">getReason().</param>
    /// <param name="estado">getStatus(): el código de salida o el número de señal.</param>
    public static bool EsInesperado(int codigo, int estado) => codigo switch
    {
        SalidaPropia => estado != 0,
        PedidoDelUsuario or UsuarioDetenido or CambioDePermiso or CambioDeEstadoDelPaquete or PaqueteActualizado => false,
        _ => true
    };

    /// <summary>El nombre de la constante de Android, para la bitácora y la pantalla Diagnóstico.</summary>
    public static string Nombre(int codigo) => codigo switch
    {
        Desconocida => "UNKNOWN",
        SalidaPropia => "EXIT_SELF",
        Senal => "SIGNALED",
        BajaMemoria => "LOW_MEMORY",
        Excepcion => "CRASH",
        ExcepcionNativa => "CRASH_NATIVE",
        SinRespuesta => "ANR",
        FallaAlIniciar => "INITIALIZATION_FAILURE",
        CambioDePermiso => "PERMISSION_CHANGE",
        ExcesoDeRecursos => "EXCESSIVE_RESOURCE_USAGE",
        PedidoDelUsuario => "USER_REQUESTED",
        UsuarioDetenido => "USER_STOPPED",
        DependenciaCaida => "DEPENDENCY_DIED",
        OtraDelSistema => "OTHER",
        Congelador => "FREEZER",
        CambioDeEstadoDelPaquete => "PACKAGE_STATE_CHANGE",
        PaqueteActualizado => "PACKAGE_UPDATED",
        LimiteDeMemoria => "MEMORY_LIMITER",
        Anomalia => "ANOMALY",
        _ => $"código {codigo}"
    };

    /// <summary>Lo que se le dice a la persona, después de «La app se cerró la última vez: ».</summary>
    public static string Texto(ClaseDeCierre clase) => clase switch
    {
        ClaseDeCierre.BajoMemoria => "el teléfono se quedó sin memoria y el sistema la cerró",
        ClaseDeCierre.FallaNativa => "falló una parte nativa de la app",
        ClaseDeCierre.Anr => "dejó de responder y el sistema la cerró",
        ClaseDeCierre.FallaAdministrada => "tuvo un error y se cerró",
        _ => "el sistema la cerró"
    };
}
