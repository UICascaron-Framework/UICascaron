using System.Net;

namespace UICascaron.Core.Outbox;

/// <summary>
/// K2-4 — El vigía de «sin avance»: un CancellationTokenSource que se rearma con cada byte que pasa. Si durante
/// <see cref="SinAvance"/> no pasa ninguno, cancela su <see cref="Token"/> y el pedido se corta aunque no haya llegado
/// a su tope. El reloj entra como TimeProvider para probarlo sin esperar (Core.Tests).
///
/// Un corte del vigía es una falla de red: la fila se reintenta con el backoff de siempre (K2-7), nunca va a carta muerta,
/// y suma un intento al adjunto que estaba subiendo (K2-4).
/// </summary>
public sealed class VigiaDeAvance : IDisposable
{
    private readonly CancellationTokenSource _cts;
    private long _bytes;
    private int _activo;

    public VigiaDeAvance(TimeSpan sinAvance, TimeProvider reloj)
    {
        if (sinAvance <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(sinAvance));
        SinAvance = sinAvance;
        _cts = new CancellationTokenSource(Timeout.InfiniteTimeSpan, reloj);
    }

    public TimeSpan SinAvance { get; }

    /// <summary>Se cancela cuando el cuerpo no avanzó durante <see cref="SinAvance"/>.</summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>True si el vigía cortó (y no otro tope ni quien llamó).</summary>
    public bool Corto => _cts.IsCancellationRequested;

    /// <summary>Los bytes del cuerpo que ya pasaron.</summary>
    public long Bytes => Interlocked.Read(ref _bytes);

    /// <summary>Empieza a vigilar: desde ahora, <see cref="SinAvance"/> sin un byte corta.</summary>
    public void Empezar()
    {
        Volatile.Write(ref _activo, 1);
        Rearmar();
    }

    /// <summary>Pasaron <paramref name="bytes"/> bytes: el plazo vuelve a empezar.</summary>
    public void Avanzo(int bytes)
    {
        Interlocked.Add(ref _bytes, bytes);
        if (bytes > 0) Rearmar();
    }

    /// <summary>Terminó el cuerpo: lo que falta (la respuesta) lo cubre el tope del pedido, no el vigía.</summary>
    public void Terminar()
    {
        Volatile.Write(ref _activo, 0);
        try { if (!_cts.IsCancellationRequested) _cts.CancelAfter(Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    private void Rearmar()
    {
        if (Volatile.Read(ref _activo) == 0) return;
        try { if (!_cts.IsCancellationRequested) _cts.CancelAfter(SinAvance); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose() => _cts.Dispose();
}

/// <summary>
/// K2-4 — El cuerpo de un PUT que avisa al vigía cada vez que el sistema acepta un tramo de bytes. Un tramo que no se
/// puede escribir (la red no deja pasar nada) no avisa, y el vigía corta la escritura con su token.
/// </summary>
public sealed class ContenidoConVigia : HttpContent
{
    /// <summary>16 KB: a 120 kbit/s es poco más de un segundo de subida, así el vigía ve el avance de cerca.</summary>
    public const int Tramo = 16 * 1024;

    private readonly byte[] _datos;
    private readonly VigiaDeAvance _vigia;

    public ContenidoConVigia(byte[] datos, VigiaDeAvance vigia)
    {
        _datos = datos;
        _vigia = vigia;
        Headers.ContentLength = datos.Length;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        using var ambos = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _vigia.Token);
        _vigia.Empezar();
        try
        {
            for (var desde = 0; desde < _datos.Length; desde += Tramo)
            {
                var largo = Math.Min(Tramo, _datos.Length - desde);
                await stream.WriteAsync(_datos.AsMemory(desde, largo), ambos.Token);
                _vigia.Avanzo(largo);
            }
            await stream.FlushAsync(ambos.Token);
        }
        finally
        {
            _vigia.Terminar();
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _datos.Length;
        return true;
    }
}
