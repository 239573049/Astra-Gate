using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Gateway.Protocol;
using Astra.Gateway.Protocol.Anthropic;
using Astra.Gateway.Protocol.Chat;
using Astra.Gateway.Protocol.Gemini;
using Astra.Gateway.Protocol.Responses;

namespace Astra.Gateway.Tests.Codecs;

/// <summary>
/// A provider-pool failover (issue #2) encodes the same decoded request once per member: encoding must leave the IR as
/// it was, so the second encode equals the first.
/// </summary>
public class EncodeTwiceTests
{
    private const string ChatBody = """
        {
          "model": "gpt-x",
          "max_tokens": 300,
          "messages": [
            { "role": "system", "content": "Be terse." },
            { "role": "user", "content": [ { "type": "text", "text": "Look:" }, { "type": "image_url", "image_url": { "url": "data:image/png;base64,aGVsbG8=" } } ] },
            { "role": "assistant", "content": null, "tool_calls": [ { "id": "call_1", "type": "function", "function": { "name": "read", "arguments": "{\"path\":\"a\"}" } } ] },
            { "role": "tool", "tool_call_id": "call_1", "content": "file a" },
            { "role": "user", "content": "And now?" }
          ],
          "tools": [ { "type": "function", "function": { "name": "read", "parameters": { "type": "object", "properties": { "path": { "type": "string" } } } } } ]
        }
        """;

    public static TheoryData<string> Upstreams => ["anthropic", "chat", "responses", "gemini"];

    [Theory]
    [MemberData(nameof(Upstreams))]
    public void Borrowed_history_matches_owned_text_across_encoders_and_retries(string upstream)
    {
        var fixtures = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "large-text-requests.json"));
        var text = new string('x', 20_000) + "中😀\n\"\\\u0001\u2028";
        using var doc = JsonDocument.Parse(fixtures.Replace("\"$history\"", JsonValue.Create(text)!.ToJsonString(), StringComparison.Ordinal));
        var dest = Codec(upstream);
        foreach (var input in doc.RootElement.EnumerateObject())
        {
            var source = Codec(input.Name);
            var body = JsonObject.Create(input.Value)!;
            var owned = source.DecodeRequest(body, new RequestDecodeContext { PathModel = "gpt-x" });
            var borrowed = source.DecodeRequest(body, new RequestDecodeContext { PathModel = "gpt-x", BorrowText = true });
            var context = new RequestEncodeContext { UpstreamModel = "up-model" };
            var expected = dest.EncodeRequest(owned, context).ToJsonString(GatewayJson.Options);
            Assert.Contains("xxxx", expected);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var encoded = new ArrayBufferWriter<byte>();
                GatewayJson.WriteTo(dest.EncodeRequest(borrowed, context), encoded);
                Assert.Equal(expected, Encoding.UTF8.GetString(encoded.WrittenSpan));
            }
            var first = Assert.IsType<TextPart>(borrowed.Messages[0].Parts[0]);
            Assert.Equal(new TextPart(text), first);
            Assert.Equal(new TextPart(text).GetHashCode(), first.GetHashCode());
            Assert.Equal("changed", (first with { Text = "changed" }).Text);
        }
    }

    [Fact]
    public void Ordinary_decode_outlives_the_input_document()
    {
        var text = new string('x', 100_000);
        UnifiedRequest request;
        using (var doc = JsonDocument.Parse($$"""{"model":"chat-only","input":"{{text}}"}"""))
            request = new ResponsesCodec().DecodeRequest(JsonObject.Create(doc.RootElement)!, new RequestDecodeContext());
        Assert.Equal(text, Assert.IsType<TextPart>(request.Messages[0].Parts[0]).Text);
    }

    [Fact]
    public void Large_text_translates_without_a_utf16_copy_or_a_worst_case_output_buffer()
    {
        var text = new string('x', 1 << 20);
        using var doc = JsonDocument.Parse($$"""{"model":"chat-only","input":[{"role":"assistant","content":"{{text}}"}]}""");
        var body = JsonObject.Create(doc.RootElement)!;
        var output = new ArrayBufferWriter<byte>(text.Length + 4096);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var request = new ResponsesCodec().DecodeRequest(body, new RequestDecodeContext { BorrowText = true });
        var encoded = new ChatCodec().EncodeRequest(request, new RequestEncodeContext { UpstreamModel = "gpt-x" });
        GatewayJson.WriteTo(encoded, output);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(bytes < 512 * 1024, $"Allocated {bytes} bytes");
        Assert.Equal(text, JsonNode.Parse(output.WrittenSpan)!["messages"]![0]!["content"]!.GetValue<string>());
    }

    private static IProtocolCodec Codec(string protocol) => protocol switch
    {
        "anthropic" => new AnthropicCodec(),
        "chat" => new ChatCodec(),
        "responses" => new ResponsesCodec(),
        "gemini" => new GeminiCodec(),
        _ => throw new ArgumentOutOfRangeException(nameof(protocol)),
    };

    [Theory]
    [MemberData(nameof(Upstreams))]
    public void Encoding_The_Same_Request_Twice_Gives_The_Same_Body(string upstream)
    {
        var codec = Codec(upstream);
        var ir = new ChatCodec().DecodeRequest((JsonObject)JsonNode.Parse(ChatBody)!, new RequestDecodeContext());
        var context = new RequestEncodeContext { UpstreamModel = "up-model" };
        var first = codec.EncodeRequest(ir, context).ToJsonString();
        var warnings = ir.Warnings.Count;
        var second = codec.EncodeRequest(ir, context).ToJsonString();
        Assert.Equal(first, second);
        // Only the warnings list grows (the pipeline trims it back between attempts).
        Assert.True(ir.Warnings.Count >= warnings);
    }
}
