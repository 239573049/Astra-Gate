using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Gateway.Pipeline;
using Microsoft.AspNetCore.Http;

namespace Astra.Gateway.Tests;

public class StickyKeysTests
{
    private const string Session = "11111111-2222-3333-4444-555555555555";

    private static IHeaderDictionary Headers(params (string Name, string Value)[] headers)
    {
        var ctx = new DefaultHttpContext();
        foreach (var (name, value) in headers) ctx.Request.Headers[name] = value;
        return ctx.Request.Headers;
    }

    private static JsonObject Body(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Fingerprint_uses_the_same_bytes_for_escaped_and_in_memory_text()
    {
        var escaped = Body("""{"system":"\u4e2d\u6587\n\uD83D\uDE00\\u1234"}""");
        var direct = new JsonObject { ["system"] = "中文\n😀\\u1234" };
        var expected = StickyKeys.Of(ApiProtocol.Anthropic, direct, Headers());
        Assert.NotNull(expected);
        Assert.Equal(expected, StickyKeys.Of(ApiProtocol.Anthropic, escaped, Headers()));
    }

    [Theory]
    [InlineData(ApiProtocol.OpenAIChat)]
    [InlineData(ApiProtocol.OpenAIResponses)]
    public void Prompt_Cache_Key_Is_The_Key_For_OpenAI_Protocols(ApiProtocol protocol)
    {
        var key = StickyKeys.Of(protocol, Body("""{"model":"gpt-5","prompt_cache_key":"conv-42","input":"hi"}"""), Headers());
        Assert.Equal("pck:conv-42", key);
        Assert.Null(StickyKeys.Of(protocol, Body("""{"model":"gpt-5","input":"hi"}"""), Headers()));
        Assert.Null(StickyKeys.Of(protocol, Body("""{"model":"gpt-5","prompt_cache_key":"","input":"hi"}"""), Headers()));
        Assert.Null(StickyKeys.Of(protocol, Body("""{"model":"gpt-5","prompt_cache_key":7}"""), Headers()));
    }

    [Fact]
    public void Missing_Or_Empty_Bodies_Have_No_Key()
    {
        Assert.Null(StickyKeys.Of(ApiProtocol.Gemini, Body("""{"prompt_cache_key":"k"}"""), Headers()));
        Assert.Null(StickyKeys.Of(ApiProtocol.Gemini, Body("""{"contents":[{"role":"model","parts":[{"text":"hi"}]}]}"""), Headers()));
        Assert.Null(StickyKeys.Of(ApiProtocol.OpenAIChat, null, Headers()));
    }

    [Fact]
    public void Gemini_Fingerprints_System_Instruction_And_First_User_Turn()
    {
        string? Key(string json) => StickyKeys.Of(ApiProtocol.Gemini, Body(json), Headers());

        var turn1 = Key("""
            {"systemInstruction":{"parts":[{"text":"You are a coding assistant."}]},"contents":[
              {"role":"user","parts":[{"text":"Fix the bug."}]}]}
            """);
        var turn2 = Key("""
            {"system_instruction":{"parts":[{"text":"You are a coding assistant."}]},"contents":[
              {"parts":[{"text":"Fix the bug."}]},
              {"role":"model","parts":[{"text":"Checking.","thought":true},{"text":"On it."}]},
              {"role":"user","parts":[{"text":"Now run tests."}]}]}
            """);
        var otherUser = Key("""
            {"systemInstruction":{"parts":[{"text":"You are a coding assistant."}]},"contents":[
              {"role":"user","parts":[{"text":"Write docs."}]}]}
            """);
        var otherSystem = Key("""
            {"systemInstruction":{"parts":[{"text":"Be terse."}]},"contents":[
              {"role":"user","parts":[{"text":"Fix the bug."}]}]}
            """);

        Assert.NotNull(turn1);
        Assert.StartsWith("fp:", turn1);
        Assert.Equal(turn1, turn2);
        Assert.NotEqual(turn1, otherUser);
        Assert.NotEqual(turn1, otherSystem);
    }

    [Fact]
    public void Anthropic_Prefers_The_Claude_Code_Session_Header()
    {
        var body = Body($$"""{"metadata":{"user_id":"user_{{new string('a', 64)}}_account__session_{{Session}}"},"messages":[{"role":"user","content":"hi"}]}""");
        Assert.Equal("cc:from-header", StickyKeys.Of(ApiProtocol.Anthropic, body, Headers(("x-claude-code-session-id", " from-header "))));
    }

    [Fact]
    public void Anthropic_Reads_The_Session_From_Both_User_Id_Formats()
    {
        var legacy = Body($$"""{"metadata":{"user_id":"user_{{new string('a', 64)}}_account_{{Session}}_session_{{Session}}"},"messages":[]}""");
        Assert.Equal("cc:" + Session, StickyKeys.Of(ApiProtocol.Anthropic, legacy, Headers()));

        var userId = new JsonObject { ["device_id"] = new string('b', 64), ["account_uuid"] = "", ["session_id"] = "sess-json" }.ToJsonString();
        var modern = new JsonObject { ["metadata"] = new JsonObject { ["user_id"] = userId }, ["messages"] = new JsonArray() };
        Assert.Equal("cc:sess-json", StickyKeys.Of(ApiProtocol.Anthropic, modern, Headers()));
    }

    [Fact]
    public void Anthropic_Falls_Back_To_A_Fingerprint_Of_System_And_First_User_Message()
    {
        string? Key(string json) => StickyKeys.Of(ApiProtocol.Anthropic, Body(json), Headers());

        var a = Key("""{"system":"be brief","messages":[{"role":"user","content":"hello"},{"role":"assistant","content":"hi"},{"role":"user","content":"more"}]}""");
        Assert.StartsWith("fp:", a);
        // Later turns of the same conversation keep the key; so do string vs block forms of the same text.
        Assert.Equal(a, Key("""{"system":[{"type":"text","text":"be brief"}],"messages":[{"role":"user","content":[{"type":"text","text":"hello"},{"type":"image","source":{}}]}]}"""));
        // A different conversation does not.
        Assert.NotEqual(a, Key("""{"system":"be brief","messages":[{"role":"user","content":"goodbye"}]}"""));
        Assert.NotEqual(a, Key("""{"system":"be verbose","messages":[{"role":"user","content":"hello"}]}"""));
        // Nothing to fingerprint.
        Assert.Null(Key("""{"messages":[{"role":"assistant","content":"hi"}]}"""));
        Assert.Null(Key("""{"model":"x"}"""));
    }

    [Fact]
    public void Explicit_Session_Headers_Override_Or_Supplement_Protocol_Keys()
    {
        var geminiBody = Body("""{"systemInstruction":{"parts":[{"text":"sys"}]},"contents":[{"role":"user","parts":[{"text":"hi"}]}]}""");
        Assert.Equal("sid:batch-a", StickyKeys.Of(ApiProtocol.Gemini, geminiBody, Headers(("x-astra-session-id", " batch-a "))));
        Assert.Equal("sid:batch-b", StickyKeys.Of(ApiProtocol.Gemini, geminiBody, Headers(("x-session-id", "batch-b"))));
        Assert.Equal("sid:batch-c", StickyKeys.Of(ApiProtocol.Gemini, geminiBody, Headers(("session-id", "batch-c"))));
        // x-astra-session-id takes precedence over x-session-id and protocol-native keys.
        var chatBody = Body("""{"model":"gpt-5","prompt_cache_key":"pck-1","messages":[{"role":"user","content":"hi"}]}""");
        Assert.Equal("sid:explicit", StickyKeys.Of(ApiProtocol.OpenAIChat, chatBody, Headers(("x-astra-session-id", "explicit"), ("x-session-id", "fallback"))));
        Assert.Equal("pck:pck-1", StickyKeys.Of(ApiProtocol.OpenAIChat, chatBody, Headers(("x-session-id", "fallback"))));
        var noPckChat = Body("""{"model":"gpt-5","messages":[{"role":"user","content":"hi"}]}""");
        Assert.Equal("sid:fallback", StickyKeys.Of(ApiProtocol.OpenAIChat, noPckChat, Headers(("x-session-id", "fallback"))));
        Assert.Equal("sid:resp-1", StickyKeys.Of(ApiProtocol.OpenAIResponses, Body("""{"model":"gpt-5","input":"hi"}"""), Headers(("session-id", "resp-1"))));
    }

    [Fact]
    public void OpenAI_Chat_Falls_Back_To_Conversation_Fingerprint_Without_Prompt_Cache_Key()
    {
        string? Key(string json) => StickyKeys.Of(ApiProtocol.OpenAIChat, Body(json), Headers());

        var turn1 = Key("""{"model":"gemini-4-neon","messages":[{"role":"system","content":"be brief"},{"role":"user","content":"hello"}]}""");
        var turn2 = Key("""{"model":"gemini-4-neon","messages":[{"role":"developer","content":[{"type":"text","text":"be brief"}]},{"role":"user","content":[{"type":"text","text":"hello"}]},{"role":"assistant","content":"hi"},{"role":"user","content":"next"}]}""");
        var other = Key("""{"model":"gemini-4-neon","messages":[{"role":"system","content":"be brief"},{"role":"user","content":"different"}]}""");

        Assert.NotNull(turn1);
        Assert.StartsWith("fp:", turn1);
        Assert.Equal(turn1, turn2);
        Assert.NotEqual(turn1, other);
        Assert.Null(Key("""{"model":"gemini-4-neon","messages":[{"role":"assistant","content":"hi"}]}"""));
    }

    [Fact]
    public void Overlong_Keys_Are_Hashed_To_A_Bounded_Size()
    {
        var key = StickyKeys.Of(ApiProtocol.OpenAIResponses, Body($$"""{"prompt_cache_key":"{{new string('k', 5000)}}"}"""), Headers());
        Assert.StartsWith("h:", key);
        Assert.True(key!.Length <= StickyKeys.MaxKeyLength);
        Assert.Equal(key, StickyKeys.Of(ApiProtocol.OpenAIResponses, Body($$"""{"prompt_cache_key":"{{new string('k', 5000)}}"}"""), Headers()));
    }
}
