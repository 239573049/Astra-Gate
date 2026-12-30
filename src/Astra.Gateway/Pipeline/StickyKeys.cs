using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Astra.Core;
using Astra.Gateway.Protocol;
using Microsoft.AspNetCore.Http;

namespace Astra.Gateway.Pipeline;

/// <summary>
/// The conversation identity a request carries, used to keep one conversation on one subscription account
/// (<see cref="AccountScheduler"/>, switch mode <see cref="SwitchModes.Balanced"/>): upstream prompt caches live per
/// account, so a conversation that hops accounts loses its cache.
/// <list type="bullet">
/// <item>Explicit session headers: <c>x-astra-session-id</c> (highest precedence on every protocol), and
/// <c>x-session-id</c> / <c>session-id</c> (when no protocol-native session key is present).</item>
/// <item>OpenAI Chat / Responses: the body's <c>prompt_cache_key</c>, else <c>x-session-id</c> / <c>session-id</c>,
/// else (for OpenAI Chat) a fingerprint of leading <c>system</c>/<c>developer</c> messages plus the first user message.</item>
/// <item>Anthropic: Claude Code's session id (header <c>x-claude-code-session-id</c>, else the <c>session_id</c> inside
/// <c>metadata.user_id</c>), else <c>x-session-id</c> / <c>session-id</c>, else a fingerprint of the system prompt plus
/// the first user message.</item>
/// <item>Gemini: <c>x-astra-session-id</c> / <c>x-session-id</c> / <c>session-id</c>, else a fingerprint of
/// <c>systemInstruction</c> plus the first user turn's text parts, so multi-account providers (e.g. GitHub Copilot)
/// keep one Gemini conversation or explicit batch on one account instead of hopping accounts and losing the
/// account-scoped upstream prompt cache.</item>
/// </list>
/// Nothing is written to the request.
/// </summary>
public static partial class StickyKeys
{
    /// <summary>Keys longer than this are hashed so the binding table stays small.</summary>
    public const int MaxKeyLength = 256;

    [GeneratedRegex(@"_session_([a-fA-F0-9-]{36})$")]
    private static partial Regex LegacySessionPattern();

    /// <summary>The sticky key of a request, or null when it carries no usable conversation identity.</summary>
    public static string? Of(ApiProtocol inbound, JsonObject? body, IHeaderDictionary headers)
    {
        if (body is null) return null;
        if (Header(headers, "x-astra-session-id") is { } astraSession)
            return Bound("sid:" + astraSession);
        switch (inbound)
        {
            case ApiProtocol.OpenAIChat:
                if (Str(body, "prompt_cache_key") is { Length: > 0 } chatCacheKey)
                    return Bound("pck:" + chatCacheKey);
                if (SessionHeader(headers) is { } chatSession)
                    return Bound("sid:" + chatSession);
                return ChatFingerprint(body);
            case ApiProtocol.OpenAIResponses:
                if (Str(body, "prompt_cache_key") is { Length: > 0 } respCacheKey)
                    return Bound("pck:" + respCacheKey);
                return SessionHeader(headers) is { } respSession ? Bound("sid:" + respSession) : null;
            case ApiProtocol.Anthropic:
                if (Header(headers, "x-claude-code-session-id") is { } claudeHeader)
                    return Bound("cc:" + claudeHeader);
                if (body["metadata"] is JsonObject meta && Str(meta, "user_id") is { } userId
                    && SessionIdOf(userId) is { Length: > 0 } session)
                    return Bound("cc:" + session);
                if (SessionHeader(headers) is { } anthSession)
                    return Bound("sid:" + anthSession);
                return Fingerprint(body);
            case ApiProtocol.Gemini:
                if (SessionHeader(headers) is { } geminiSession)
                    return Bound("sid:" + geminiSession);
                return GeminiFingerprint(body);
            default:
                return SessionHeader(headers) is { } genericSession ? Bound("sid:" + genericSession) : null;
        }
    }

    private static string? SessionHeader(IHeaderDictionary headers) =>
        Header(headers, "x-session-id") ?? Header(headers, "session-id");

    private static string? Header(IHeaderDictionary headers, string name) =>
        headers[name].ToString().Trim() is { Length: > 0 } value ? value : null;

