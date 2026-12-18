// Generado con Pillow 11.1 (imagen 40x30, JPEG calidad 80). «Con» lleva Exif con GPS (S 34°36', O 58°22'),
// orientación 6 y un comentario; «Sin» es la MISMA imagen guardada sin metadatos: los datos comprimidos son idénticos,
// así que quitar los metadatos de «Con» tiene que dar «Sin» byte a byte (referencia externa, no salida propia).
namespace UICascaron.Core.Tests.Fotos;

internal static class MuestrasJpeg
{
    /// <summary>
    /// «Sin» con un byte basura y un Exif con GPS justo antes del SOS: el tamaño se lee (el SOF va antes), pero el
    /// recorrido corta sucio en el byte basura y no llega a ver el Exif escondido.
    /// </summary>
    public static byte[] ConBasuraAntesDelSos()
    {
        var sin = Sin;
        var k = 2;
        while (!(sin[k] == 0xFF && sin[k + 1] == 0xDA)) k++;
        return [.. sin[..k], 0x00, .. App1Exif(), .. sin[k..]];
    }

    /// <summary>Un APP1 Exif armado a mano: IFD0 en <paramref name="ifd0"/> y, si <paramref name="conGps"/>, la etiqueta 0x8825.</summary>
    public static byte[] App1Exif(uint ifd0 = 8, bool conGps = true)
    {
        byte[] tiff =
        [
            (byte)'I', (byte)'I', 0x2A, 0x00, (byte)ifd0, (byte)(ifd0 >> 8), (byte)(ifd0 >> 16), (byte)(ifd0 >> 24),
            0x01, 0x00, (byte)(conGps ? 0x25 : 0x0F), (byte)(conGps ? 0x88 : 0x01), 0x04, 0x00, 0x01, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        ];
        byte[] datos = [.. "Exif\0\0"u8, .. tiff];
        var largo = datos.Length + 2;
        return [0xFF, 0xE1, (byte)(largo >> 8), (byte)largo, .. datos];
    }

    public static byte[] Con => Convert.FromBase64String(B64Con);

    private const string B64Con =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QCoRXhpZgAATU0AKgAAAAgAAwEPAAIAAAAHAAAAMgESAAMAAAABAAYAAIglAAQAAAABAAAAOgAAAABQcn" +
        "VlYmEAAAAEAAEAAgAAAAJTAAAAAAIABQAAAAMAAABwAAMAAgAAAAJXAAAAAAQABQAAAAMAAACIAAAAAAAAACIAAAABAAAAJAAAAAEAAAAAAAAA" +
        "AQAAADoAAAABAAAAFgAAAAEAAAAAAAAAAf/+ABFDYWxsZSBGYWxzYSAxMjP/2wBDAAYEBQYFBAYGBQYHBwYIChAKCgkJChQODwwQFxQYGBcUFh" +
        "YaHSUfGhsjHBYWICwgIyYnKSopGR8tMC0oMCUoKSj/2wBDAQcHBwoIChMKChMoGhYaKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgo" +
        "KCgoKCgoKCgoKCgoKCgoKCj/wAARCAAeACgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAw" +
        "UFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNk" +
        "ZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09f" +
        "b3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKR" +
        "obHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJ" +
        "maoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD52tdN6fLWva6b0+Wt" +
        "+203p8ta1tpvT5axhWMMDme2pgWum9PlrXtdN6fLW/bab0+Wte103p8tdMKx9lgcz21MC203p8tFdta6b0+WiuhVj6yhmfu7nM2um9PlrXtdN6" +
        "fLW7a2KcdK1rWxTjpXzUKx/MGBzF6GHa6b0+Wte103p8tblrYpx0rXtbFOOldMKx9ngcxehhWum/7NFdpa2KcdKK3VY+ro5i+U/9k=";

    public static byte[] Sin => Convert.FromBase64String(B64Sin);

