using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Gateway.Tracing;

namespace Astra.Gateway.Tests;

public sealed class ContextEstimatorTests
{
    [Fact]
    public void Estimating_and_previewing_a_large_escaped_prompt_only_requires_bounded_scratch_space()
    {
        var prompt = string.Concat(Enumerable.Repeat(@"abc\n", 200_000));
        var body = JsonNode.Parse($$"""{"messages":[{"role":"user","content":"{{prompt}}"}]}""")!.AsObject();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var shares = ContextEstimator.Estimate(ApiProtocol.OpenAIChat, body);
        var cause = TraceKeys.CauseOf(ApiProtocol.OpenAIChat, body, withPrompt: true);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1, shares!.Latest);
        Assert.Equal(TraceKeys.MaxPromptChars + 1, cause!.Prompt!.Length);
        Assert.True(allocated < 512 * 1024, $"Allocated {allocated} bytes");
    }

    [Fact]
    public void Tool_weight_matches_default_json_escaping()
    {
        var body = JsonNode.Parse("""{"tools":[{"name":"工具","description":"\n<🙂>"}],"functions":[{"name":"a"}]}""")!.AsObject();
        var length = body["tools"]!.ToJsonString().Length + body["functions"]!.ToJsonString().Length;
        body["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = new string('a', length) });
        var shares = ContextEstimator.Estimate(ApiProtocol.OpenAIChat, body)!;
        Assert.Equal(0.5, shares.Tools);
        Assert.Equal(0.5, shares.Latest);
    }

    [Theory]
    [InlineData(ApiProtocol.OpenAIChat, "messages")]
    [InlineData(ApiProtocol.OpenAIResponses, "input")]
    public void Trailing_instructions_do_not_displace_the_latest_turn(ApiProtocol protocol, string field)
    {
        var body = JsonNode.Parse($$"""
            {"{{field}}":[{"role":"user","content":"\uD83D\uDE00"},
                          {"role":"assistant","content":"你好\n\\"},
                          {"role":"developer","content":"ab"}]}
            """)!.AsObject();
        var before = body.ToJsonString();
        var shares = ContextEstimator.Estimate(protocol, body)!;
        Assert.Equal(0.25, shares.System);
        Assert.Equal(0.25, shares.History);
        Assert.Equal(0.5, shares.Latest);
        Assert.Equal(before, body.ToJsonString());
    }

    [Fact]
    public void Anthropic_Body_Splits_Into_System_Tools_History_And_The_Latest_Turn()
    {
        var body = JsonNode.Parse("""
            {"system":"aaaaaaaaaa","tools":[{"name":"t","description":"dddd"}],
             "messages":[{"role":"user","content":"hhhhhhhhhh"},{"role":"assistant","content":"hhhhhhhhhh"},{"role":"user","content":"llllllllll"}]}
            """)!.AsObject();
        var shares = ContextEstimator.Estimate(ApiProtocol.Anthropic, body)!;
        Assert.Equal(1.0, shares.System + shares.Tools + shares.History + shares.Latest, 3);
        Assert.Equal(2 * shares.Latest, shares.History, 3);
        Assert.Equal(shares.Latest, shares.System, 3);
        Assert.True(shares.Tools > 0);
    }

    [Fact]
    public void Chat_System_And_Developer_Messages_Count_As_Instructions()
    {
        var body = JsonNode.Parse("""{"messages":[{"role":"system","content":"abcd"},{"role":"developer","content":"abcd"},{"role":"user","content":"abcd"}]}""")!.AsObject();
        var shares = ContextEstimator.Estimate(ApiProtocol.OpenAIChat, body)!;
        Assert.Equal(0.6667, shares.System, 3);
        Assert.Equal(0.3333, shares.Latest, 3);
        Assert.Equal(0, shares.History);
    }

    [Fact]
    public void Responses_And_Gemini_Bodies_Are_Read_Too()
    {
        var responses = JsonNode.Parse("""{"instructions":"abcd","input":[{"role":"user","content":[{"type":"input_text","text":"abcd"}]}]}""")!.AsObject();
        Assert.Equal(0.5, ContextEstimator.Estimate(ApiProtocol.OpenAIResponses, responses)!.System, 3);
        var gemini = JsonNode.Parse("""{"systemInstruction":{"parts":[{"text":"abcd"}]},"contents":[{"role":"user","parts":[{"text":"abcd"}]}]}""")!.AsObject();
        Assert.Equal(0.5, ContextEstimator.Estimate(ApiProtocol.Gemini, gemini)!.Latest, 3);
    }

    [Fact]
    public void Inline_Media_Weighs_A_Flat_Amount_And_An_Empty_Body_Has_No_Estimate()
    {
        var huge = new string('A', 5_000_000);
        var body = JsonNode.Parse("""{"messages":[{"role":"user","content":[{"type":"image","source":{"type":"base64","data":"@@"}}]}]}""".Replace("@@", huge))!.AsObject();
        Assert.Equal(1.0, ContextEstimator.Estimate(ApiProtocol.Anthropic, body)!.Latest, 3);
        Assert.Null(ContextEstimator.Estimate(ApiProtocol.Anthropic, new JsonObject()));
    }
}
