using System.Buffers;
using System.Text.Json;

namespace Astra.Gateway.Protocol;

/// <summary>
/// Reads the contents of a validated JSON string (without its quotes) as unescaped UTF-8. Each chunk
/// ends on a scalar boundary. Plain bytes are borrowed and the JSON reader decodes escaped chunks.
/// The current span is only valid until the next iteration.
/// </summary>
internal ref struct JsonStringChunks(ReadOnlySpan<byte> content)
{
    private const int BufferSize = 16 * 1024;
    internal const int MaxBytes = BufferSize - 2; // room for the surrounding quotes
    private ReadOnlySpan<byte> _remaining = content;
    private byte[]? _scratch;

    public readonly JsonStringChunks GetEnumerator() => this;

    public ReadOnlySpan<byte> Current { get; private set; }

    public bool MoveNext()
    {
        if (_remaining.IsEmpty) return false;
        var count = _remaining.Length <= MaxBytes ? _remaining.Length : Boundary(_remaining);
        var chunk = _remaining[..count];
        _remaining = _remaining[count..];
        if (!chunk.Contains((byte)'\\'))
        {
            Current = chunk;
            return true;
        }

        _scratch ??= ArrayPool<byte>.Shared.Rent(2 * BufferSize);
        var quoted = _scratch.AsSpan(0, count + 2);
        quoted[0] = quoted[^1] = (byte)'"';
        chunk.CopyTo(quoted[1..]);
        var reader = new Utf8JsonReader(quoted);
        reader.Read();
        var decoded = _scratch.AsSpan(BufferSize);
        Current = decoded[..reader.CopyString(decoded)];
        return true;
    }

    private static int Boundary(ReadOnlySpan<byte> raw)
    {
        var end = MaxBytes;
        while ((raw[end] & 0xc0) == 0x80) end--; // UTF-8 continuation
        // Only the last twelve bytes can contain the start of a split escape (two \u escapes
        // for a surrogate pair). Start before any run of backslashes so a literal \\ stays paired.
        var pos = end - 12;
        while (pos > 0 && raw[pos - 1] == (byte)'\\') pos--;
        while (pos < end)
        {
            var slash = raw[pos..end].IndexOf((byte)'\\');
            if (slash < 0) break;
            pos += slash;
            var width = raw[pos + 1] != (byte)'u' ? 2
                : (raw[pos + 2] | 32) == 'd' && "89aAbB"u8.Contains(raw[pos + 3]) ? 12 : 6;
            if (width > end - pos) return pos;
            pos += width;
        }
        return end;
    }

    public readonly void Dispose()
    {
        if (_scratch is not null) ArrayPool<byte>.Shared.Return(_scratch);
    }
}
