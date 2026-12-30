using System.Buffers;

namespace Astra.Core;

/// <summary>
/// Temporary contiguous output for JSON and partial SSE frames. One owner. Finish reading the
/// written memory before the next write, consume or dispose.
/// </summary>
public sealed class PooledBufferWriter<T> : IBufferWriter<T>, IDisposable where T : unmanaged
{
    private const int RetainLimit = 32 * 1024;
    private T[] _buffer = [];
    private int _length;

    public ReadOnlySpan<T> WrittenSpan => _buffer.AsSpan(0, _length);

    public ReadOnlyMemory<T> WrittenMemory => _buffer.AsMemory(0, _length);

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _buffer.Length - _length);
        _length += count;
    }

    public Memory<T> GetMemory(int sizeHint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        sizeHint = Math.Max(1, sizeHint);
        if (sizeHint > _buffer.Length - _length)
        {
            var grown = ArrayPool<T>.Shared.Rent(checked(_length + sizeHint));
            WrittenSpan.CopyTo(grown);
            if (_buffer.Length != 0) ArrayPool<T>.Shared.Return(_buffer);
            _buffer = grown;
        }
        return _buffer.AsMemory(_length);
    }

    public Span<T> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;

    public void Append(ReadOnlySpan<T> chunk)
    {
        if (chunk.IsEmpty) return;
        chunk.CopyTo(GetSpan(chunk.Length));
        _length += chunk.Length;
    }

    /// <summary>Discard complete input. A single large frame shouldn't size a long-lived stream forever.</summary>
    public void Consume(int count)
    {
        var tail = WrittenSpan[count..];
        if (_buffer.Length > RetainLimit && tail.Length <= RetainLimit)
        {
            var old = _buffer;
            _buffer = tail.IsEmpty ? [] : ArrayPool<T>.Shared.Rent(tail.Length);
            tail.CopyTo(_buffer);
            ArrayPool<T>.Shared.Return(old);
        }
        else tail.CopyTo(_buffer);
        _length = tail.Length;
    }

    public void Dispose()
    {
        if (_buffer.Length != 0) ArrayPool<T>.Shared.Return(_buffer);
        _buffer = [];
        _length = 0;
    }
}