    private const string B64Sin =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAYEBQYFBAYGBQYHBwYIChAKCgkJChQODwwQFxQYGBcUFhYaHSUfGhsjHBYWICwgIyYnKSopGR8tMC" +
        "0oMCUoKSj/2wBDAQcHBwoIChMKChMoGhYaKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCj/wAARCAAe" +
        "ACgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhBy" +
        "JxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKT" +
        "lJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAA" +
        "AAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRom" +
        "JygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExc" +
        "bHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD52tdN6fLWva6b0+Wt+203p8ta1tpvT5axhWMMDme2pgWum9Pl" +
        "rXtdN6fLW/bab0+Wte103p8tdMKx9lgcz21MC203p8tFdta6b0+WiuhVj6yhmfu7nM2um9PlrXtdN6fLW7a2KcdK1rWxTjpXzUKx/MGBzF6GHa" +
        "6b0+Wte103p8tblrYpx0rXtbFOOldMKx9ngcxehhWum/7NFdpa2KcdKK3VY+ro5i+U/9k=";

    public static byte[] ProgresivoCon => Convert.FromBase64String(B64ProgresivoCon);

    private const string B64ProgresivoCon =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QCoRXhpZgAATU0AKgAAAAgAAwEPAAIAAAAHAAAAMgESAAMAAAABAAYAAIglAAQAAAABAAAAOgAAAABQcn" +
        "VlYmEAAAAEAAEAAgAAAAJTAAAAAAIABQAAAAMAAABwAAMAAgAAAAJXAAAAAAQABQAAAAMAAACIAAAAAAAAACIAAAABAAAAJAAAAAEAAAAAAAAA" +
        "AQAAADoAAAABAAAAFgAAAAEAAAAAAAAAAf/bAEMABgQFBgUEBgYFBgcHBggKEAoKCQkKFA4PDBAXFBgYFxQWFhodJR8aGyMcFhYgLCAjJicpKi" +
        "kZHy0wLSgwJSgpKP/bAEMBBwcHCggKEwoKEygaFhooKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKP/C" +
        "ABEIAB4AKAMBIgACEQEDEQH/xAAXAAEBAQEAAAAAAAAAAAAAAAAEAAUH/8QAFwEBAQEBAAAAAAAAAAAAAAAAAwUCB//aAAwDAQACEAMQAAAB50" +
        "x68GBegtLILbkrZi3rm8wCtzEsgtqSt//EABYQAQEBAAAAAAAAAAAAAAAAAAIAA//aAAgBAQABBQI5xzjnHOOcc45xzjnHOOcc45xzjnERERER" +
        "F//EABgRAAMBAQAAAAAAAAAAAAAAAAADBAIh/9oACAEDAQE/AUUiKTFPBFAigxRw/8QAFxEAAwEAAAAAAAAAAAAAAAAAAAECEv/aAAgBAgEBPw" +
        "FWKzYrFZs//8QAFBABAAAAAAAAAAAAAAAAAAAAQP/aAAgBAQAGPwIn/8QAFhABAQEAAAAAAAAAAAAAAAAAAGEB/9oACAEBAAE/IZpppooooppp" +
        "pppps2bNmzf/2gAMAwEAAgADAAAAELVw0G/P/8QAGBEAAwEBAAAAAAAAAAAAAAAAAAEhMVH/2gAIAQMBAT8QxpjTuGwbBo//xAAWEQEBAQAAAA" +
        "AAAAAAAAAAAAABEAD/2gAIAQIBAT8QlFUZ/8QAFxABAQEBAAAAAAAAAAAAAAAAMQAhEP/aAAgBAQABPxAIECBChQoUCBAgQIHAwlhLCWEsJf/Z";

    public static byte[] ProgresivoSin => Convert.FromBase64String(B64ProgresivoSin);

