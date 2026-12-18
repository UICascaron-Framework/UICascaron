using System.Buffers.Binary;
using System.Text;

namespace UICascaron.Core.Fotos;

/// <summary>
/// Lo poco que el cascarón necesita saber de un JPEG sin decodificarlo: si es JPEG, su tamaño y sus metadatos.
/// Recorre los segmentos (ITU-T T.81, anexo B) y no toca los datos comprimidos: quitar metadatos no recomprime.
///
/// Qué se quita (<see cref="QuitarMetadatos"/>): APP1 (Exif, donde va el GPS, y XMP, que también puede llevarlo),
/// APP13 (Photoshop/IPTC, con lugar en texto), los APP2 «MPF» (imágenes secundarias, cada una con su Exif) y los
/// comentarios, y todo lo que venga después del fin de imagen (ahí van esas imágenes secundarias).
/// Qué queda: APP0 (JFIF), APP2 «ICC_PROFILE» (el color), APP14 (Adobe, necesario para leer algunos JPEG) y los
/// segmentos de la imagen. La orientación de Exif también se va: por eso la foto se gira antes (MediaPicker con
/// RotateImage), y los píxeles quedan derechos.
/// </summary>
public static class Jpeg
{
    private const byte Marca = 0xFF;
    private const byte Soi = 0xD8, Eoi = 0xD9, Sos = 0xDA;
    private const byte App0 = 0xE0, App1 = 0xE1, App2 = 0xE2, App13 = 0xED, App14 = 0xEE, Com = 0xFE;

    /// <summary>Cuántas imágenes pegadas después del fin de imagen se miran como mucho (MPF trae una o dos).</summary>
    public const int ImagenesSecundariasMaximas = 8;

    public static bool EsJpeg(ReadOnlySpan<byte> b) => b.Length >= 4 && b[0] == Marca && b[1] == Soi && b[2] == Marca;

    /// <summary>
    /// ¿Un solo JPEG entero y nada más? Los segmentos se recorren sin cortes hasta el fin de imagen, y el fin de imagen es
    /// lo último del archivo. Lo que el cascarón guarda pasa siempre (QuitarMetadatos corta en el fin de imagen); el
    /// receptor rechaza lo demás, porque detrás de un byte basura o del fin de imagen puede esconderse otro Exif.
    /// </summary>
    public static bool EstaCompleto(ReadOnlySpan<byte> b)
    {
        var (lista, limpio) = Recorrer(b);
        return limpio && lista[^1].Inicio + 2 == b.Length;
    }

    /// <summary>Ancho y alto del primer SOF (base, progresivo o sin pérdida); null si no es un JPEG legible.</summary>
    public static (int Ancho, int Alto)? LeerDimensiones(ReadOnlySpan<byte> b)
    {
        foreach (var s in Segmentos(b))
        {
            if (!EsSof(s.Marcador)) continue;
            var datos = b.Slice(s.Inicio + 4, s.Largo - 2);
            if (datos.Length < 5) return null;
            int alto = BinaryPrimitives.ReadUInt16BigEndian(datos[1..]);
            int ancho = BinaryPrimitives.ReadUInt16BigEndian(datos[3..]);
            return ancho > 0 && alto > 0 ? (ancho, alto) : null;
        }
        return null;
    }

    /// <summary>¿Lleva algún APP1 Exif o XMP?</summary>
    public static bool TieneExif(ReadOnlySpan<byte> b)
    {
        foreach (var s in Segmentos(b))
            if (s.Marcador == App1) return true;
        return false;
    }

    /// <summary>
    /// ¿Lleva ubicación? Exif con el puntero al IFD de GPS (etiqueta 0x8825 en el IFD0) o XMP con «GPS» en las
    /// propiedades exif:. También mira lo que venga después del fin de imagen (imágenes secundarias).
    /// </summary>
    public static bool TieneUbicacion(ReadOnlySpan<byte> b)
    {
        // Un bucle con tope y no recursión: una cola de «FF D8 FF D9» repetida no puede agotar la pila.
        for (var imagen = 0; imagen <= ImagenesSecundariasMaximas && !b.IsEmpty; imagen++)
        {
            var fin = 0;
            foreach (var s in Segmentos(b))
            {
                fin = s.Inicio + 2 + s.Largo + s.DatosComprimidos;
                if (s.Marcador != App1) continue;
                var datos = b.Slice(s.Inicio + 4, s.Largo - 2);
                if (ExifConGps(datos) || XmpConGps(datos)) return true;
            }
            // Lo que sigue (MPF): otro JPEG completo, con su Exif.
            if (fin <= 0 || fin >= b.Length) return false;
            var resto = b[fin..];
            var otro = resto.IndexOf(new byte[] { Marca, Soi, Marca });
            if (otro < 0) return false;
            b = resto[otro..];
        }
        return false;
    }

