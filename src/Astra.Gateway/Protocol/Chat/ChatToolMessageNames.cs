using System.Text.Json.Nodes;

namespace Astra.Gateway.Protocol.Chat;

/// <summary>
/// GitHub Copilot's Gemini models (and other Gemini-backed OpenAI-compatible upstreams) refuse a
/// <c>role: "tool"</c> message without <c>name</c> (<c>400 "Tool name is required for Gemini requests"</c>),
/// while standard OpenAI Chat clients and front-end relays often omit it because OpenAI matches tool
/// results by <c>tool_call_id</c> alone. On the Chat pass-through path, fills any missing or empty
/// <c>name</c> from the matching earlier <c>assistant.tool_calls</c> entry; bodies that already carry
/// tool names (or have no recoverable tool results) are left untouched.
/// </summary>
public static class ChatToolMessageNames
{
    /// <summary>Whether <paramref name="body"/> has a <c>role: "tool"</c> message missing a non-empty <c>name</c> that can be recovered from an earlier <c>tool_calls</c> entry.</summary>
    public static bool NeedsToolNames(JsonObject body) => Walk(body, mutate: false);

    /// <summary>Fills missing or empty <c>name</c> on <c>role: "tool"</c> messages from earlier <c>tool_calls</c> in place; true when any changed.</summary>
    public static bool FillToolNames(JsonObject body) => Walk(body, mutate: true);

    private static bool Walk(JsonObject body, bool mutate)
    {
        if (body["messages"] is not JsonArray messages || messages.Count == 0)
            return false;
        Dictionary<string, string>? callNames = null;
        var changed = false;
        foreach (var node in messages)
        {
            if (node is not JsonObject msg) continue;
            var role = ChatCodec.StringOrNull(msg, "role");
            if (role == "assistant" && msg["tool_calls"] is JsonArray calls)
            {
                foreach (var callNode in calls)
                {
                    if (callNode is not JsonObject call) continue;
                    var id = ChatCodec.StringOrNull(call, "id");
                    var name = call["function"] is JsonObject fn ? ChatCodec.StringOrNull(fn, "name") : null;
                    if (id is { Length: > 0 } && name is { Length: > 0 })
                        (callNames ??= new Dictionary<string, string>(StringComparer.Ordinal))[id] = name;
                }
            }
            else if (role == "tool" && callNames is not null)
            {
                if (ChatCodec.StringOrNull(msg, "name") is { Length: > 0 }) continue;
                var callId = ChatCodec.StringOrNull(msg, "tool_call_id");
                if (callId is { Length: > 0 } && callNames.TryGetValue(callId, out var recovered))
                {
                    if (!mutate) return true;
                    msg["name"] = recovered;
                    changed = true;
                }
            }
        }
        return changed;
    }
}