    private const string B64ProgresivoSin =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAYEBQYFBAYGBQYHBwYIChAKCgkJChQODwwQFxQYGBcUFhYaHSUfGhsjHBYWICwgIyYnKSopGR8tMC" +
        "0oMCUoKSj/2wBDAQcHBwoIChMKChMoGhYaKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCj/wgARCAAe" +
        "ACgDASIAAhEBAxEB/8QAFwABAQEBAAAAAAAAAAAAAAAABAAFB//EABcBAQEBAQAAAAAAAAAAAAAAAAMFAgf/2gAMAwEAAhADEAAAAedMevBgXo" +
        "LSyC25K2Yt65vMArcxLILakrf/xAAWEAEBAQAAAAAAAAAAAAAAAAACAAP/2gAIAQEAAQUCOcc45xzjnHOOcc45xzjnHOOcc45xERERERf/xAAY" +
        "EQADAQEAAAAAAAAAAAAAAAAAAwQCIf/aAAgBAwEBPwFFIikxTwRQIoMUcP/EABcRAAMBAAAAAAAAAAAAAAAAAAABAhL/2gAIAQIBAT8BVis2Kx" +
        "WbP//EABQQAQAAAAAAAAAAAAAAAAAAAED/2gAIAQEABj8CJ//EABYQAQEBAAAAAAAAAAAAAAAAAABhAf/aAAgBAQABPyGaaaaKKKKaaaaaabNm" +
        "zZs3/9oADAMBAAIAAwAAABC1cNBvz//EABgRAAMBAQAAAAAAAAAAAAAAAAABITFR/9oACAEDAQE/EMaY07hsGwaP/8QAFhEBAQEAAAAAAAAAAA" +
        "AAAAAAARAA/9oACAECAQE/EJRVGf/EABcQAQEBAQAAAAAAAAAAAAAAADEAIRD/2gAIAQEAAT8QCBAgQoUKFAgQIECBwMJYSwlhLCX/2Q==";

    public static byte[] ExifSinGps => Convert.FromBase64String(B64ExifSinGps);

    private const string B64ExifSinGps =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QAqRXhpZgAATU0AKgAAAAgAAQEPAAIAAAAHAAAAGgAAAABTaW5HcHMAAP/bAEMABgQFBgUEBgYFBgcHBg" +
        "gKEAoKCQkKFA4PDBAXFBgYFxQWFhodJR8aGyMcFhYgLCAjJicpKikZHy0wLSgwJSgpKP/bAEMBBwcHCggKEwoKEygaFhooKCgoKCgoKCgoKCgo" +
        "KCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKP/AABEIAB4AKAMBIgACEQEDEQH/xAAfAAABBQEBAQEBAQAAAAAAAAAAAQIDBA" +
        "UGBwgJCgv/xAC1EAACAQMDAgQDBQUEBAAAAX0BAgMABBEFEiExQQYTUWEHInEUMoGRoQgjQrHBFVLR8CQzYnKCCQoWFxgZGiUmJygpKjQ1Njc4" +
        "OTpDREVGR0hJSlNUVVZXWFlaY2RlZmdoaWpzdHV2d3h5eoOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1d" +
        "bX2Nna4eLj5OXm5+jp6vHy8/T19vf4+fr/xAAfAQADAQEBAQEBAQEBAAAAAAAAAQIDBAUGBwgJCgv/xAC1EQACAQIEBAMEBwUEBAABAncAAQID" +
        "EQQFITEGEkFRB2FxEyIygQgUQpGhscEJIzNS8BVictEKFiQ04SXxFxgZGiYnKCkqNTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dn" +
        "d4eXqCg4SFhoeIiYqSk5SVlpeYmZqio6Slpqeoqaqys7S1tre4ubrCw8TFxsfIycrS09TV1tfY2dri4+Tl5ufo6ery8/T19vf4+fr/2gAMAwEA" +
        "AhEDEQA/APna103p8ta9rpvT5a37bTeny1rW2m9PlrGFYwwOZ7amBa6b0+Wte103p8tb9tpvT5a17XTeny10wrH2WBzPbUwLbTeny0V21rpvT5" +
        "aK6FWPrKGZ+7ucza6b0+Wte103p8tbtrYpx0rWtbFOOlfNQrH8wYHMXoYdrpvT5a17XTeny1uWtinHSte1sU46V0wrH2eBzF6GFa6b/s0V2lrY" +
        "px0ordVj6ujmL5T/2Q==";

}
