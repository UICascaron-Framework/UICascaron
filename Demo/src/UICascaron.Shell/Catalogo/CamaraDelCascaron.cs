using System.Text.Json;
using Microsoft.Maui.Graphics.Platform;
using UICascaron.Core.Fotos;
using IImage = Microsoft.Maui.Graphics.IImage;
using ImageFormat = Microsoft.Maui.Graphics.ImageFormat;

namespace UICascaron.Shell.Catalogo;

/// <summary>
/// camera.capture 1.0.0 — camera.capture y camera.discard. La cámara es la del sistema, por MediaPicker de MAUI; la foto
/// queda en <see cref="AlmacenDeFotos"/> (FileSystem.AppDataDirectory/fotos) y al puente cruza sólo
/// <see cref="FotoCapturada"/>: id, tamaño y miniatura.
///
/// Orden de una captura:
///   1. ¿Hay cámara? Si no, CapacidadNoDisponible (-32002) con un mensaje para la persona.
///   2. El permiso, en el uso (P12): si el sistema dice que conviene explicarlo, primero el motivo
///      (<see cref="PermisoDeCamara.Motivo"/>); después el diálogo del sistema. Negado → PermisoDenegado (-32003); negado
///      para siempre → el mismo código con el mensaje que manda a Ajustes. Debajo de Android 13, MediaPicker exige
///      además el de almacenamiento, y se pide igual.
///   3. MediaPicker.CapturePhotoAsync con maxLado, calidad, RotateImage (los píxeles quedan derechos) y sin conservar
///      metadatos. Si la persona cancela, devuelve null y la respuesta es {foto: null}.
///   4. Si lo que volvió no es un JPEG o pasa de maxLado, se recodifica acá. Después se quitan los metadatos sin
///      recomprimir (<see cref="Jpeg.QuitarMetadatos"/>) y se comprueba que no quedó ubicación.
///   5. Se guarda como «suelta» y se arma la miniatura (<see cref="ReglaDeMiniatura"/>).
/// </summary>
public sealed class CamaraDelCascaron(AlmacenDeFotos almacen)
{
    public const string Capturar = "camera.capture";
    public const string Descartar = "camera.discard";

    public static bool Atiende(string metodo) => metodo is Capturar or Descartar;

    public async Task<object> ResolverAsync(string metodo, JsonElement p, CancellationToken ct)
    {
        switch (metodo)
        {
            case Capturar:
                return await CapturarAsync(ParametrosDeCaptura.Leer(p), ct);
            case Descartar:
            {
                var id = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("id", out var v) ? v.GetString() : null;
                var estaba = almacen.Descartar(IdDeFoto.Validar(id));
                Bitacora.Log($"cámara: descartar {id} → {(estaba ? "borrada" : "no estaba")}");
                return new { };
            }
            default:
                throw new InvalidOperationException($"«{metodo}» no es de la cámara.");
        }
    }

