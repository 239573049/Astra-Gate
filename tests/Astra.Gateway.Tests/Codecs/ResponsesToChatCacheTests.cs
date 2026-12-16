using System.Text.Json.Nodes;
using Astra.Gateway.Pipeline;
using Astra.Gateway.Protocol;
using Astra.Gateway.Protocol.Chat;
using Astra.Gateway.Protocol.Responses;

namespace Astra.Gateway.Tests.Codecs;

/// <summary>
/// A Responses request translated to Chat keeps developer items that come after the conversation started (Codex appends
/// one, e.g. <c>&lt;command_sessions&gt;</c>, whenever a background command starts or ends) where they stood. Hoisted into
/// the head system message, each one would change the start of every later request and defeat the upstream prompt cache.
/// </summary>
public class ResponsesToChatCacheTests
{
    private static readonly ChatCodec Chat = new();
    private static readonly ResponsesCodec Responses = new();

    private static UnifiedRequest Decode(string json) => Responses.DecodeRequest((JsonObject)JsonNode.Parse(json)!, new RequestDecodeContext());

    private static JsonArray ToChat(string json) =>
        Chat.EncodeRequest(Decode(json), new RequestEncodeContext { UpstreamModel = "m" })["messages"]!.AsArray();

    private static string Msg(string role, string text) =>
        $$"""{ "type": "message", "role": "{{role}}", "content": [{ "type": "input_text", "text": "{{text}}" }] }""";

    private static string Request(params string[] items) =>
        $$"""{ "model": "m", "instructions": "You are an agent.", "input": [{{string.Join(",", items)}}] }""";

    private static string[] Roles(JsonArray messages) => messages.Select(m => m!["role"]!.GetValue<string>()).ToArray();

    [Fact]
    public void Late_developer_item_stays_in_place_as_a_system_message()
    {
        var messages = ToChat(Request(
            Msg("developer", "Sandbox: workspace-write."),
            Msg("user", "Fix the bug."),
            Msg("assistant", "Looking."),
            Msg("developer", "running 71860"),
            Msg("user", "Go on.")));

        Assert.Equal(["system", "user", "assistant", "system", "user"], Roles(messages));
        Assert.Equal("You are an agent.\n\nSandbox: workspace-write.", messages[0]!["content"]!.GetValue<string>());
        Assert.Equal("running 71860", messages[3]!["content"]!.GetValue<string>());
    }

    [Fact]
    public void Appending_items_never_changes_the_earlier_messages()
    {
        string[] turn1 = [Msg("user", "Fix the bug."), Msg("assistant", "Looking."), Msg("developer", "running 71860")];
        string[] turn2 = [.. turn1, Msg("user", "Go on."), Msg("developer", "none"), Msg("user", "Done?")];

        var first = ToChat(Request(turn1));
        var later = ToChat(Request(turn2));

        Assert.Equal(["system", "user", "assistant", "system"], Roles(first));
        Assert.Equal(["system", "user", "assistant", "system", "user", "system", "user"], Roles(later));
        for (var i = 0; i < first.Count; i++)
            Assert.Equal(first[i]!.ToJsonString(), later[i]!.ToJsonString());
    }

    [Fact]
    public void Same_role_items_are_not_merged_across_a_late_developer_item()
    {
        var messages = ToChat(Request(Msg("user", "A"), Msg("developer", "note"), Msg("user", "B")));

        Assert.Equal(["system", "user", "system", "user"], Roles(messages));
        Assert.Equal("A", messages[1]!["content"]!.GetValue<string>());
        Assert.Equal("B", messages[3]!["content"]!.GetValue<string>());
    }

    [Fact]
    public void Late_developer_item_goes_after_tool_results()
    {
        var messages = ToChat(Request(
            Msg("user", "List files."),
            """{ "type": "function_call", "call_id": "c1", "name": "shell", "arguments": "{}" }""",
            Msg("developer", "running 71860"),
            """{ "type": "function_call_output", "call_id": "c1", "output": "ok" }""",
            Msg("user", "Next.")));

        Assert.Equal(["system", "user", "assistant", "tool", "system", "user"], Roles(messages));
    }

    [Fact]
    public void Derived_key_ignores_late_developer_items()
    {
        var first = PromptCacheKeys.Derive(Decode(Request(Msg("user", "Fix the bug."), Msg("developer", "running 1"))));
        var later = PromptCacheKeys.Derive(Decode(Request(Msg("user", "Fix the bug."), Msg("developer", "none"), Msg("user", "More."))));

        Assert.Equal(first, later);
    }
}
