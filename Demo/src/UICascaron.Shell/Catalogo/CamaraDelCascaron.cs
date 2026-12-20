using System.Text.Json;
using Microsoft.Maui.Graphics.Platform;
using UICascaron.Core.Fotos;
using UICascaron.Shell.Data;
using IImage = Microsoft.Maui.Graphics.IImage;
using ImageFormat = Microsoft.Maui.Graphics.ImageFormat;

namespace UICascaron.Shell.Catalogo;

/// <summary>
/// camera.capture 1.0.0 — camera.capture, camera.discard y camera.pending (puente 2.4). La cámara es la del sistema; la
/// foto queda en <see cref="AlmacenDeFotos"/> (FileSystem.AppDataDirectory/fotos) y al puente cruza sólo
/// <see cref="FotoCapturada"/>: id, tamaño y miniatura.
///
/// Orden de una captura:
///   1. ¿Hay cámara? Si no, CapacidadNoDisponible (-32002) con un mensaje para la persona.
///   2. El permiso, en el uso (P12): si el sistema dice que conviene explicarlo, primero el motivo
///      (<see cref="PermisoDeCamara.Motivo"/>); después el diálogo del sistema. Negado → PermisoDenegado (-32003); negado
///      para siempre → el mismo código con el mensaje que manda a Ajustes.
///   3. Android: el intent propio de <see cref="CamaraDelSistema"/>, con la ruta de destino anotada ANTES de abrir la
///      cámara (<see cref="CapturaPendiente"/>, en la configuración). Si el sistema cierra la app con la cámara al
///      frente, camera.pending entrega la foto al volver, o avisa que no llegó. iOS: MediaPicker, con RotateImage y sin
///      metadatos (iOS no mata el proceso por abrir la cámara del sistema; la captura interrumpida es de Android).
///      Si la persona cancela, la respuesta es {foto: null}.
///   4. La foto queda derecha, dentro de maxLado y sin metadatos (<see cref="Jpeg.QuitarMetadatos"/>); se comprueba que
///      no quedó ubicación.
///   5. Se guarda como «suelta» y se arma la miniatura (<see cref="ReglaDeMiniatura"/>).
/// </summary>
public sealed class CamaraDelCascaron(AlmacenDeFotos almacen, IDb db)
{
    public const string Capturar = "camera.capture";
    public const string Descartar = "camera.discard";
    public const string Pendiente = "camera.pending";

    public static bool Atiende(string metodo) => metodo is Capturar or Descartar or Pendiente;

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
            case Pendiente:
                return await PendienteAsync(ct);
            default:
                throw new InvalidOperationException($"«{metodo}» no es de la cámara.");
        }
    }

    private async Task<RespuestaDeCaptura> CapturarAsync(ParametrosDeCaptura parametros, CancellationToken ct)
    {
        if (!MediaPicker.Default.IsCaptureSupported) throw PermisoDeCamara.SinCamara();

        await MainThread.InvokeOnMainThreadAsync(PedirPermisosAsync);
#if ANDROID
        return await CapturarEnAndroidAsync(parametros, ct);
#else
        return await CapturarConMediaPickerAsync(parametros, ct);
#endif
    }

#if ANDROID
    private async Task<RespuestaDeCaptura> CapturarEnAndroidAsync(ParametrosDeCaptura parametros, CancellationToken ct)
    {
        var marca = CapturaPendiente.Nueva(parametros, DateTimeOffset.UtcNow);
        var ruta = CamaraDelSistema.RutaDe(marca.Id);
        Directory.CreateDirectory(CamaraDelSistema.Carpeta);
        // ANTES de abrir la cámara: si el sistema cierra la app con la cámara al frente, el próximo arranque sabe dónde
        // está la foto. Sin la marca guardada no se abre (una foto sacada que después nadie encuentra es peor).
        await db.EscribirConfiguracionAsync(CapturaPendiente.ClaveDeConfiguracion, marca.ComoJson(), ct);
        Bitacora.Log($"cámara: abre la cámara del sistema (captura {marca.Id} anotada)");
        try
        {
            bool aceptada;
            try
            {
                aceptada = await MainThread.InvokeOnMainThreadAsync<bool>(() => CamaraDelSistema.AbrirAsync(ruta));
            }
            catch (global::Android.Content.ActivityNotFoundException)
            {
                throw PermisoDeCamara.SinCamara();
            }

            var existe = File.Exists(ruta);
            var bytes = existe ? await File.ReadAllBytesAsync(ruta, ct) : Array.Empty<byte>();
            if (!aceptada)
            {
                Bitacora.Log("cámara: la persona canceló");
                return new RespuestaDeCaptura(null);
            }
            if (CapturaPendiente.Desenlace(bytes, existe) != EstadoDeCaptura.Recuperada)
            {
                // La app de cámara dijo «listo» sin escribir en EXTRA_OUTPUT (o lo dejó a medias).
                Bitacora.Log($"cámara: la cámara volvió sin la foto ({(existe ? bytes.Length + " bytes" : "sin archivo")})");
                throw new InvalidOperationException("La app de cámara no guardó la foto. Probá de nuevo.");
            }
            return new RespuestaDeCaptura(await GuardarAsync(CamaraDelSistema.Preparar(ruta, parametros.MaxLado, parametros.Calidad), bytes.Length, "cámara", ct));
        }
        finally
        {
            await OlvidarAsync(marca);
        }
    }