    /// <summary>The session id inside Claude Code's <c>metadata.user_id</c> (legacy string or CLI ≥ 2.1.78 JSON).</summary>
    public static string? SessionIdOf(string userId)
    {
        userId = userId.Trim();
        if (userId.Length == 0) return null;
        if (userId[0] == '{')
        {
            try
            {
                return JsonNode.Parse(userId) is JsonObject o ? Str(o, "session_id") : null;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }
        var match = LegacySessionPattern().Match(userId);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>OpenAI Chat fallback fingerprint: leading <c>system</c>/<c>developer</c> messages + first user message. Null when both are empty.</summary>
    private static string? ChatFingerprint(JsonObject body)
    {
        if (body["messages"] is not JsonArray messages || messages.Count == 0) return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long length = 0;
        var inLeadingSystem = true;
        var separatorWritten = false;
        foreach (var message in messages)
        {
            if (message is not JsonObject m) continue;
            var role = Str(m, "role");
            if (inLeadingSystem && role is "system" or "developer")
            {
                length += AppendText(hash, m["content"]);
                continue;
            }
            inLeadingSystem = false;
            if (!separatorWritten)
            {
                hash.AppendData("\n\0\n"u8);
                separatorWritten = true;
            }
            if (role == "user")
            {
                var turnLength = AppendText(hash, m["content"]);
                if (turnLength > 0)
                {
                    length += turnLength;
                    break;
                }
            }
        }
        if (length == 0) return null;
        Span<byte> digest = stackalloc byte[32];
        hash.GetHashAndReset(digest);
        return "fp:" + Convert.ToHexString(digest[..16]).ToLowerInvariant();
    }

    /// <summary>Last resort for clients without a session id: system prompt + first user message. Null when both are empty.</summary>
    private static string? Fingerprint(JsonObject body)
    {
        // sha256(utf8(system + "\n\0\n" + first)), fed piece by piece: a long system prompt is hashed where it
        // lies (the request's own bytes when unescaped) instead of being concatenated and re-encoded first.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = AppendText(hash, body["system"]);
        hash.AppendData("\n\0\n"u8);
        if (body["messages"] is JsonArray messages)
            foreach (var message in messages)
                if (message is JsonObject m && Str(m, "role") == "user")
                {
                    length += AppendText(hash, m["content"]);
                    break;
                }
        if (length == 0) return null;
        Span<byte> digest = stackalloc byte[32];
        hash.GetHashAndReset(digest);
        return "fp:" + Convert.ToHexString(digest[..16]).ToLowerInvariant();
    }

    /// <summary>Gemini conversation fingerprint: <c>systemInstruction</c> + first user turn's text parts. Null when both are empty.</summary>
    private static string? GeminiFingerprint(JsonObject body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = AppendGeminiContent(hash, body["systemInstruction"] ?? body["system_instruction"]);
        hash.AppendData("\n\0\n"u8);
        if (body["contents"] is JsonArray contents)
            foreach (var content in contents)
                if (content is JsonObject c && IsGeminiUserRole(Str(c, "role")))
                {
                    var turnLength = AppendGeminiContent(hash, c["parts"]);
                    if (turnLength > 0)
                    {
                        length += turnLength;
                        break;
                    }
                }
        if (length == 0) return null;
        Span<byte> digest = stackalloc byte[32];
        hash.GetHashAndReset(digest);
        return "fp:" + Convert.ToHexString(digest[..16]).ToLowerInvariant();
    }

    private static bool IsGeminiUserRole(string? role) =>
        role is null || (!role.Equals("model", StringComparison.OrdinalIgnoreCase)
                         && !role.Equals("assistant", StringComparison.OrdinalIgnoreCase));

    private static long AppendGeminiContent(IncrementalHash hash, JsonNode? node) => node switch
    {
        JsonValue v => AppendString(hash, v),
        JsonObject o when o["parts"] is JsonArray parts => AppendGeminiParts(hash, parts),
        JsonObject o when o["text"] is JsonValue t => AppendString(hash, t),
        JsonArray parts => AppendGeminiParts(hash, parts),
        _ => 0,
    };

    private static long AppendGeminiParts(IncrementalHash hash, JsonArray parts)
    {
        long length = 0;
        foreach (var part in parts)
        {
            if (part is not JsonObject o) continue;
            if (o["thought"] is JsonValue th && th.TryGetValue<bool>(out var isThought) && isThought) continue;
            if (o["text"] is JsonValue t) length += AppendString(hash, t);
        }
        return length;
    }

    /// <summary>Hashes the plain text of a string or an array of content blocks (text blocks only); its length.</summary>
    private static long AppendText(IncrementalHash hash, JsonNode? node)
    {
        switch (node)
        {
            case JsonValue v:
                return AppendString(hash, v);
            case JsonArray blocks:
                long length = 0;
                foreach (var block in blocks)
                    if (block is JsonObject o && o["text"] is JsonValue t)
                        length += AppendString(hash, t);
                return length;
            default:
                return 0;
        }
    }

    private static long AppendString(IncrementalHash hash, JsonValue value)
    {
        if (value.TryGetValue<JsonElement>(out var element))
        {
            if (element.ValueKind != JsonValueKind.String) return 0;
            var quoted = JsonMarshal.GetRawUtf8Value(element);
            var raw = quoted[1..^1];
            if (raw.IndexOf((byte)'\\') < 0)
            {
                hash.AppendData(raw);
                return raw.Length;
            }
            var length = 0;
            foreach (var chunk in new JsonStringChunks(raw))
            {
                hash.AppendData(chunk);
                length += chunk.Length;
            }
            return length;
        }
        if (!value.TryGetValue<string>(out var text)) return 0;
        var buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetByteCount(text));
        try
        {
            var count = Encoding.UTF8.GetBytes(text, buffer);
            hash.AppendData(buffer, 0, count);
            return count;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string Bound(string key) =>
        key.Length <= MaxKeyLength
            ? key
            : "h:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    private static string? Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
