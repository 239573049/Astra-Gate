using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Requests;
using Astra.Gateway.Pipeline;
using Microsoft.Extensions.DependencyInjection;

namespace Astra.Server.IntegrationTests;

/// <summary>
/// Issue #59: upstream mid-stream disconnects, idle timeouts on pass-through, premature clean EOFs, and
/// preserving the upstream's raw finish_reason in request traces.
/// </summary>
public sealed class GatewayUpstreamStreamErrorsTests
{
    private const string FirstChunk =
        "data: {\"id\":\"mock-1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"mock\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"hello\"},\"finish_reason\":null}]}\n\n";

    [Theory]
    [InlineData("/v1beta/models/m-cut:streamGenerateContent?alt=sse", """{"contents":[{"role":"user","parts":[{"text":"hi"}]}]}""", "\"code\":502")]
    [InlineData("/v1/chat/completions", """{"model":"m-cut","stream":true,"messages":[{"role":"user","content":"hi"}]}""", "upstream_disconnected")]
    public async Task Upstream_reset_mid_stream_emits_error_event_and_records_upstream_error(string path, string body, string expectedMarker)
    {
        await using var gw = await GatewayFixture.StartAsync(ClientKinds.OpenCode, ApiProtocol.OpenAIChat, _ =>
            StreamResponse(new BrokenAfterStream(FirstChunk, new IOException("Connection reset by peer"))));

        using var response = await SendAsync(gw, path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("hello", text);
        Assert.Contains("\"error\"", text);
        Assert.Contains(expectedMarker, text);

        var record = await gw.RecordOfAsync(response);
        Assert.Equal(RequestStatus.UpstreamError, record.Status);
        Assert.Equal("upstream_disconnected", record.ErrorType);
        Assert.Contains("Connection reset by peer", record.ErrorMessage);
    }

    [Theory]
    [InlineData("/v1beta/models/m-eof:streamGenerateContent?alt=sse", """{"contents":[{"role":"user","parts":[{"text":"hi"}]}]}""", "\"code\":502")]
    [InlineData("/v1/chat/completions", """{"model":"m-eof","stream":true,"messages":[{"role":"user","content":"hi"}]}""", "upstream_truncated")]
    public async Task Upstream_clean_eof_without_finish_or_done_emits_truncation_error(string path, string body, string expectedMarker)
    {
        await using var gw = await GatewayFixture.StartAsync(ClientKinds.OpenCode, ApiProtocol.OpenAIChat, _ =>
            FakeUpstream.Sse(FirstChunk));

        using var response = await SendAsync(gw, path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("hello", text);
        Assert.Contains("\"error\"", text);
        Assert.Contains(expectedMarker, text);
        Assert.DoesNotContain("\"finishReason\":\"OTHER\"", text);

        var record = await gw.RecordOfAsync(response);
        Assert.Equal(RequestStatus.UpstreamError, record.Status);
        Assert.Equal("upstream_truncated", record.ErrorType);
    }

    [Theory]
    [InlineData("/v1beta/models/m-stall:streamGenerateContent?alt=sse", """{"contents":[{"role":"user","parts":[{"text":"hi"}]}]}""", "DEADLINE_EXCEEDED")]
    [InlineData("/v1/chat/completions", """{"model":"m-stall","stream":true,"stream_options":{"include_usage":true},"messages":[{"role":"user","content":"hi"}]}""", "timeout")]
    public async Task Idle_timeout_mid_stream_emits_one_error_event_on_both_translated_and_passthrough(string path, string body, string expectedMarker)
    {
        await using var gw = await GatewayFixture.StartAsync(ClientKinds.OpenCode, ApiProtocol.OpenAIChat, _ =>
            StreamResponse(new StallingAfterStream(FirstChunk)));
        await gw.Host.App.Services.GetRequiredService<SettingsService>().UpdateAsync(s => s.StreamIdleTimeoutSec = 5);

        using var response = await SendAsync(gw, path, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("hello", text);
        Assert.Contains(expectedMarker, text);
        // Exactly one error frame — no duplicate emitted by HandleAsync after StreamAsync.
        Assert.Equal(1, text.Split("\"error\"").Length - 1);

        var record = await gw.RecordOfAsync(response);
        Assert.Equal(RequestStatus.UpstreamError, record.Status);
        Assert.Equal("timeout", record.ErrorType);
    }

    [Fact]
    public async Task Trace_records_raw_finish_reason_and_distinguishes_missing_finish_reason()
    {
        await using var gw = await GatewayFixture.StartAsync(ClientKinds.OpenCode, ApiProtocol.OpenAIChat, seen =>
        {
            var model = seen.Json["model"]!.GetValue<string>();
            if (model == "m-unknown")
            {
                return FakeUpstream.Sse(
                    FirstChunk
                    + "data: {\"id\":\"mock-1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"mock\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"weird_reason\"}]}\n\n"
                    + "data: {\"id\":\"mock-1\",\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"total_tokens\":15,\"reasoning_tokens\":3}}\n\n"
                    + "data: [DONE]\n\n");
            }
            return FakeUpstream.Sse(
                FirstChunk
                + "data: {\"id\":\"mock-1\",\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"total_tokens\":15}}\n\n"
                + "data: [DONE]\n\n");
        });

        using var unknownResp = await SendAsync(gw, "/v1beta/models/m-unknown:streamGenerateContent?alt=sse",
            """{"contents":[{"role":"user","parts":[{"text":"hi"}]}]}""");
        var unknownBody = await unknownResp.Content.ReadAsStringAsync();
        Assert.Contains("\"finishReason\":\"OTHER\"", unknownBody);
        Assert.Contains("\"thoughtsTokenCount\":3", unknownBody);
        var unknownRecord = await gw.RecordOfAsync(unknownResp);
        Assert.Equal(RequestStatus.Success, unknownRecord.Status);
        var unknownAttrs = await ResponseSpanAttributesAsync(gw, unknownRecord.Id);
        Assert.Equal("weird_reason", unknownAttrs["astra.response.raw_finish_reason"]!.GetValue<string>());
        Assert.False(unknownAttrs.ContainsKey("astra.response.finish_missing"));

        using var missingResp = await SendAsync(gw, "/v1beta/models/m-nofinish:streamGenerateContent?alt=sse",
            """{"contents":[{"role":"user","parts":[{"text":"hi"}]}]}""");
        var missingBody = await missingResp.Content.ReadAsStringAsync();
        Assert.Contains("\"finishReason\":\"OTHER\"", missingBody);
        var missingRecord = await gw.RecordOfAsync(missingResp);
        Assert.Equal(RequestStatus.Success, missingRecord.Status);
        var missingAttrs = await ResponseSpanAttributesAsync(gw, missingRecord.Id);
        Assert.False(missingAttrs.ContainsKey("astra.response.raw_finish_reason"));
        Assert.True(missingAttrs["astra.response.finish_missing"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Trailing_reset_after_done_was_delivered_keeps_request_successful()
    {
        const string complete =
            FirstChunk
            + "data: {\"id\":\"mock-1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"mock\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}\n\n"
            + "data: [DONE]\n\n";
        await using var gw = await GatewayFixture.StartAsync(ClientKinds.OpenCode, ApiProtocol.OpenAIChat, _ =>
            StreamResponse(new BrokenAfterStream(complete, new IOException("Connection reset after done"))));

        using var response = await SendAsync(gw, "/v1/chat/completions",
            """{"model":"m-done-reset","stream":true,"stream_options":{"include_usage":true},"messages":[{"role":"user","content":"hi"}]}""");
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("[DONE]", text);
        Assert.DoesNotContain("\"error\"", text);

        var record = await gw.RecordOfAsync(response);
        Assert.Equal(RequestStatus.Success, record.Status);
        Assert.Equal("stop", record.FinishReason);
    }

    private static async Task<HttpResponseMessage> SendAsync(GatewayFixture gw, string path, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (path.StartsWith("/v1beta/", StringComparison.Ordinal))
            request.Headers.TryAddWithoutValidation("x-goog-api-key", gw.Key);
        else
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {gw.Key}");
        return await gw.Host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    private static async Task<JsonObject> ResponseSpanAttributesAsync(GatewayFixture gw, string requestId)
    {
        var spans = await gw.Host.Db.Traces.ListSpansAsync(requestId);
        var responseSpan = spans.Single(s => s.Name == TraceSpanNames.Response);
        return JsonNode.Parse(responseSpan.AttributesJson!)!.AsObject();
    }

    private static HttpResponseMessage StreamResponse(Stream stream)
    {
        var content = new StreamContent(stream);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed class BrokenAfterStream(string payload, Exception failure) : Stream
    {
        private ReadOnlyMemory<byte> _pending = Encoding.UTF8.GetBytes(payload);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_pending.IsEmpty) return ValueTask.FromException<int>(failure);
            var count = Math.Min(buffer.Length, _pending.Length);
            _pending[..count].CopyTo(buffer);
            _pending = _pending[count..];
            return ValueTask.FromResult(count);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StallingAfterStream(string payload) : Stream
    {
        private ReadOnlyMemory<byte> _pending = Encoding.UTF8.GetBytes(payload);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_pending.IsEmpty) await Task.Delay(Timeout.Infinite, cancellationToken);
            var count = Math.Min(buffer.Length, _pending.Length);
            _pending[..count].CopyTo(buffer);
            _pending = _pending[count..];
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
