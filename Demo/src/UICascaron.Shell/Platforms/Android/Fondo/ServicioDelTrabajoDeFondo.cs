using Android.App;
using Android.App.Job;
using Android.Content;
using UICascaron.Core.Sync;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Fondo;

/// <summary>
/// ADR-0004, K2-6; D1 — El trabajo de fondo de la bandeja en Android: un <see cref="JobService"/> que el
/// <see cref="JobScheduler"/> corre con la condición de red. Sin WorkManager, para no sumar una dependencia: es la misma
/// condición de red. Lo protege BIND_JOB_SERVICE, que sólo tiene el sistema.
///
/// Los servicios salen de <c>IPlatformApplication.Current.Services</c>: MainApplication.OnCreate arma la app de MAUI
/// también cuando el sistema levanta el proceso sólo para el trabajo, sin actividad. Si no están, se anota en la
/// bitácora y el trabajo termina con reintento.
/// </summary>
[Service(Name = "com.uicascaron.fondo.ServicioDelTrabajoDeFondo", Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public sealed class ServicioDelTrabajoDeFondo : JobService
{
    private CancellationTokenSource? _corte;

    public override bool OnStartJob(JobParameters? parametros)
    {
        // K2-6 — Ningún error del trabajo cierra la app: todo se atrapa, se anota en la bitácora y el trabajo termina
        // con reintento (el del sistema, con espera exponencial). Lo que tira acá, en el hilo principal del servicio,
        // o en la tarea que sigue, sería una excepción sin atrapar del proceso entero.
        try
        {
            if (IPlatformApplication.Current?.Services.GetService(typeof(TrabajoDeFondo)) is not TrabajoDeFondo trabajo)
            {
                Bitacora.Log("fondo: el trabajo corrió sin los servicios de MAUI; vuelve a correr");
                return Terminar(parametros, reintentar: true);
            }
            Bitacora.Log("fondo: corre el trabajo (" + (Platform.CurrentActivity is null ? "sin actividad" : "con la app abierta") + ")");
            var corte = new CancellationTokenSource();
            _corte = corte;
            _ = Task.Run(async () =>
            {
                var reintentar = true;
                try { reintentar = await trabajo.CorrerAsync(corte.Token); }
                catch (OperationCanceledException) when (corte.IsCancellationRequested) { return; }   // lo paró el sistema
                catch (Exception ex) { Bitacora.Error("fondo: la corrida falló; vuelve a correr", ex); }
                Terminar(parametros, reintentar);
            });
            return true;   // sigue en otro hilo: termina con JobFinished
        }
        catch (Exception ex)
        {
            Bitacora.Error("fondo: el trabajo no pudo arrancar; vuelve a correr", ex);
            return Terminar(parametros, reintentar: true);
        }
    }

    /// <summary>Avisa al sistema que el trabajo terminó. Devuelve true para OnStartJob: el trabajo ya lo cerró JobFinished.</summary>
    private bool Terminar(JobParameters? parametros, bool reintentar)
    {
        try { JobFinished(parametros, reintentar); }
        catch (Exception ex) { Bitacora.Error("fondo: no se pudo cerrar el trabajo", ex); }
        return true;
    }

    /// <summary>El sistema lo para (se fue la red o se acabó el tiempo): se corta y se vuelve a programar.</summary>
    public override bool OnStopJob(JobParameters? parametros)
    {
        _corte?.Cancel();
        Bitacora.Log("fondo: el sistema paró el trabajo; vuelve a correr");
        return true;
    }
}

/// <summary>D1 — Programa el único trabajo de la app, persistido (RECEIVE_BOOT_COMPLETED), con la red del ajuste.</summary>
public sealed class ProgramadorDeAndroid : IProgramadorDelTrabajoDeFondo
{
    /// <summary>Uno por app: programar otra vez con el mismo id reemplaza al anterior.</summary>
    public const int IdDelTrabajo = 2070;

    public void Programar(SegundoPlano ajuste)
    {
        if (Sistema() is not { } sistema) return;
        var contexto = Android.App.Application.Context;
        var constructor = new JobInfo.Builder(IdDelTrabajo, new ComponentName(contexto, Java.Lang.Class.FromType(typeof(ServicioDelTrabajoDeFondo))));
        constructor.SetRequiredNetworkType(PoliticaDelTrabajoDeFondo.SoloRedNoMedida(ajuste) ? NetworkType.Unmetered : NetworkType.Any);
        constructor.SetPersisted(true);
        var resultado = sistema.Schedule(constructor.Build()!);
        if (resultado != JobScheduler.ResultSuccess) Bitacora.Log($"fondo: el sistema no aceptó el trabajo ({resultado})");
    }

    public void Cancelar() => Sistema()?.Cancel(IdDelTrabajo);

    private static JobScheduler? Sistema() =>
        Android.App.Application.Context.GetSystemService(Context.JobSchedulerService) as JobScheduler;
}
