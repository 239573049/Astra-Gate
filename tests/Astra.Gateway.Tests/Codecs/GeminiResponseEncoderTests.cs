using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Billing;
using Astra.Gateway.Protocol;
using Astra.Gateway.Protocol.Chat;
using Astra.Gateway.Protocol.Gemini;

namespace Astra.Gateway.Tests.Codecs;

public class GeminiResponseEncoderTests
{
    private static readonly ResponseEncodeContext Ctx = new() { Stream = true, Model = "gemini-2.5-flash", ResponseId = "rid-1" };

    // Parsed from JSON text (like the wire) — UsageNormalizer reads number nodes, not typed ints.
    private static readonly JsonObject GeminiUsageRaw = (JsonObject)JsonNode.Parse(
        """{"promptTokenCount":120,"cachedContentTokenCount":40,"candidatesTokenCount":26,"thoughtsTokenCount":11,"totalTokenCount":157}""")!;

    private static (List<SseEvent> Frames, JsonObject Json) Run(params UnifiedStreamEvent[] events)
    {
        var encoder = new GeminiResponseEncoder(Ctx);
        var frames = new List<SseEvent>();
        foreach (var e in events) frames.AddRange(encoder.OnEvent(e));
        return (frames, encoder.BuildJson());
    }

    private static JsonObject Chunk(SseEvent frame) => (JsonObject)JsonNode.Parse(frame.Data)!;

    private static JsonArray Parts(SseEvent frame) => (JsonArray)((JsonObject)((JsonArray)Chunk(frame)["candidates"]!)[0]!)["content"]!["parts"]!;

    private static string Serialize(JsonNode? node) => node!.ToJsonString(GatewayJson.Options);

    [Fact]
    public void Signature_Is_Attached_To_The_Next_Emitted_Part()
    {
        var (frames, json) = Run(
            new MessageStartEvent("resp-1", "m"),
            new BlockStartEvent(0, BlockKind.Reasoning),
            new ReasoningDeltaEvent(0, null, "sig-1", Origin: ApiProtocol.Gemini),
            new ReasoningDeltaEvent(0, "Checking.", Origin: ApiProtocol.Gemini),
            new BlockStopEvent(0),
            new BlockStartEvent(1, BlockKind.Text),
            new TextDeltaEvent(1, "Hello"),
            new BlockStopEvent(1),
            new MessageStopEvent(FinishReason.Stop, "STOP"));

        Assert.Equal(3, frames.Count); // reasoning chunk, text chunk, final chunk — MessageStart emits nothing

        var thoughtPart = Parts(frames[0])[0]!;
        Assert.Equal("Checking.", thoughtPart["text"]!.GetValue<string>());
        Assert.True(thoughtPart["thought"]!.GetValue<bool>());
        Assert.Equal("sig-1", thoughtPart["thoughtSignature"]!.GetValue<string>());

        Assert.Equal("Hello", Parts(frames[1])[0]!["text"]!.GetValue<string>());

        // Final chunk: finishReason, modelVersion, responseId; no usage was reported.
        var final = Chunk(frames[2]);
        var candidate = (JsonObject)((JsonArray)final["candidates"]!)[0]!;
        Assert.Equal("STOP", candidate["finishReason"]!.GetValue<string>());
        Assert.Equal(0, candidate["index"]!.GetValue<int>());
        Assert.Equal("gemini-2.5-flash", final["modelVersion"]!.GetValue<string>());
        Assert.Equal("rid-1", final["responseId"]!.GetValue<string>());
        Assert.False(final.ContainsKey("usageMetadata"));

        // Aggregated body keeps both parts (the signed thought part is not merged into plain text).
        var parts = (JsonArray)((JsonArray)json["candidates"]!)[0]!["content"]!["parts"]!;
        Assert.Equal(2, parts.Count);
        Assert.Equal(3, ((JsonObject)parts[0]!).Count);
    }