    private async Task<RespuestaDeCaptura> CapturarAsync(ParametrosDeCaptura parametros, CancellationToken ct)
    {
        if (!MediaPicker.Default.IsCaptureSupported) throw PermisoDeCamara.SinCamara();

        await MainThread.InvokeOnMainThreadAsync(PedirPermisosAsync);

        FileResult? archivo;
        try
        {
            archivo = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions
            {
                Title = "Sacar la foto",
                MaximumWidth = parametros.MaxLado,
                MaximumHeight = parametros.MaxLado,
                CompressionQuality = parametros.Calidad,
                RotateImage = true,
                PreserveMetaData = false
            }));
        }
        catch (PermissionException ex)
        {
            // MediaPicker vuelve a comprobar el permiso: si lo revocaron entre el pedido y la cámara, es un «no».
            Bitacora.Log($"cámara: MediaPicker sin permiso ({ex.Message})");
            throw PermisoDeCamara.Error(PermisoDeCamara.TrasPedirlo(false, Permissions.ShouldShowRationale<Permissions.Camera>()));
        }
        catch (FeatureNotSupportedException)
        {
            throw PermisoDeCamara.SinCamara();
        }

        if (archivo is null)
        {
            Bitacora.Log("cámara: la persona canceló");
            return new RespuestaDeCaptura(null);
        }

        byte[] original;
        await using (var lectura = await archivo.OpenReadAsync())
        using (var copia = new MemoryStream())
        {
            await lectura.CopyToAsync(copia, ct);
            original = copia.ToArray();
        }
        BorrarTemporal(archivo.FullPath);

        var (jpeg, ancho, alto) = Preparar(original, parametros);
        var miniatura = Miniatura(jpeg);
        var id = IdDeFoto.Nuevo();
        await almacen.GuardarSueltaAsync(id, jpeg, ct);
        Bitacora.Log($"cámara: foto {id} {ancho}x{alto}, {jpeg.Length} bytes (original {original.Length}), miniatura {miniatura.Length} caracteres");
        return new RespuestaDeCaptura(new FotoCapturada(id, FotoCapturada.TipoJpeg, ancho, alto, jpeg.Length, miniatura));
    }

    /// <summary>P12 — Permiso en el uso, con el motivo antes del diálogo del sistema cuando el sistema dice que conviene.</summary>
    private static async Task PedirPermisosAsync()
    {
        await PedirAsync<Permissions.Camera>(almacenamiento: false);
        // MediaPicker.CapturePhotoAsync de MAUI 10 exige StorageWrite debajo de Android 13 (API 33).
        if (DeviceInfo.Current.Platform == DevicePlatform.Android && !OperatingSystem.IsAndroidVersionAtLeast(33))
            await PedirAsync<Permissions.StorageWrite>(almacenamiento: true);
    }

    private static async Task PedirAsync<TPermiso>(bool almacenamiento) where TPermiso : Permissions.BasePermission, new()
    {
        if (await Permissions.CheckStatusAsync<TPermiso>() == PermissionStatus.Granted) return;

        if (Permissions.ShouldShowRationale<TPermiso>()
            && Application.Current?.Windows.FirstOrDefault()?.Page is { } pagina
            && !await pagina.DisplayAlertAsync(PermisoDeCamara.TituloDelMotivo, PermisoDeCamara.Motivo, "Continuar", "Ahora no"))
        {
            throw PermisoDeCamara.Error(ResultadoDelPermiso.Negado, almacenamiento);
        }

        var estado = await Permissions.RequestAsync<TPermiso>();
        var resultado = PermisoDeCamara.TrasPedirlo(estado == PermissionStatus.Granted, Permissions.ShouldShowRationale<TPermiso>());
        Bitacora.Log($"cámara: permiso {typeof(TPermiso).Name} → {resultado}");
        if (resultado != ResultadoDelPermiso.Concedido) throw PermisoDeCamara.Error(resultado, almacenamiento);
    }

    /// <summary>JPEG dentro de maxLado y sin metadatos. Recodifica sólo si hace falta.</summary>
    private static (byte[] Jpeg, int Ancho, int Alto) Preparar(byte[] original, ParametrosDeCaptura parametros)
    {
        var jpeg = original;
        if (Jpeg.LeerDimensiones(jpeg) is not { } d || Math.Max(d.Ancho, d.Alto) > parametros.MaxLado)
            jpeg = Recodificar(jpeg, parametros.MaxLado, parametros.Calidad);

        jpeg = Jpeg.QuitarMetadatos(jpeg);
        if (Jpeg.TieneUbicacion(jpeg))
            throw new InvalidOperationException("La foto conserva la ubicación después de limpiarla: no se guarda.");
        var (ancho, alto) = Jpeg.LeerDimensiones(jpeg) ?? throw new InvalidOperationException("La foto no se pudo leer.");
        return (jpeg, ancho, alto);
    }

    private static string Miniatura(byte[] jpeg)
    {
        var dataUrl = "";
        foreach (var calidad in ReglaDeMiniatura.Calidades)
        {
            dataUrl = ReglaDeMiniatura.DataUrl(Jpeg.QuitarMetadatos(Recodificar(jpeg, ReglaDeMiniatura.LadoMaximo, calidad)));
            if (ReglaDeMiniatura.Cabe(dataUrl)) return dataUrl;
        }
        // Una imagen muy cargada que ni con la calidad más baja entra: a la mitad del lado.
        dataUrl = ReglaDeMiniatura.DataUrl(Jpeg.QuitarMetadatos(Recodificar(jpeg, ReglaDeMiniatura.LadoMaximo / 2, ReglaDeMiniatura.Calidades[^1])));
        return ReglaDeMiniatura.Cabe(dataUrl) ? dataUrl : throw new InvalidOperationException("No se pudo armar una miniatura de 32 KB.");
    }

    /// <summary>Decodifica, achica para que entre en <paramref name="lado"/> y vuelve a JPEG (Microsoft.Maui.Graphics).</summary>
    private static byte[] Recodificar(byte[] imagen, int lado, int calidad)
    {
        using var entrada = new MemoryStream(imagen);
        IImage leida = PlatformImage.FromStream(entrada, ImageFormat.Jpeg);
        try
        {
            if (Math.Max(leida.Width, leida.Height) > lado)
            {
                var chica = leida.Downsize(lado, disposeOriginal: true);
                leida = chica;
            }
            using var salida = new MemoryStream();
            leida.Save(salida, ImageFormat.Jpeg, calidad / 100f);
            return salida.ToArray();
        }
        finally
        {
            leida.Dispose();
        }
    }

    private static void BorrarTemporal(string? ruta)
    {
        // MediaPicker deja la foto en la caché de la app; la copia buena ya está en memoria.
        try { if (!string.IsNullOrEmpty(ruta) && File.Exists(ruta)) File.Delete(ruta); }
        catch (Exception ex) { Bitacora.Log($"cámara: no se pudo borrar el temporal ({ex.Message})"); }
    }
}