    /// <summary>
    /// El mismo JPEG sin metadatos de ubicación ni de cámara (ver la clase). Si no es un JPEG legible, ArgumentException:
    /// el cascarón no guarda lo que no puede limpiar.
    /// </summary>
    public static byte[] QuitarMetadatos(byte[] jpeg)
    {
        if (!EsJpeg(jpeg)) throw new ArgumentException("No es un JPEG.", nameof(jpeg));
        using var salida = new MemoryStream(jpeg.Length);
        salida.WriteByte(Marca);
        salida.WriteByte(Soi);
        var vioElFin = false;
        foreach (var s in Segmentos(jpeg))
        {
            var largoTotal = s.Marcador == Eoi ? 2 : 2 + s.Largo + s.DatosComprimidos;
            if (Conservar(jpeg, s)) salida.Write(jpeg, s.Inicio, largoTotal);
            if (s.Marcador == Eoi) { vioElFin = true; break; }
        }
        if (!vioElFin) throw new ArgumentException("El JPEG está cortado: no tiene fin de imagen.", nameof(jpeg));
        return salida.ToArray();
    }

    private static bool Conservar(byte[] b, Segmento s) => s.Marcador switch
    {
        App1 or App13 or Com => false,
        App2 => Empieza(b.AsSpan(s.Inicio + 4, s.Largo - 2), "ICC_PROFILE\0"),
        >= App0 and <= 0xEF => s.Marcador is App0 or App14,
        _ => true
    };

    private static bool EsSof(byte m) => m is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;

    private static bool Empieza(ReadOnlySpan<byte> datos, string ascii) =>
        datos.Length >= ascii.Length && datos[..ascii.Length].SequenceEqual(Encoding.ASCII.GetBytes(ascii));

    private static bool XmpConGps(ReadOnlySpan<byte> datos) =>
        Empieza(datos, "http://ns.adobe.com/xap/1.0/\0") && Encoding.UTF8.GetString(datos).Contains("GPS", StringComparison.Ordinal);

    private static bool ExifConGps(ReadOnlySpan<byte> datos)
    {
        if (!Empieza(datos, "Exif\0\0") || datos.Length < 14) return false;
        // Las posiciones del Exif vienen del archivo: se comparan en long para que un valor enorme no dé la vuelta.
        var tiff = datos[6..];
        bool little;
        if (tiff[0] == 'I' && tiff[1] == 'I') little = true;
        else if (tiff[0] == 'M' && tiff[1] == 'M') little = false;
        else return false;
        uint U32(ReadOnlySpan<byte> x) => little ? BinaryPrimitives.ReadUInt32LittleEndian(x) : BinaryPrimitives.ReadUInt32BigEndian(x);
        ushort U16(ReadOnlySpan<byte> x) => little ? BinaryPrimitives.ReadUInt16LittleEndian(x) : BinaryPrimitives.ReadUInt16BigEndian(x);
        var ifd0 = U32(tiff[4..]);
        if ((long)ifd0 + 2 > tiff.Length) return false;
        var entradas = U16(tiff[(int)ifd0..]);
        for (var i = 0; i < entradas; i++)
        {
            var en = (long)ifd0 + 2 + (long)i * 12;
            if (en + 12 > tiff.Length) return false;
            if (U16(tiff[(int)en..]) == 0x8825) return true;   // GPSInfo IFD pointer (Exif 2.3, tabla 4)
        }
        return false;
    }

    /// <param name="Inicio">Posición del 0xFF del marcador.</param>
    /// <param name="Largo">El campo de largo del segmento (incluye sus 2 bytes); 0 para EOI.</param>
    /// <param name="DatosComprimidos">Bytes de datos comprimidos que siguen a un SOS, hasta el próximo marcador.</param>
    private readonly record struct Segmento(byte Marcador, int Inicio, int Largo, int DatosComprimidos);

    /// <summary>Los segmentos después del SOI, hasta el EOI incluido, o hasta donde el archivo deja de tener forma.</summary>
    private static List<Segmento> Segmentos(ReadOnlySpan<byte> b) => Recorrer(b).Lista;

    /// <summary>Como <see cref="Segmentos"/>, y además si el recorrido llegó limpio al EOI (sin bytes fuera de lugar).</summary>
    private static (List<Segmento> Lista, bool Limpio) Recorrer(ReadOnlySpan<byte> b)
    {
        var lista = new List<Segmento>();
        if (!EsJpeg(b)) return (lista, false);
        var i = 2;
        while (i + 1 < b.Length)
        {
            if (b[i] != Marca) return (lista, false);   // un byte que no es marcador: corte sucio
            while (i + 1 < b.Length && b[i + 1] == Marca) i++;   // bytes de relleno 0xFF
            if (i + 1 >= b.Length) return (lista, false);
            var m = b[i + 1];
            if (m == Eoi) { lista.Add(new(m, i, 0, 0)); return (lista, true); }
            if (m is 0x01 or >= 0xD0 and <= 0xD7) { i += 2; continue; }   // marcadores sin largo
            if (i + 4 > b.Length) return (lista, false);
            int largo = BinaryPrimitives.ReadUInt16BigEndian(b[(i + 2)..]);
            if (largo < 2 || i + 2 + largo > b.Length) return (lista, false);
            var comprimidos = 0;
            if (m == Sos)
            {
                // Datos comprimidos: terminan en el primer 0xFF seguido de algo que no es relleno (00) ni RSTn.
                var j = i + 2 + largo;
                while (j + 1 < b.Length && !(b[j] == Marca && b[j + 1] != 0x00 && b[j + 1] is not (>= 0xD0 and <= 0xD7)))
                    j++;
                if (j + 1 >= b.Length) j = b.Length;
                comprimidos = j - (i + 2 + largo);
            }
            lista.Add(new(m, i, largo, comprimidos));
            i += 2 + largo + comprimidos;
        }
        return (lista, false);
    }
}