    [Fact]
    public void Signature_With_Nothing_After_Is_Flushed_At_Block_Stop()
    {
        var (frames, json) = Run(
            new BlockStartEvent(0, BlockKind.Reasoning),
            new ReasoningDeltaEvent(0, "Hmm.", Origin: ApiProtocol.Gemini),
            new ReasoningDeltaEvent(0, null, "sig-2", Origin: ApiProtocol.Gemini),
            new BlockStopEvent(0),
            new MessageStopEvent(FinishReason.Stop, "STOP"));

        Assert.Equal(3, frames.Count); // "Hmm." chunk, flushed signature chunk, final chunk
        var flushed = Parts(frames[1])[0]!;
        Assert.Equal("", flushed["text"]!.GetValue<string>());
        Assert.Equal("sig-2", flushed["thoughtSignature"]!.GetValue<string>());
        Assert.Equal("""{"text":"","thoughtSignature":"sig-2"}""", Serialize(flushed));

        var parts = (JsonArray)((JsonArray)json["candidates"]!)[0]!["content"]!["parts"]!;
        Assert.Equal(2, parts.Count); // "Hmm." thought part + the flushed signature part
    }

    [Fact]
    public void Tool_Call_Args_Are_Buffered_Until_Block_Stop()
    {
        var usage = UsageNormalizer.Normalize(ApiProtocol.Gemini, GeminiUsageRaw.DeepClone())!;
        var (frames, json) = Run(
            new BlockStartEvent(0, BlockKind.ToolCall, "call_1", "get_weather"),
            new ToolArgsDeltaEvent(0, "{\"city\":"),
            new ToolArgsDeltaEvent(0, "\"Tokyo\"}"),
            new BlockStopEvent(0),
            new UsageEvent(ApiProtocol.Gemini, (JsonObject)GeminiUsageRaw.DeepClone(), usage),
            new MessageStopEvent(FinishReason.ToolCalls, "STOP"));

        Assert.Equal(2, frames.Count); // no frames for Start / ArgsDelta
        var call = Parts(frames[0])[0]!["functionCall"]!;
        Assert.Equal("get_weather", call["name"]!.GetValue<string>());
        Assert.Equal("Tokyo", call["args"]!["city"]!.GetValue<string>());
        Assert.Equal("call_1", call["id"]!.GetValue<string>());

        // Final chunk carries the finish reason and the usage in the Gemini client shape.
        var final = Chunk(frames[1]);
        var candidate = (JsonObject)((JsonArray)final["candidates"]!)[0]!;
        Assert.Equal("STOP", candidate["finishReason"]!.GetValue<string>());
        var usageJson = (JsonObject)final["usageMetadata"]!;
        Assert.Equal(120, usageJson["promptTokenCount"]!.GetValue<int>());   // 80 input + 40 cache_read
        Assert.Equal(40, usageJson["cachedContentTokenCount"]!.GetValue<int>());
        Assert.Equal(26, usageJson["candidatesTokenCount"]!.GetValue<int>());
        Assert.Equal(11, usageJson["thoughtsTokenCount"]!.GetValue<int>());
        Assert.Equal(157, usageJson["totalTokenCount"]!.GetValue<int>());

        var jsonCall = ((JsonArray)((JsonArray)json["candidates"]!)[0]!["content"]!["parts"]!)[0]!["functionCall"]!;
        Assert.Equal("""{"city":"Tokyo"}""", Serialize(jsonCall["args"]));
        Assert.Equal("STOP", ((JsonObject)((JsonArray)json["candidates"]!)[0]!)["finishReason"]!.GetValue<string>());
    }

    [Fact]
    public void Invalid_Tool_Args_Become_An_Empty_Object()
    {
        var (frames, _) = Run(
            new BlockStartEvent(0, BlockKind.ToolCall, "call_1", "f"),
            new ToolArgsDeltaEvent(0, "{broken"),
            new BlockStopEvent(0),
            new MessageStopEvent(FinishReason.Stop, "STOP"));

        Assert.Equal("{}", Serialize(Parts(frames[0])[0]!["functionCall"]!["args"]));
    }

