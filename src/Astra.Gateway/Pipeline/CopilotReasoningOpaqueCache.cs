using System.Text.Json.Nodes;
using Astra.Gateway.Protocol.Chat;

namespace Astra.Gateway.Pipeline;

/// <summary>
/// Keeps GitHub Copilot's sealed Chat reasoning (<c>reasoning_opaque</c>) keyed by the account, model family and
/// tool-call id it arrived with, and restores it onto later turns' assistant messages when the client dropped it
/// (inspired by magpie's <c>copilot_opaque.go</c>, MIT).
/// <para>
/// Copilot's Gemini models return their thought signature in <c>reasoning_opaque</c> beside <c>tool_calls</c> and
/// silently drop the earlier reasoning (answering 200 with fewer prompt tokens and a broken prefix cache) when a
/// client replays the tool turn without <c>reasoning_opaque</c>. Copilot's Gemini 4 tiers share one family scope
/// (<c>family:gemini-4</c>) on the same account; every other model stays scoped to its exact id.
/// </para>
/// <para>State is bounded and in memory only: a restart loses the cache and costs one cold prefix at most.</para>
/// </summary>
public sealed class CopilotReasoningOpaqueCache(TimeProvider? timeProvider = null)
{
    /// <summary>How long an unused opaque entry survives.</summary>
    public static readonly TimeSpan EntryTtl = TimeSpan.FromHours(24);

    /// <summary>Upper bound of cached tool-call entries; least recently used entries are evicted first.</summary>
    public const int MaxEntries = 10_000;

    /// <summary>Largest opaque value kept (1 MiB of characters).</summary>
    public const int MaxOpaqueChars = 1 << 20;

    // Count alone would admit 10,000 one-megacharacter strings. Budget 16 MiB of UTF-16
    // text, counting the opaque shared by all tool calls in one response only once.
    internal const int MaxCachedChars = 8 * 1024 * 1024;

    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _lru = new();
    private long _cachedChars;

    private sealed class Payload(string value)
    {
        public string Value { get; } = value;
        public int References { get; set; }
    }

    private readonly record struct Entry(string Key, Payload Payload, DateTimeOffset LastUsed);

    /// <summary>Model scope key: all <c>gemini-4-*</c> tiers share one family on an account; every other model uses its exact id.</summary>
    public static string ModelScope(string model)
    {
        var normalized = model.Trim().ToLowerInvariant();
        if (normalized.StartsWith("copilot/", StringComparison.Ordinal))
            normalized = normalized["copilot/".Length..];
        return normalized.StartsWith("gemini-4-", StringComparison.Ordinal) ? "family:gemini-4" : normalized;
    }

    /// <summary>Records <paramref name="opaque"/> for each tool-call id returned in the same Copilot Chat answer.</summary>
    public void Record(string accountScope, string model, IReadOnlyList<string> toolCallIds, string opaque)
    {
        if (string.IsNullOrEmpty(accountScope) || string.IsNullOrEmpty(model)
            || string.IsNullOrEmpty(opaque) || opaque.Length > MaxOpaqueChars || toolCallIds.Count == 0)
            return;

        var scope = ModelScope(model);
        var payload = new Payload(opaque);
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            while (_lru.First is { } oldest && now - oldest.Value.LastUsed > EntryTtl) Remove(oldest);
            foreach (var callId in toolCallIds)
            {
                if (string.IsNullOrEmpty(callId)) continue;
                var key = CacheKey(accountScope, scope, callId);
                if (_entries.TryGetValue(key, out var existing)) Remove(existing);
                if (key.Length > MaxCachedChars - opaque.Length) continue;
                _entries[key] = _lru.AddLast(new Entry(key, payload, now));
                _cachedChars += key.Length;
                if (payload.References++ == 0) _cachedChars += opaque.Length;
                while (_entries.Count > MaxEntries || _cachedChars > MaxCachedChars) Remove(_lru.First!);
            }
        }
    }

    /// <summary>Looks up a cached opaque for <paramref name="toolCallId"/> on the same account and model scope.</summary>
    public string? TryGet(string accountScope, string model, string toolCallId)
    {
        if (string.IsNullOrEmpty(accountScope) || string.IsNullOrEmpty(model) || string.IsNullOrEmpty(toolCallId))
            return null;

        var key = CacheKey(accountScope, ModelScope(model), toolCallId);
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var node)) return null;
            var now = _clock.GetUtcNow();
            if (now - node.Value.LastUsed > EntryTtl)
            {
                Remove(node);
                return null;
            }
            node.Value = node.Value with { LastUsed = now };
            _lru.Remove(node);
            _lru.AddLast(node);
            return node.Value.Payload.Value;
        }
    }

    /// <summary>Whether <paramref name="body"/> has an assistant tool-call message missing <c>reasoning_opaque</c> that this cache can restore.</summary>
    public bool NeedsBackfill(JsonObject body, string accountScope, string model) =>
        Walk(body, accountScope, model, mutate: false);

    /// <summary>Restores cached <c>reasoning_opaque</c> onto assistant tool-call messages that lack one; true when any changed.</summary>
    public bool Backfill(JsonObject body, string accountScope, string model) =>
        Walk(body, accountScope, model, mutate: true);

    private bool Walk(JsonObject body, string accountScope, string model, bool mutate)
    {
        if (string.IsNullOrEmpty(accountScope) || string.IsNullOrEmpty(model))
            return false;
        if (body["messages"] is not JsonArray messages || messages.Count == 0)
            return false;

        var changed = false;
        foreach (var node in messages)
        {
            if (node is not JsonObject msg) continue;
            if (ChatCodec.StringOrNull(msg, "role") != "assistant") continue;
            if (ChatCodec.StringOrNull(msg, "reasoning_opaque") is { Length: > 0 }) continue;
            if (msg["tool_calls"] is not JsonArray calls || calls.Count == 0) continue;

            foreach (var callNode in calls)
            {
                if (callNode is not JsonObject call) continue;
                var id = ChatCodec.StringOrNull(call, "id");
                if (string.IsNullOrEmpty(id)) continue;
                if (TryGet(accountScope, model, id) is not { Length: > 0 } opaque) continue;
                if (!mutate) return true;
                msg["reasoning_opaque"] = opaque;
                changed = true;
                break;
            }
        }
        return changed;
    }

    private static string CacheKey(string accountScope, string modelScope, string toolCallId) =>
        accountScope + "\0" + modelScope + "\0" + toolCallId;

    private void Remove(LinkedListNode<Entry> node)
    {
        var entry = node.Value;
        _entries.Remove(entry.Key);
        _lru.Remove(node);
        _cachedChars -= entry.Key.Length;
        if (--entry.Payload.References == 0) _cachedChars -= entry.Payload.Value.Length;
    }
}
