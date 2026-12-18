using System.Text.Json.Nodes;

namespace Astra.Gateway.Protocol.Chat;

/// <summary>
/// Places GitHub Copilot's message-level <c>copilot_cache_control: {"type":"ephemeral"}</c> breakpoints on a
/// Chat Completions body (at most <see cref="MaxBreakpoints"/> per request), following VS Code Copilot's
/// 4-breakpoint strategy (<c>extensions/copilot/src/extension/intents/node/cacheBreakpoints.ts</c>) with its
/// two replay-safety guards:
/// <list type="number">
/// <item>Existing markers count toward the 4-marker budget; a body already carrying 4 or more is left untouched.</item>
/// <item>Reverse scan: marks the current user message, the last tool message of each trailing tool batch below it,
/// and assistant messages without non-empty <c>tool_calls</c> — updating the current-user boundary regardless of
/// whether that user message already carried a marker so replays stay idempotent.</item>
/// <item>Forward prefix fill: spends any remaining budget on leading <c>system</c> / <c>developer</c> / <c>user</c>
/// messages, stopping at the first message of another role.</item>
/// </list>
/// Only messages with non-empty string or array <c>content</c> are eligible.
/// </summary>
public static class CopilotChatCacheControl
{
    public const int MaxBreakpoints = 4;

    /// <summary>Whether <paramref name="body"/> has at least one eligible message that would receive a marker.</summary>
    public static bool NeedsMarkers(JsonObject body) => Walk(body, mutate: false);

    /// <summary>Adds missing <c>copilot_cache_control</c> markers in place; true when any message changed.</summary>
    public static bool Apply(JsonObject body) => Walk(body, mutate: true);

    private static bool Walk(JsonObject body, bool mutate)
    {
        if (body["messages"] is not JsonArray messages || messages.Count == 0)
            return false;

        var remaining = MaxBreakpoints;
        foreach (var node in messages)
        {
            if (node is JsonObject msg && HasMarker(msg))
                remaining--;
        }
        if (remaining <= 0)
            return false;

        var changed = false;
        var isBelowCurrentUser = true;
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (messages[i] is not JsonObject msg) continue;
            var role = ChatCodec.StringOrNull(msg, "role");
            var isCurrentUser = isBelowCurrentUser && role == "user";
            var isLastToolResult = isBelowCurrentUser
                                   && role == "tool"
                                   && (i + 1 >= messages.Count || RoleOf(messages[i + 1]) != "tool");
            // Update the boundary before checking HasMarker so a replayed user turn with an existing marker
            // does not keep earlier history inside the "below current user" window.
            if (role == "user")
                isBelowCurrentUser = false;

            var isAssistantWithoutTools = role == "assistant" && msg["tool_calls"] is not JsonArray { Count: > 0 };
            if ((isCurrentUser || isLastToolResult || isAssistantWithoutTools) && !HasMarker(msg) && IsEligible(msg))
            {
                if (!mutate) return true;
                msg["copilot_cache_control"] = new JsonObject { ["type"] = "ephemeral" };
                changed = true;
                if (--remaining == 0) return true;
            }
        }

        for (var i = 0; i < messages.Count; i++)
        {
            if (messages[i] is not JsonObject msg) continue;
            var role = ChatCodec.StringOrNull(msg, "role");
            if (role is not ("system" or "developer" or "user"))
                break;
            if (HasMarker(msg) || !IsEligible(msg))
                continue;
            if (!mutate) return true;
            msg["copilot_cache_control"] = new JsonObject { ["type"] = "ephemeral" };
            changed = true;
            if (--remaining == 0) return true;
        }

        return changed;
    }

    private static bool HasMarker(JsonObject msg) =>
        msg.TryGetPropertyValue("copilot_cache_control", out var marker) && marker is not null;

    private static bool IsEligible(JsonObject msg) => msg["content"] switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonArray { Count: > 0 } => true,
        _ => false,
    };

    private static string? RoleOf(JsonNode? node) =>
        node is JsonObject o ? ChatCodec.StringOrNull(o, "role") : null;
}