    [Fact]
    public void Finish_Reasons_Map_To_Gemini_Stop_Reasons()
    {
        (FinishReason, string)[] cases =
        [
            (FinishReason.Length, "MAX_TOKENS"),
            (FinishReason.ToolCalls, "STOP"),
            (FinishReason.ContentFilter, "SAFETY"),
            (FinishReason.Other, "OTHER"),
        ];
        foreach (var (reason, expected) in cases)
        {
            var (frames, json) = Run(new MessageStopEvent(reason, expected));
            Assert.Equal(expected, ((JsonObject)((JsonArray)Chunk(frames[^1])["candidates"]!)[0]!)["finishReason"]!.GetValue<string>());
            Assert.Equal(expected, ((JsonObject)((JsonArray)json["candidates"]!)[0]!)["finishReason"]!.GetValue<string>());
        }
    }

    [Fact]
    public void Error_Event_Becomes_A_Gemini_Error_Frame()
    {
        var (frames, json) = Run(new ErrorEvent(429, "RESOURCE_EXHAUSTED", "quota exceeded"));

        Assert.Single(frames);
        var error = (JsonObject)Chunk(frames[0])["error"]!;
        Assert.Equal(429, error["code"]!.GetValue<int>());
        Assert.Equal("quota exceeded", error["message"]!.GetValue<string>());
        Assert.Equal("RESOURCE_EXHAUSTED", error["status"]!.GetValue<string>());
        // The aggregated body is independent of the error frame.
        Assert.True(json.ContainsKey("candidates"));
    }

