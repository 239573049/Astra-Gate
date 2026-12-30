using System.Buffers;
using Astra.Core;

namespace Astra.Desktop.Core.Api;

/// <summary>One server-sent-events frame. Port of <c>SseMessage</c> (web/src/api/client.ts), but the payload stays text: decode it with <see cref="ApiClient.StreamAsync{T}"/>.</summary>
/// <param name="Event">The <c>event:</c> field; "" when the frame carried none.</param>
/// <param name="Data">The <c>data:</c> lines joined with "\n".</param>
public sealed record SseMessage(string Event, string Data);

/// <summary>
/// Incremental text/event-stream parser, a port of <c>createSseParser</c> (web/src/api/client.ts): a blank line dispatches a
/// frame, <c>data:</c> lines join with "\n", comment lines (":") and frames without data are dropped. Line ends are
/// CRLF, LF or CR. Not thread-safe (one parser per stream).
/// </summary>
public sealed class SseParser : IDisposable
{
    private static readonly SearchValues<string> Boundaries = SearchValues.Create(["\r\n\r\n", "\n\n", "\r\r"], StringComparison.Ordinal);
    private readonly PooledBufferWriter<char> _buffer = new();

    public void Dispose() => _buffer.Dispose();

    /// <summary>Feeds a decoded chunk and returns the frames it completed.</summary>
    public List<SseMessage> Feed(string chunk) => Feed(chunk.AsSpan());

    internal List<SseMessage> Feed(ReadOnlySpan<char> chunk)
    {
        // Only the final three characters of a partial frame can begin a split delimiter.
        var searchFrom = Math.Max(0, _buffer.WrittenSpan.Length - 3);
        _buffer.Append(chunk);
        var remaining = _buffer.WrittenSpan;
        var messages = new List<SseMessage>();
        while (true)
        {
            var offset = remaining[searchFrom..].IndexOfAny(Boundaries);
            if (offset < 0) break;
            var end = searchFrom + offset;
            if (ParseFrame(remaining[..end]) is { } message) messages.Add(message);
            remaining = remaining[(end + (remaining[end..].StartsWith("\r\n\r\n") ? 4 : 2))..];
            searchFrom = 0;
        }
        if (remaining.Length != _buffer.WrittenSpan.Length) _buffer.Consume(_buffer.WrittenSpan.Length - remaining.Length);
        return messages;
    }

    private static SseMessage? ParseFrame(ReadOnlySpan<char> frame)
    {
        var ev = "";
        string? first = null;
        List<string>? lines = null;
        foreach (var part in frame.SplitAny("\r\n"))
        {
            var line = frame[part];
            var colon = line.IndexOf(':');
            var field = colon < 0 ? line : line[..colon];
            var value = colon < 0 ? [] : line[(colon + 1)..];
            if (!value.IsEmpty && value[0] == ' ') value = value[1..];
            if (field.SequenceEqual("event")) ev = value.ToString();
            else if (field.SequenceEqual("data"))
            {
                if (first is null) first = value.ToString();
                else (lines ??= [first]).Add(value.ToString());
            }
        }
        return first is null ? null : new SseMessage(ev, lines is null ? first : string.Join('\n', lines));
    }
}

/// <summary>
/// How <see cref="ApiClient.StreamReconnectingAsync{T}"/> keeps a feed alive. Ports the loop in web/src/api/liveRequests.ts
/// (1 s, doubling to 15 s). Differences: the delay also resets once a connection opened (web resets only when the stream
/// ended cleanly, so a server restart left it at the cap), and the "page hidden" pause becomes the injectable <see cref="Gate"/>.
/// </summary>
public sealed class SseReconnectOptions
{
    /// <summary>Wait before the first retry; also what the wait falls back to after a connection that opened.</summary>
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Cap of the doubling wait.</summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The server accepted the stream (before any event).</summary>
    public Action? OnOpen { get; init; }

    /// <summary>The connection ended or failed (null error: the server closed it cleanly); fires before the wait.</summary>
    public Action<Exception?>? OnDrop { get; init; }

    /// <summary>Awaited before every connection attempt; hold it while the feed is not wanted (window hidden). Replaces the web's visibilitychange handling.</summary>
    public Func<CancellationToken, Task>? Gate { get; init; }

    /// <summary>Clock for the waits; tests inject a manual one.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;
}