#else
    private async Task<RespuestaDeCaptura> CapturarConMediaPickerAsync(ParametrosDeCaptura parametros, CancellationToken ct)
    {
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

        var jpeg = original;
        if (Jpeg.LeerDimensiones(jpeg) is not { } d || Math.Max(d.Ancho, d.Alto) > parametros.MaxLado)
            jpeg = Recodificar(jpeg, parametros.MaxLado, parametros.Calidad);
        return new RespuestaDeCaptura(await GuardarAsync(jpeg, original.Length, "cámara", ct));
    }
#endif

    /// <summary>
    /// camera.pending — La captura que quedó interrumpida porque el sistema cerró la app con la cámara abierta. Con el
    /// archivo completo: la foto, como la de camera.capture; sin él: {perdida: true}. En los dos casos la marca se borra
    /// (se entrega una sola vez). Sin marca, o con la cámara de este mismo proceso todavía abierta: {}.
    /// </summary>
    private async Task<object> PendienteAsync(CancellationToken ct)
    {
        var marca = CapturaPendiente.DesdeJson(await db.LeerConfiguracionAsync(CapturaPendiente.ClaveDeConfiguracion, ct));
        if (marca is null) return new { };
#if ANDROID
        if (CamaraDelSistema.HayUnaEnCurso) return new { };
        try
        {
            var ruta = CamaraDelSistema.RutaDe(marca.Id);
            var existe = File.Exists(ruta);
            var bytes = existe ? await File.ReadAllBytesAsync(ruta, ct) : Array.Empty<byte>();
            var estado = CapturaPendiente.Siguiente(EstadoDeCaptura.Pedida, CapturaPendiente.Desenlace(bytes, existe));
            if (estado == EstadoDeCaptura.Recuperada)
            {
                try
                {
                    var foto = await GuardarAsync(CamaraDelSistema.Preparar(ruta, marca.MaxLado, marca.Calidad), bytes.Length, "recuperada", ct);
                    CapturaPendiente.Siguiente(estado, EstadoDeCaptura.Entregada);
                    Bitacora.Log($"cámara: la captura interrumpida de {marca.Pedida:O} se recuperó como {foto.Id}");
                    return new RespuestaDePendiente(foto, null);
                }
                catch (Exception ex)
                {
                    Bitacora.Error("cámara: la captura interrumpida no se pudo preparar", ex);
                }
            }
            Bitacora.Log($"cámara: la captura interrumpida de {marca.Pedida:O} se perdió ({(existe ? bytes.Length + " bytes, no es un JPEG completo" : "sin archivo")})");
            return new RespuestaDePendiente(null, true);
        }
        finally
        {
            await OlvidarAsync(marca);
        }
#else
        await OlvidarAsync(marca);
        return new { };
#endif
    }

    /// <summary>La marca se borra (valor vacío: la tabla clave-valor no tiene borrado) y, en Android, el archivo de destino.</summary>
    private async Task OlvidarAsync(CapturaPendiente marca)
    {
        try
        {
            await db.EscribirConfiguracionAsync(CapturaPendiente.ClaveDeConfiguracion, "");
#if ANDROID
            File.Delete(CamaraDelSistema.RutaDe(marca.Id));
#endif
        }
        catch (Exception ex)
        {
            Bitacora.Error("cámara: no se pudo borrar la captura pendiente", ex);
        }
    }

    /// <summary>Sin metadatos, con su miniatura, como suelta. <paramref name="origen"/> va sólo a la bitácora.</summary>
    private async Task<FotoCapturada> GuardarAsync(byte[] jpeg, long original, string origen, CancellationToken ct)
    {
        jpeg = Jpeg.QuitarMetadatos(jpeg);
        if (Jpeg.TieneUbicacion(jpeg))
            throw new InvalidOperationException("La foto conserva la ubicación después de limpiarla: no se guarda.");
        var (ancho, alto) = Jpeg.LeerDimensiones(jpeg) ?? throw new InvalidOperationException("La foto no se pudo leer.");
        var miniatura = Miniatura(jpeg);
        var id = IdDeFoto.Nuevo();
        await almacen.GuardarSueltaAsync(id, jpeg, ct);
        Bitacora.Log($"cámara: foto {id} ({origen}) {ancho}x{alto}, {jpeg.Length} bytes (original {original}), miniatura {miniatura.Length} caracteres");
        return new FotoCapturada(id, FotoCapturada.TipoJpeg, ancho, alto, jpeg.Length, miniatura);
    }

    /// <summary>P12 — Permiso en el uso, con el motivo antes del diálogo del sistema cuando el sistema dice que conviene.</summary>
    private static async Task PedirPermisosAsync()
    {
        // Sólo la cámara: en Android el intent propio escribe en files/camara por un FileProvider, sin almacenamiento
        // externo (MediaPicker sí lo exigía debajo de Android 13).
        await PedirAsync<Permissions.Camera>(almacenamiento: false);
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