    [Fact]
    public void BuildJson_Merges_Consecutive_Text_And_Keeps_Thought_Parts()
    {
        var (_, json) = Run(
            new TextDeltaEvent(0, "Hello "),
            new TextDeltaEvent(0, "world"),
            new ReasoningDeltaEvent(0, "thinking", Origin: ApiProtocol.Gemini),
            new TextDeltaEvent(1, "!"),
            new MessageStopEvent(FinishReason.Stop, "STOP"));

        var parts = (JsonArray)((JsonArray)json["candidates"]!)[0]!["content"]!["parts"]!;
        Assert.Equal(3, parts.Count);
        Assert.Equal("Hello world", parts[0]!["text"]!.GetValue<string>());
        Assert.Equal("thinking", parts[1]!["text"]!.GetValue<string>());
        Assert.True(parts[1]!["thought"]!.GetValue<bool>());
        Assert.Equal("!", parts[2]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void Foreign_Reasoning_Text_Is_Kept_But_Signature_Dropped()
    {
        var (frames, json) = Run(
            new BlockStartEvent(0, BlockKind.Reasoning),
            new ReasoningDeltaEvent(0, "from anthropic", Signature: "sig-x", Origin: ApiProtocol.Anthropic),
            new BlockStopEvent(0),
            new MessageStopEvent(FinishReason.Stop, "STOP"));

        Assert.Equal(2, frames.Count);
        var part = Parts(frames[0])[0]!;
        Assert.Equal("from anthropic", part["text"]!.GetValue<string>());
        Assert.True(part["thought"]!.GetValue<bool>());
        Assert.Null(part["thoughtSignature"]); // signature only round-trips for its own protocol
        Assert.Single((JsonArray)((JsonArray)json["candidates"]!)[0]!["content"]!["parts"]!);
    }

    // A Chat upstream refuses a prompt by answering with an empty `choices` next to the usage and no finish reason of its own
    // (GitHub Copilot does). Gemini says that in promptFeedback; a client that finds neither a candidate nor feedback reads an
    // empty upstream answer.
    [Fact]
    public void A_Refused_Prompt_Has_Prompt_Feedback_And_No_Candidate()
    {
        var usage = UsageNormalizer.Normalize(ApiProtocol.Gemini, GeminiUsageRaw.DeepClone())!;

        var (frames, json) = Run(
            new MessageStartEvent("resp-1", "m"),
            new UsageEvent(ApiProtocol.Gemini, (JsonObject)GeminiUsageRaw.DeepClone(), usage),
            new MessageStopEvent(FinishReason.Other));

        Assert.Single(frames);
        foreach (var body in new[] { Chunk(frames[^1]), json })
        {
            Assert.Empty((JsonArray)body["candidates"]!);
            Assert.Equal("OTHER", body["promptFeedback"]!["blockReason"]!.GetValue<string>());
            Assert.Equal(120L, body["usageMetadata"]!["promptTokenCount"]!.GetValue<long>()); // the usage it still reported
            Assert.Equal("gemini-2.5-flash", body["modelVersion"]!.GetValue<string>());
            Assert.Equal("rid-1", body["responseId"]!.GetValue<string>());
        }
    }

    [Theory]
    [InlineData(FinishReason.Other, "weird")]                   // the upstream said why it stopped: that is a finish reason, not a refusal
    [InlineData(FinishReason.ContentFilter, "content_filter")]
    [InlineData(FinishReason.Stop, "stop")]
    public void An_Answer_With_A_Finish_Reason_Stays_A_Candidate(FinishReason reason, string raw)
    {
        var (frames, json) = Run(new MessageStopEvent(reason, raw));

        Assert.Null(json["promptFeedback"]);
        Assert.Null(Chunk(frames[^1])["promptFeedback"]);
        Assert.Single((JsonArray)json["candidates"]!);
    }

    [Fact]
    public void An_Answer_With_Content_Never_Has_Prompt_Feedback()
    {
        var (frames, json) = Run(new TextDeltaEvent(0, "hi"), new MessageStopEvent(FinishReason.Other));

        Assert.Null(json["promptFeedback"]);
        Assert.Null(Chunk(frames[^1])["promptFeedback"]);
    }

    // A Chat upstream reports its cache hits in prompt_tokens_details.cached_tokens, inside prompt_tokens. A Gemini client reads
    // them as cachedContentTokenCount, inside promptTokenCount.
    private const string ChatUsage =
        """{"prompt_tokens":4096,"completion_tokens":12,"total_tokens":4108,"prompt_tokens_details":{"cached_tokens":3000}}""";

    private static void AssertGeminiUsage(JsonNode? usage)
    {
        Assert.Equal(4096L, usage!["promptTokenCount"]!.GetValue<long>());
        Assert.Equal(3000L, usage["cachedContentTokenCount"]!.GetValue<long>());
        Assert.Equal(12L, usage["candidatesTokenCount"]!.GetValue<long>());
        Assert.Equal(4108L, usage["totalTokenCount"]!.GetValue<long>());
    }

    [Fact]
    public void Chat_Cache_Hits_Reach_A_Gemini_Client_In_A_Complete_Answer()
    {
        var decoder = new ChatResponseDecoder(new ResponseDecodeContext { Model = "m" });
        var encoder = new GeminiResponseEncoder(Ctx);
        var body = (JsonObject)JsonNode.Parse(
            """{"id":"c1","model":"m","choices":[{"index":0,"message":{"role":"assistant","content":"hi"},"finish_reason":"stop"}],"usage":__usage__}"""
                .Replace("__usage__", ChatUsage))!;

        foreach (var e in decoder.DecodeJson(body)) encoder.OnEvent(e);

        AssertGeminiUsage(encoder.BuildJson()["usageMetadata"]);
    }

    [Fact]
    public void Chat_Cache_Hits_Reach_A_Gemini_Client_In_A_Stream()
    {
        var decoder = new ChatResponseDecoder(new ResponseDecodeContext { Model = "m", Stream = true });
        var encoder = new GeminiResponseEncoder(Ctx);
        string[] chunks =
        [
            """{"id":"c1","model":"m","choices":[{"index":0,"delta":{"role":"assistant","content":"hi"},"finish_reason":null}]}""",
            """{"id":"c1","model":"m","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""",
            """{"id":"c1","model":"m","choices":[],"usage":__usage__}""".Replace("__usage__", ChatUsage),
            "[DONE]",
        ];
        var frames = new List<SseEvent>();

        foreach (var chunk in chunks)
        {
            foreach (var e in decoder.DecodeSse(new SseEvent(null, chunk))) frames.AddRange(encoder.OnEvent(e));
        }

        AssertGeminiUsage(Chunk(frames[^1])["usageMetadata"]);
    }

    // GitHub Copilot's Gemini models send their thought signature as Chat reasoning_opaque, with or after the reasoning text.
    // A Gemini client looks for it on the functionCall part and sends it back from there, so it skips the thought parts.
    [Fact]
    public void Chat_Reasoning_Opaque_Signs_The_Function_Call_Not_The_Thought()
    {
        var (frames, json) = Run(
            new MessageStartEvent("c1", "gemini-4-neon"),
            new BlockStartEvent(0, BlockKind.Reasoning),
            new ReasoningDeltaEvent(0, "step 1", Origin: ApiProtocol.OpenAIChat),
            new ReasoningDeltaEvent(0, " step 2", EncryptedContent: "opaque-1", Origin: ApiProtocol.OpenAIChat),
            new ReasoningDeltaEvent(0, " step 3", Origin: ApiProtocol.OpenAIChat),
            new BlockStopEvent(0),
            new BlockStartEvent(1, BlockKind.ToolCall, "call_1", "get_weather"),
            new ToolArgsDeltaEvent(1, """{"city":"Paris"}"""),
            new BlockStopEvent(1),
            new MessageStopEvent(FinishReason.ToolCalls, "tool_calls"));

        Assert.Equal(5, frames.Count); // three thought chunks, the call, the final chunk: no separate signature part
        for (var i = 0; i < 3; i++) Assert.Null(Parts(frames[i])[0]!["thoughtSignature"]);
        var call = Parts(frames[3])[0]!;
        Assert.Equal("get_weather", call["functionCall"]!["name"]!.GetValue<string>());
        Assert.Equal("opaque-1", call["thoughtSignature"]!.GetValue<string>());
        Assert.Empty(Parts(frames[4]));

        var parts = (JsonArray)json["candidates"]![0]!["content"]!["parts"]!;
        Assert.Equal(4, parts.Count);
        Assert.Equal("opaque-1", parts[3]!["thoughtSignature"]!.GetValue<string>());
        Assert.Single(parts, p => p!["thoughtSignature"] is not null);
    }

    [Fact]
    public void Chat_Reasoning_Opaque_Signs_The_Answer_Text_Or_Ends_The_Message()
    {
        var (frames, jsonWithText) = Run(
            new MessageStartEvent("c1", "m"),
            new BlockStartEvent(0, BlockKind.Reasoning),
            new ReasoningDeltaEvent(0, "thinking", EncryptedContent: "opaque-2", Origin: ApiProtocol.OpenAIChat),
            new BlockStopEvent(0),
            new BlockStartEvent(1, BlockKind.Text),
            new TextDeltaEvent(1, "Hello"),
            new TextDeltaEvent(1, " world"),
            new BlockStopEvent(1),
            new MessageStopEvent(FinishReason.Stop, "stop"));
        Assert.Null(Parts(frames[0])[0]!["thoughtSignature"]);
        Assert.Equal("""{"text":"Hello","thoughtSignature":"opaque-2"}""", Serialize(Parts(frames[1])[0]));
        Assert.Equal("""{"text":" world"}""", Serialize(Parts(frames[2])[0]));
        // Aggregated JSON merges continuation text into the signed text part instead of splitting it.
        var aggParts = (JsonArray)jsonWithText["candidates"]![0]!["content"]!["parts"]!;
        Assert.Equal(2, aggParts.Count);
        Assert.Equal("""{"text":"Hello world","thoughtSignature":"opaque-2"}""", Serialize(aggParts[1]));

        // Nothing after the reasoning: the signature still reaches the client, on the final chunk.
        var (onlyThought, json) = Run(
            new MessageStartEvent("c2", "m"),
            new BlockStartEvent(0, BlockKind.Reasoning),
            new ReasoningDeltaEvent(0, "thinking", EncryptedContent: "opaque-3", Origin: ApiProtocol.OpenAIChat),
            new BlockStopEvent(0),
            new MessageStopEvent(FinishReason.Stop, "stop"));
        Assert.Equal(2, onlyThought.Count);
        Assert.Equal("""{"text":"","thoughtSignature":"opaque-3"}""", Serialize(Parts(onlyThought[1])[0]));
        Assert.Equal("opaque-3", json["candidates"]![0]!["content"]!["parts"]![1]!["thoughtSignature"]!.GetValue<string>());
    }

    [Fact]
    public void Encrypted_Reasoning_Of_Other_Protocols_Is_Still_Dropped()
    {
        var (frames, json) = Run(
            new MessageStartEvent("r1", "m"),
            new BlockStartEvent(0, BlockKind.Reasoning),
            new ReasoningDeltaEvent(0, "thinking", EncryptedContent: "enc-responses", Origin: ApiProtocol.OpenAIResponses),
            new BlockStopEvent(0),
            new BlockStartEvent(1, BlockKind.Text),
            new TextDeltaEvent(1, "Hello"),
            new BlockStopEvent(1),
            new MessageStopEvent(FinishReason.Stop, "stop"));
        Assert.DoesNotContain("enc-responses", string.Concat(frames.Select(f => f.Data)));
        Assert.DoesNotContain("enc-responses", Serialize(json));
    }

    [Fact]
    public void Copilot_Chat_Answer_Reaches_A_Gemini_Client_With_The_Signature_On_The_Call()
    {
        // Shapes GitHub Copilot answers a Gemini model's tool turn with: JSON (reasoning_text + reasoning_opaque + tool_calls in one
        // message) and SSE (the opaque rides on the last reasoning delta).
        var chat = new ChatCodec();
        var json = (JsonObject)JsonNode.Parse("""
            {"choices":[{"finish_reason":"tool_calls","index":0,"message":{"content":"","reasoning_opaque":"CiQB-sig","reasoning_text":"Need the weather.",
             "role":"assistant","tool_calls":[{"function":{"arguments":"{\"city\":\"Paris\"}","name":"get_weather"},"id":"call_1","type":"function"}]}}],
             "created":1,"id":"c1","model":"gemini-4-neon","usage":{"completion_tokens":20,"prompt_tokens":100,"total_tokens":120}}
            """)!;
        var jsonEncoder = new GeminiResponseEncoder(new ResponseEncodeContext { Stream = false, Model = "gemini-4-neon", ResponseId = "r" });
        foreach (var e in chat.CreateResponseDecoder(new ResponseDecodeContext { Model = "gemini-4-neon" }).DecodeJson(json)) jsonEncoder.OnEvent(e);
        var jsonParts = (JsonArray)jsonEncoder.BuildJson()["candidates"]![0]!["content"]!["parts"]!;
        Assert.Equal(2, jsonParts.Count);
        Assert.Null(jsonParts[0]!["thoughtSignature"]);
        Assert.Equal("CiQB-sig", jsonParts[1]!["thoughtSignature"]!.GetValue<string>());
        Assert.NotNull(jsonParts[1]!["functionCall"]);

        var decoder = chat.CreateResponseDecoder(new ResponseDecodeContext { Stream = true, Model = "gemini-4-neon" });
        var encoder = new GeminiResponseEncoder(new ResponseEncodeContext { Stream = true, Model = "gemini-4-neon", ResponseId = "r" });
        var frames = new List<SseEvent>();
        foreach (var data in new[]
                 {
                     """{"id":"c2","model":"gemini-4-neon","choices":[{"index":0,"delta":{"role":"assistant","reasoning_text":"Need"}}]}""",
                     """{"id":"c2","model":"gemini-4-neon","choices":[{"index":0,"delta":{"reasoning_text":" the weather.","reasoning_opaque":"CiQB-sig2"}}]}""",
                     """{"id":"c2","model":"gemini-4-neon","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_2","type":"function","function":{"name":"get_weather","arguments":"{\"city\":\"Paris\"}"}}]},"finish_reason":"tool_calls"}]}""",
                     "[DONE]",
                 })
            foreach (var e in decoder.DecodeSse(new SseEvent(null, data))) frames.AddRange(encoder.OnEvent(e));
        var signed = frames.SelectMany(f => Parts(f)).Where(p => p!["thoughtSignature"] is not null).ToList();
        Assert.Equal("CiQB-sig2", Assert.Single(signed)!["thoughtSignature"]!.GetValue<string>());
        Assert.Equal("get_weather", signed[0]!["functionCall"]!["name"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Copilot_Opaque_Without_Reasoning_Text_Still_Signs_The_Call(bool stream)
    {
        var decoder = new ChatCodec().CreateResponseDecoder(new ResponseDecodeContext { Stream = stream, Model = "gemini-4-neon" });
        var encoder = new GeminiResponseEncoder(new ResponseEncodeContext { Stream = stream, Model = "gemini-4-neon", ResponseId = "r" });
        var events = stream
            ? new[]
              {
                  """{"id":"c","model":"gemini-4-neon","choices":[{"index":0,"delta":{"role":"assistant","reasoning_opaque":"SIG","tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"f","arguments":"{}"}}]},"finish_reason":"tool_calls"}]}""",
                  "[DONE]",
              }.SelectMany(d => decoder.DecodeSse(new SseEvent(null, d)))
            : decoder.DecodeJson((JsonObject)JsonNode.Parse(
                """{"id":"c","model":"gemini-4-neon","choices":[{"index":0,"message":{"role":"assistant","content":null,"reasoning_opaque":"SIG","tool_calls":[{"id":"call_1","type":"function","function":{"name":"f","arguments":"{}"}}]},"finish_reason":"tool_calls"}]}""")!);
        foreach (var e in events.ToList()) encoder.OnEvent(e);

        var part = Assert.Single((JsonArray)encoder.BuildJson()["candidates"]![0]!["content"]!["parts"]!)!;
        Assert.Equal("f", part["functionCall"]!["name"]!.GetValue<string>());
        Assert.Equal("SIG", part["thoughtSignature"]!.GetValue<string>());
    }

    [Fact]
    public void The_Signature_A_Gemini_Client_Gets_Goes_Back_To_Copilot_As_Reasoning_Opaque()
    {
        // Round trip: what this encoder gives the client is what the client sends back; GeminiRequests + ChatCodec turn it into
        // reasoning_opaque. Covers the signature on the call and the bare {"text":"","thoughtSignature"} of an answer with no part after.
        foreach (var (signedEvents, expected) in new (UnifiedStreamEvent[], string)[]
                 {
                     ([new BlockStartEvent(0, BlockKind.Reasoning), new ReasoningDeltaEvent(0, "t", EncryptedContent: "ON-CALL", Origin: ApiProtocol.OpenAIChat),
                       new BlockStopEvent(0), new BlockStartEvent(1, BlockKind.ToolCall, "call_1", "f"), new ToolArgsDeltaEvent(1, "{}"), new BlockStopEvent(1)], "ON-CALL"),
                     ([new BlockStartEvent(0, BlockKind.Reasoning), new ReasoningDeltaEvent(0, "t", EncryptedContent: "BARE", Origin: ApiProtocol.OpenAIChat),
                       new BlockStopEvent(0)], "BARE"),
                 })
        {
            var (_, json) = Run([new MessageStartEvent("c", "m"), .. signedEvents, new MessageStopEvent(FinishReason.Stop, "stop")]);
            var modelTurn = new JsonObject { ["role"] = "model", ["parts"] = json["candidates"]![0]!["content"]!["parts"]!.DeepClone() };
            var request = new JsonObject
            {
                ["contents"] = new JsonArray(
                    new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = "q" }) },
                    modelTurn,
                    new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = "next" }) }),
            };
            var ir = new GeminiCodec().DecodeRequest(request, new RequestDecodeContext { PathModel = "m", PathStream = false });
            var body = new ChatCodec().EncodeRequest(ir, new RequestEncodeContext { UpstreamModel = "m" });
            var assistant = body["messages"]!.AsArray().Single(m => m!["role"]!.GetValue<string>() == "assistant")!;
            Assert.Equal(expected, assistant["reasoning_opaque"]!.GetValue<string>());
        }
    }

    [Fact]
    public void Captured_Copilot_Hydrogen_Tool_Turns_Reach_A_Gemini_Client_Signed()
    {
        // Captured from GitHub Copilot (gemini-4-hydrogen, 2026-12-03; opaque replaced, copilot_usage dropped). The stream has no
        // reasoning_text at all: the opaque rides on the tool_calls delta. The JSON answer carries text, opaque and call together.
        var chat = new ChatCodec();
        var decoder = chat.CreateResponseDecoder(new ResponseDecodeContext { Stream = true, Model = "gemini-4-hydrogen" });
        var encoder = new GeminiResponseEncoder(new ResponseEncodeContext { Stream = true, Model = "gemini-4-hydrogen", ResponseId = "r" });
        var frames = new List<SseEvent>();
        foreach (var data in new[]
                 {
                     """{"choices":[{"index":0,"delta":{"content":null,"role":"assistant","tool_calls":[{"function":{"arguments":"{\"city\":\"Paris\"}","name":"get_weather"},"id":"call_MHwxVGZqNUJKSHM2RGxKd2pZVEg","index":0,"type":"function"}],"reasoning_opaque":"OPAQUE-STREAM"}}],"created":1796262022,"id":"hcgQa9PXIeXygLUPxbfu6Q8","usage":{"completion_tokens":0,"prompt_tokens":0,"prompt_tokens_details":{"cached_tokens":0},"total_tokens":0},"model":"gemini-4-hydrogen"}""",
                     """{"choices":[{"finish_reason":"tool_calls","index":0,"delta":{"content":null,"role":"assistant"}}],"created":1796262022,"id":"hcgQa9PXIeXygLUPxbfu6Q8","usage":{"completion_tokens":69,"prompt_tokens":100,"prompt_tokens_details":{"cached_tokens":0},"total_tokens":169,"reasoning_tokens":50},"model":"gemini-4-hydrogen"}""",
                     "[DONE]",
                 })
            foreach (var e in decoder.DecodeSse(new SseEvent(null, data))) frames.AddRange(encoder.OnEvent(e));
        var streamed = frames.SelectMany(f => Parts(f)).ToList();
        var call = Assert.Single(streamed, p => p!["functionCall"] is not null)!;
        Assert.Equal("OPAQUE-STREAM", call["thoughtSignature"]!.GetValue<string>());
        Assert.Single(streamed, p => p!["thoughtSignature"] is not null);

        var jsonEncoder = new GeminiResponseEncoder(new ResponseEncodeContext { Stream = false, Model = "gemini-4-hydrogen", ResponseId = "r" });
        var body = (JsonObject)JsonNode.Parse(
            """{"choices":[{"finish_reason":"tool_calls","index":0,"message":{"content":"","reasoning_opaque":"OPAQUE-JSON","reasoning_text":"**My Thought Process for Retrieving Paris Weather**\n\nOkay, I","role":"assistant","tool_calls":[{"function":{"arguments":"{\"city\":\"Paris\"}","name":"get_weather"},"id":"call_MHxkalllaFh5c0N6ejQ4WFRNR1I","index":0,"type":"function"}]}}],"created":1796261988,"id":"YsgQa_bIPKT-qMgPku_36As","usage":{"completion_tokens":54,"prompt_tokens":100,"prompt_tokens_details":{"cached_tokens":0},"total_tokens":154,"reasoning_tokens":35},"model":"gemini-4-hydrogen"}""")!;
        foreach (var e in chat.CreateResponseDecoder(new ResponseDecodeContext { Model = "gemini-4-hydrogen" }).DecodeJson(body)) jsonEncoder.OnEvent(e);
        var parts = (JsonArray)jsonEncoder.BuildJson()["candidates"]![0]!["content"]!["parts"]!;
        Assert.Equal(2, parts.Count);
        Assert.True(parts[0]!["thought"]!.GetValue<bool>());
        Assert.Null(parts[0]!["thoughtSignature"]);
        Assert.Equal("get_weather", parts[1]!["functionCall"]!["name"]!.GetValue<string>());
        Assert.Equal("OPAQUE-JSON", parts[1]!["thoughtSignature"]!.GetValue<string>());
    }
}
