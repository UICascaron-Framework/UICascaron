using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Provider;
using Path = System.IO.Path;

namespace UICascaron.Shell.Catalogo;

/// <summary>
/// camera.capture en Android — La app de cámara del sistema por un intent ACTION_IMAGE_CAPTURE propio, con EXTRA_OUTPUT
/// a un archivo que elige el cascarón y que queda anotado ANTES de abrir la cámara (Core/Fotos/CapturaPendiente).
///
/// Por qué no MediaPicker: en MAUI 10, MediaPicker.CapturePhotoAsync crea un archivo de nombre aleatorio en la caché
/// y espera el resultado en una tabla en memoria de su actividad intermedia (MediaPicker.android.cs, CapturePhotoAsync;
/// IntermediateActivity.android.cs, pendingTasks). Si el sistema mata el proceso con la cámara al frente, se pierden las
/// dos cosas: nadie sabe dónde quedó la foto. Con la ruta propia, la cámara la escribe igual y el arranque siguiente la
/// encuentra (camera.pending).
///
/// La documentación de MediaStore.ACTION_IMAGE_CAPTURE: «If the EXTRA_OUTPUT is present, then the full-sized image will
/// be written to the Uri value of EXTRA_OUTPUT». El Uri es content:// por <see cref="ProveedorDeLaCamara"/>, que sólo
/// expone la carpeta files/camara (Resources/xml/camara_rutas.xml).
/// </summary>
public static class CamaraDelSistema
{
    /// <summary>Código del pedido a la actividad (16 bits, como exige AndroidX).</summary>
    public const int CodigoDePedido = 0x4643;

    private static TaskCompletionSource<bool>? _enCurso;

    /// <summary>Una cámara abierta por ESTE proceso que todavía no volvió: camera.pending no la toca.</summary>
    public static bool HayUnaEnCurso => _enCurso is { Task.IsCompleted: false };

    public static string Carpeta => Path.Combine(Platform.AppContext.FilesDir!.AbsolutePath, "camara");

    public static string RutaDe(string id) => Path.Combine(Carpeta, id + ".jpg");

    /// <summary>Abre la cámara (en el hilo principal). Devuelve si la persona aceptó la foto (RESULT_OK).</summary>
    public static Task<bool> AbrirAsync(string ruta)
    {
        var actividad = Platform.CurrentActivity ?? throw new InvalidOperationException("No hay una pantalla desde donde abrir la cámara.");
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(actividad, actividad.PackageName + ProveedorDeLaCamara.SufijoDeAutoridad, new Java.IO.File(ruta));
        var intent = new Intent(MediaStore.ActionImageCapture);
        intent.PutExtra(MediaStore.ExtraOutput, uri);
        intent.AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantReadUriPermission);
        var espera = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _enCurso = espera;
        try
        {
            actividad.StartActivityForResult(intent, CodigoDePedido);
        }
        catch
        {
            _enCurso = null;
            throw;
        }
        return espera.Task;
    }

    /// <summary>Lo llama MainActivity.OnActivityResult. Devuelve si el pedido era de la cámara.</summary>
    public static bool AlVolver(int codigo, Result resultado)
    {
        if (codigo != CodigoDePedido) return false;
        var espera = Interlocked.Exchange(ref _enCurso, null);
        if (espera is null)
        {
            // El proceso que abrió la cámara ya no está: la foto, si llegó, la entrega camera.pending.
            Bitacora.Log($"cámara: volvió una captura de un proceso anterior ({resultado}); queda para camera.pending");
            return true;
        }
        espera.TrySetResult(resultado == Result.Ok);
        return true;
    }

    /// <summary>
    /// La foto derecha (según la orientación EXIF de la cámara), dentro de maxLado y en JPEG sin metadatos: Bitmap.Compress
    /// no escribe EXIF. Decodifica con submuestreo para no cargar los 12 MP enteros en memoria.
    /// </summary>
    public static byte[] Preparar(string ruta, int maxLado, int calidad)
    {
        var medidas = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeFile(ruta, medidas);
        if (medidas.OutWidth <= 0 || medidas.OutHeight <= 0) throw new InvalidOperationException("La foto no se pudo leer.");
        var muestreo = 1;
        while (Math.Max(medidas.OutWidth, medidas.OutHeight) / (muestreo * 2) >= maxLado) muestreo *= 2;

        using var leida = BitmapFactory.DecodeFile(ruta, new BitmapFactory.Options { InSampleSize = muestreo })
            ?? throw new InvalidOperationException("La foto no se pudo leer.");
        var escala = Math.Min(1f, maxLado / (float)Math.Max(leida.Width, leida.Height));
        using var matriz = new Matrix();
        matriz.PostScale(escala, escala);
        var grados = Grados(ruta);
        if (grados != 0) matriz.PostRotate(grados);
        using var derecha = Bitmap.CreateBitmap(leida, 0, 0, leida.Width, leida.Height, matriz, true);
        using var salida = new MemoryStream();
        derecha.Compress(Bitmap.CompressFormat.Jpeg!, calidad, salida);
        return salida.ToArray();
    }

    // EXIF Orientation: 6 = girar 90°, 3 = 180°, 8 = 270°. Los espejados no los produce una cámara trasera.
    private static int Grados(string ruta)
    {
        try
        {
            var exif = new Android.Media.ExifInterface(ruta);
            return exif.GetAttributeInt(Android.Media.ExifInterface.TagOrientation, 1) switch
            {
                6 => 90,
                3 => 180,
                8 => 270,
                _ => 0
            };
        }
        catch (Java.IO.IOException)
        {
            return 0;
        }
    }
}

/// <summary>
/// El FileProvider de la cámara: autoridad «{applicationId}.camara», sólo para files/camara. Propio y no el de MAUI
/// para que la carpeta expuesta sea ésta y ninguna otra.
/// </summary>
[ContentProvider(new[] { "${applicationId}" + ProveedorDeLaCamara.SufijoDeAutoridad }, Name = "com.uicascaron.camara.ProveedorDeLaCamara",
    Exported = false, GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/camara_rutas")]
public sealed class ProveedorDeLaCamara : AndroidX.Core.Content.FileProvider
{
    public const string SufijoDeAutoridad = ".camara";
}
