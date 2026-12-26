namespace UICascaron.Core.Outbox;

/// <summary>
/// K2-4 — Los topes de un envío al receptor, separados por tramo, con las cifras de la prueba medida de la bandeja
/// (expediente 0003, escenarios E5 y E6: con la subida de <c>edge</c> o <c>umts</c>, de unos 120 kbit/s, una foto de
/// 300 KB llega con un tope de 20 s por pedido y las de 1 MB y 3 MB no terminan nunca, porque el tope corta la subida y
/// se reintenta sin fin).
///
///   conexión  establecer la conexión (DNS, TCP y TLS): tope corto, aparte del pedido.
///   JSON      el pedido de una fila (POST): fijo y chico, porque la fila sin fotos es chica.
///   adjunto   el PUT de una foto: crece con el tamaño (ver <see cref="TopeDelAdjunto"/>).
///   vigía     mientras sube el cuerpo del PUT, sin avanzar un byte en <see cref="SinAvance"/>, se corta.
/// </summary>
public static class TopesDelEnvio
{
    /// <summary>
    /// K2-4 — Tope para establecer la conexión. En E3 un DNS que tarda 5 s dejó sin enviar a la bandeja con la red sana
    /// porque el tope de 3 s del chequeo de salud no lo dejaba entrar: este tope tiene que pasar ese DNS lento con
    /// margen para TCP y TLS en datos móviles, y seguir siendo corto frente al del pedido.
    /// </summary>
    public static readonly TimeSpan Conexion = TimeSpan.FromSeconds(10);

    /// <summary>
    /// K2-4 — Tope del pedido de una fila (JSON, sin fotos). Es el tope de 20 s de antes: en todos los escenarios de E1 y
    /// E5 las filas llegaron con él (m1 = 1), también con <c>edge</c> y <c>umts</c>.
    /// </summary>
    public static readonly TimeSpan DelJson = TimeSpan.FromSeconds(20);

    /// <summary>
    /// K2-4 — Piso del tope del adjunto: los mismos 20 s, que en E5 alcanzaron para una foto de unos 300 KB a 120 kbit/s.
    /// Cubre la conexión, la respuesta y la parte fija del pedido aunque la foto sea chica.
    /// </summary>
    public static readonly TimeSpan PisoDelAdjunto = TimeSpan.FromSeconds(20);

    /// <summary>
    /// K2-4 — Velocidad mínima de subida con la que se calcula el tiempo por byte: unos 120 kbit/s, la subida medida con
    /// <c>edge</c> y <c>umts</c> en E5 (20 s para unos 300 KB). En bytes por segundo: 120 000 / 8 = 15 000.
    /// </summary>
    public const int VelocidadMinimaBytesPorSegundo = 120_000 / 8;

    /// <summary>
    /// K2-4 — Techo del tope del adjunto: 300 s. La foto más grande de la prueba (3 MB, E5) necesita 20 s + 210 s a la
    /// velocidad mínima y queda adentro. Lo que pase de unos 4,2 MB a esa velocidad no entra: para eso está la subida
    /// reanudable (Propuesta §3.4), que todavía no existe. El vigía corta antes si la subida se detiene.
    /// </summary>
    public static readonly TimeSpan TechoDelAdjunto = TimeSpan.FromSeconds(300);

    /// <summary>
    /// K2-4 — El vigía de «sin avance»: 30 s sin que pase un byte del cuerpo. Tiene que dejar pasar los cortes de 5 s de E6
    /// y el tiempo que el sistema tarda en vaciar el búfer del socket a 120 kbit/s (30 s son unos 450 KB), y cortar mucho
    /// antes del techo cuando la subida quedó colgada. Es la cifra más alta que se probó en E3 (D = 30 s). El tamaño real del
    /// búfer del socket en el teléfono no se midió: se confirma en la prueba en el emulador.
    /// </summary>
    public static readonly TimeSpan SinAvance = TimeSpan.FromSeconds(30);

    /// <summary>
    /// K2-4 — Desde este intento fallido de una misma foto, el aviso al encuestador. Uno puede ser un corte de paso (E6) y
    /// dos, mala suerte; tres seguidos, cada uno con un tope ya calculado para 120 kbit/s, dicen que la red está por debajo
    /// de la mínima medida o se corta todo el tiempo. Criterio, no medida: se revisa con la prueba en el emulador.
    /// </summary>
    public const int IntentosParaAvisar = 3;

    /// <summary>
    /// K2-4 — El tope del PUT de un adjunto de <paramref name="bytes"/> bytes, en tres tramos:
    ///
    ///   tope = min(TechoDelAdjunto, PisoDelAdjunto + bytes / VelocidadMinimaBytesPorSegundo)
    ///        = min(300 s, 20 s + bytes / 15 000 B/s)
    ///
    /// 0 bytes → 20 s (piso); 300 KB → 40 s; 1 MB → unos 90 s; 3 MB → unos 230 s; desde unos 4,2 MB → 300 s (techo).
    /// Fuente: prueba medida de la bandeja, E5 y E6 (expediente 0003).
    /// </summary>
    public static TimeSpan TopeDelAdjunto(long bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "Un adjunto no tiene bytes negativos.");
        var tope = PisoDelAdjunto + TimeSpan.FromSeconds((double)bytes / VelocidadMinimaBytesPorSegundo);
        return tope < TechoDelAdjunto ? tope : TechoDelAdjunto;
    }

    /// <summary>K2-4 — El aviso al encuestador para una foto que lleva <paramref name="intentos"/> intentos fallidos, o null.</summary>
    public static string? AvisoDe(string id, int intentos) =>
        intentos >= IntentosParaAvisar ? $"la foto {id} no termina de subir: probá con wifi" : null;
}
