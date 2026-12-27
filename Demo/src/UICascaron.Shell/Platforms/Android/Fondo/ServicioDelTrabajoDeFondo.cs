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
/// bitácora y el trabajo termina sin reintentar.
/// </summary>
[Service(Name = "com.uicascaron.fondo.ServicioDelTrabajoDeFondo", Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public sealed class ServicioDelTrabajoDeFondo : JobService
{
    private CancellationTokenSource? _corte;

    public override bool OnStartJob(JobParameters? parametros)
    {
        if (IPlatformApplication.Current?.Services.GetService(typeof(TrabajoDeFondo)) is not TrabajoDeFondo trabajo)
        {
            Bitacora.Log("fondo: el trabajo corrió sin los servicios de MAUI; no hace nada");
            return false;
        }
        Bitacora.Log("fondo: corre el trabajo (" + (Platform.CurrentActivity is null ? "sin actividad" : "con la app abierta") + ")");
        var corte = new CancellationTokenSource();
        _corte = corte;
        _ = Task.Run(async () =>
        {
            var reintentar = false;
            try { reintentar = await trabajo.CorrerAsync(corte.Token); }
            catch (OperationCanceledException) when (corte.IsCancellationRequested) { return; }   // lo paró el sistema
            catch (Exception ex) { Bitacora.Error("fondo: la corrida falló", ex); }
            JobFinished(parametros, reintentar);
        });
        return true;   // sigue en otro hilo: termina con JobFinished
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
