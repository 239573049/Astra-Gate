using System.Net;
using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Models;
using Astra.Core.Requests;
using Astra.Gateway.Pipeline;
using Astra.Server.Api;
using Microsoft.Extensions.DependencyInjection;

namespace Astra.Server.IntegrationTests;

/// <summary>Direct Copilot tokens and refreshable GitHub grants follow different auth-recovery paths.</summary>
public class CopilotGatewayTests
{
    private const string TokenA = "tid=account-a;exp=4102444800;sku=copilot_pro";
    private const string TokenB = "tid=account-b;exp=4102444800;sku=copilot_pro";
    private const string RenewedA = "tid=account-a-new;exp=4102444800;sku=copilot_pro";
    private const string RenewedB = "tid=account-b-new;exp=4102444800;sku=copilot_pro";
    private const string Request = """{"model":"gpt-5","input":"hi","stream":false,"prompt_cache_key":"same-conversation"}""";
    private const string Denied = """{"error":{"message":"Channel unauthorized, please contact administrator","type":"authentication_error"}}""";
    private const string Completed = """{"id":"resp_1","object":"response","status":"completed","model":"gpt-5","output":[],"usage":{"input_tokens":1,"output_tokens":0,"total_tokens":1}}""";

    private static async Task<GatewayFixture> StartAsync(
        string mode, bool refreshable, Func<FakeUpstream.Seen, HttpResponseMessage> respond)
    {
        var gw = await GatewayFixture.StartAsync(ClientKinds.Codex, ApiProtocol.OpenAIResponses, respond,
            authScheme: AuthSchemes.OAuthSubscription, routeOAuthThroughUpstream: true);
        gw.Provider.TemplateId = "github-copilot-subscription";
        gw.Provider.Settings = new JsonObject { ["subscription"] = new JsonObject { ["switch_mode"] = mode } };
        await gw.Host.Db.Providers.UpdateAsync(gw.Provider);
        // Known model capabilities keep discovery out of these credential/retry assertions.
        await gw.Host.Db.Providers.InsertModelAsync(new ProviderModel
        {
            ProviderId = gw.Provider.Id, ModelId = "gpt-5", UpstreamProtocols = [ApiProtocol.OpenAIResponses],
        });
        var protector = gw.Host.App.Services.GetRequiredService<ISecretProtector>();
        foreach (var (id, token, order) in new[] { ("acc-a", TokenA, 0), ("acc-b", TokenB, 1) })
            await gw.Host.Db.Accounts.InsertAsync(new ProviderAccount
            {
                Id = id, ProviderId = gw.Provider.Id, DisplayName = id, SortOrder = order,
                AccessTokenEnc = protector.Protect(token),
                RefreshTokenEnc = refreshable ? protector.Protect("gho-" + id) : null,
                ExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(4102444800),
            });
        return gw;
    }

    private static string[] GenerationTokens(GatewayFixture gw) => gw.Upstream.Requests
        .Where(r => r.Url.AbsolutePath == "/v1/responses")
        .Select(r => r.Headers["authorization"]).ToArray();

    private static async Task<List<JsonObject>> AttemptsAsync(GatewayFixture gw, HttpResponseMessage response)
    {
        var record = await gw.RecordOfAsync(response);
        return (await gw.Host.Db.Traces.ListSpansAsync(record.Id))
            .Where(s => s.Name == TraceSpanNames.Attempt)
            .Select(s => JsonNode.Parse(s.AttributesJson!)!.AsObject()).ToList();
    }

    [Fact]
    public async Task Chat_Request_Translated_To_Responses_Carries_One_Cache_Key_Per_Conversation()
    {
        await using var gw = await StartAsync("failover", false, _ => FakeUpstream.Json(Completed));
        string Turn(string reminder) =>
            $$"""{"model":"gpt-5","stream":false,"messages":[{"role":"system","content":"You are an agent."},{"role":"user","content":"Fix it."},{"role":"system","content":"{{reminder}}"}]}""";

        using var first = await gw.PostAsync("/v1/chat/completions", Turn("10:00"));
        using var second = await gw.PostAsync("/v1/chat/completions", Turn("10:05"));
        using var own = await gw.PostAsync("/v1/chat/completions",
            """{"model":"gpt-5","stream":false,"prompt_cache_key":"mine","messages":[{"role":"user","content":"hi"}]}""");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var bodies = gw.Upstream.Requests.Where(r => r.Url.AbsolutePath == "/v1/responses").Select(r => r.Json).ToList();
        Assert.Equal(3, bodies.Count);
        var key = bodies[0]["prompt_cache_key"]!.GetValue<string>();
        Assert.StartsWith("astra-", key);
        Assert.Equal(key, bodies[1]["prompt_cache_key"]!.GetValue<string>());
        Assert.Equal("You are an agent.", bodies[1]["instructions"]!.GetValue<string>());
        Assert.Equal("mine", bodies[2]["prompt_cache_key"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("failover", 401)]
    [InlineData("failover", 403)]
    [InlineData("balanced", 401)]
    [InlineData("balanced", 403)]
    public async Task Direct_Token_Auth_Rejection_Switches_Accounts_Without_Refreshing(string mode, int status)
    {
        await using var gw = await StartAsync(mode, false, seen => seen.Headers["authorization"] == "Bearer " + TokenA
            ? FakeUpstream.Json(Denied, (HttpStatusCode)status) : FakeUpstream.Json(Completed));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Bearer " + TokenA, "Bearer " + TokenB], GenerationTokens(gw));
        Assert.Equal(2, gw.Upstream.Requests.Count); // no GitHub exchange and no same-token retry
        var attempts = await AttemptsAsync(gw, response);
        Assert.Equal(2, attempts.Count);
        Assert.Equal("auth_failover", attempts[0]["astra.attempt.retry"]!.GetValue<string>());
        var rejected = (await gw.Host.Db.Accounts.GetAsync("acc-a"))!;
        Assert.Equal(AccountStatus.Active, rejected.Status); // a channel refusal need not revoke the grant
        var protector = gw.Host.App.Services.GetRequiredService<ISecretProtector>();
        Assert.Equal(TokenA, protector.Unprotect(rejected.AccessTokenEnc!));
        Assert.Null(rejected.RefreshTokenEnc);
        Assert.True(rejected.CooldownUntilUtc > DateTimeOffset.UtcNow);
        Assert.Contains(status.ToString(), rejected.LastError);
        Assert.Equal(mode == "failover", (await gw.Host.Db.Accounts.GetAsync("acc-b"))!.IsCurrent);

        // The same conversation moves to the next account, including on later client retries.
        using var next = await gw.PostAsync("/v1/responses", Request);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.Equal(["Bearer " + TokenA, "Bearer " + TokenB, "Bearer " + TokenB], GenerationTokens(gw));
    }

    [Fact]
    public async Task A_Successful_Refresh_Keeps_The_Conversation_On_The_Same_Account()
    {
        await using var gw = await StartAsync("balanced", true, seen => seen.Url.AbsolutePath == "/copilot_internal/v2/token"
            ? FakeUpstream.Json($$"""{"token":"{{RenewedA}}","expires_at":4102444800}""")
            : seen.Headers["authorization"] == "Bearer " + TokenA
                ? FakeUpstream.Json(Denied, HttpStatusCode.Unauthorized) : FakeUpstream.Json(Completed));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Bearer " + TokenA, "Bearer " + RenewedA], GenerationTokens(gw));
        Assert.Equal(3, gw.Upstream.Requests.Count);
        Assert.Equal("acc-a", (await gw.RecordOfAsync(response)).AccountId);
        Assert.Null((await gw.Host.Db.Accounts.GetAsync("acc-a"))!.CooldownUntilUtc);
    }

    [Fact]
    public async Task A_Rejected_GitHub_Grant_Still_Hands_Over_To_The_Next_Account()
    {
        await using var gw = await StartAsync("balanced", true, seen => seen.Url.AbsolutePath == "/copilot_internal/v2/token"
            ? FakeUpstream.Json("""{"message":"Copilot not enabled"}""", HttpStatusCode.Forbidden)
            : seen.Headers["authorization"] == "Bearer " + TokenA
                ? FakeUpstream.Json(Denied, HttpStatusCode.Unauthorized) : FakeUpstream.Json(Completed));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Bearer " + TokenA, "Bearer " + TokenB], GenerationTokens(gw));
        Assert.Equal(3, gw.Upstream.Requests.Count);
        Assert.Equal(AccountStatus.Revoked, (await gw.Host.Db.Accounts.GetAsync("acc-a"))!.Status);
        Assert.Equal("acc-b", (await gw.RecordOfAsync(response)).AccountId);
    }

    [Theory]
    [InlineData("failover", 401)]
    [InlineData("failover", 403)]
    [InlineData("balanced", 401)]
    [InlineData("balanced", 403)]
    public async Task Auth_Rejection_After_A_Successful_Refresh_Still_Switches_Accounts(string mode, int status)
    {
        await using var gw = await StartAsync(mode, true, seen => seen.Url.AbsolutePath == "/copilot_internal/v2/token"
            ? FakeUpstream.Json($$"""{"token":"{{RenewedA}}","expires_at":4102444800}""")
            : seen.Headers["authorization"] == "Bearer " + TokenB
                ? FakeUpstream.Json(Completed) : FakeUpstream.Json(Denied, (HttpStatusCode)status));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Bearer " + TokenA, "Bearer " + RenewedA, "Bearer " + TokenB], GenerationTokens(gw));
        var refresh = Assert.Single(gw.Upstream.Requests, r => r.Url.AbsolutePath == "/copilot_internal/v2/token");
        Assert.Equal("token gho-acc-a", refresh.Headers["authorization"]);
        var attempts = await AttemptsAsync(gw, response);
        Assert.Equal(3, attempts.Count);
        Assert.Equal("auth_refresh", attempts[0]["astra.attempt.retry"]!.GetValue<string>());
        Assert.Equal("auth_failover", attempts[1]["astra.attempt.retry"]!.GetValue<string>());
        Assert.Equal("acc-a", attempts[1]["astra.account.id"]!.GetValue<string>());
        Assert.Equal("acc-b", attempts[2]["astra.account.id"]!.GetValue<string>());
        var rejected = (await gw.Host.Db.Accounts.GetAsync("acc-a"))!;
        Assert.True(rejected.CooldownUntilUtc > DateTimeOffset.UtcNow);

        // Quota headroom says nothing about authorization for the model/channel that just refused this account.
        rejected.Extra["quota"] = new JsonObject
        {
            ["fetchedAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(-6).ToString("o"),
            ["session"] = new JsonObject { ["usedPercent"] = 10 },
        };
        await gw.Host.Db.Accounts.UpdateAsync(rejected);
        var sync = gw.Host.App.Services.GetRequiredService<SubscriptionQuotaSync>();
        Assert.False(sync.IsCooledDue(gw.Provider, rejected, DateTimeOffset.UtcNow));
        Assert.False(await sync.ReleaseIfRecoveredAsync(rejected.Id));
        Assert.Equal(rejected.CooldownUntilUtc, (await gw.Host.Db.Accounts.GetAsync("acc-a"))!.CooldownUntilUtc);
    }

    [Theory]
    [InlineData(false, 401)]
    [InlineData(false, 403)]
    [InlineData(true, 401)]
    [InlineData(true, 403)]
    public async Task Manual_Mode_Returns_The_Original_Auth_Error_Without_Switching(bool refreshable, int status)
    {
        await using var gw = await StartAsync("manual", refreshable, seen => seen.Url.AbsolutePath == "/copilot_internal/v2/token"
            ? FakeUpstream.Json($$"""{"token":"{{RenewedA}}","expires_at":4102444800}""")
            : FakeUpstream.Json(Denied, (HttpStatusCode)status));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Contains("Channel unauthorized", await response.Content.ReadAsStringAsync());
        Assert.Equal(refreshable ? ["Bearer " + TokenA, "Bearer " + RenewedA] : ["Bearer " + TokenA], GenerationTokens(gw));
        Assert.Equal(refreshable ? 3 : 1, gw.Upstream.Requests.Count);
        var account = (await gw.Host.Db.Accounts.GetAsync("acc-a"))!;
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Null(account.CooldownUntilUtc);
    }

    [Theory]
    [InlineData(false, 401)]
    [InlineData(false, 403)]
    [InlineData(true, 401)]
    [InlineData(true, 403)]
    public async Task When_All_Accounts_Are_Rejected_Each_Renews_At_Most_Once(bool refreshable, int status)
    {
        await using var gw = await StartAsync("balanced", refreshable, seen => seen.Url.AbsolutePath == "/copilot_internal/v2/token"
            ? FakeUpstream.Json($$"""{"token":"{{(seen.Headers["authorization"] == "token gho-acc-a" ? RenewedA : RenewedB)}}","expires_at":4102444800}""")
            : FakeUpstream.Json(Denied, (HttpStatusCode)status));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal(refreshable
            ? ["Bearer " + TokenA, "Bearer " + RenewedA, "Bearer " + TokenB, "Bearer " + RenewedB]
            : ["Bearer " + TokenA, "Bearer " + TokenB], GenerationTokens(gw));
        Assert.Equal(refreshable ? 6 : 2, gw.Upstream.Requests.Count);
        Assert.NotNull(await gw.RecordOfAsync(response));
        var scheduler = gw.Host.App.Services.GetRequiredService<AccountScheduler>();
        Assert.Equal(0, scheduler.InFlight("acc-a"));
        Assert.Equal(0, scheduler.InFlight("acc-b"));
    }

    private static string StaleItem(string wording) => $$$"""{"error":{"message":"{{{wording}}}","type":"invalid_request_error"}}""";

    [Theory]
    [InlineData("balanced", "input item does not belong to this connection")]
    [InlineData("failover", "input item ID does not belong to this connection")]
    [InlineData("manual", "input item does not belong to this connection")]
    public async Task A_Stale_Input_Item_Is_A_Bad_Request_Not_A_Dead_Credential(string mode, string wording)
    {
        await using var gw = await StartAsync(mode, true, _ => FakeUpstream.Json(StaleItem(wording), HttpStatusCode.Unauthorized));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["error"]!;
        Assert.Equal("invalid_request_error", error["type"]!.GetValue<string>());
        Assert.Contains("新开一个会话", error["message"]!.GetValue<string>());
        // Neither renewed nor handed to the next account, and the account stays usable.
        Assert.Equal(["Bearer " + TokenA], GenerationTokens(gw));
        Assert.Single(gw.Upstream.Requests);
        var account = (await gw.Host.Db.Accounts.GetAsync("acc-a"))!;
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Null(account.CooldownUntilUtc);
        Assert.Equal(0, gw.Host.App.Services.GetRequiredService<AccountScheduler>().InFlight("acc-a"));

        var record = await gw.RecordOfAsync(response);
        Assert.Equal(400, record.HttpStatus);
        Assert.Equal("invalid_request_error", record.ErrorType);
        Assert.Equal(RequestErrorCategories.InvalidRequest, RequestErrorCategories.Of(record.Status, record.HttpStatus, record.ErrorType));
        // The trace keeps what the upstream really said.
        Assert.Equal(401, (await AttemptsAsync(gw, response)).Single()["http.response.status_code"]!.GetValue<int>());
    }

    // A resumed Codex turn: reasoning from an earlier session (encrypted), then the new user message.
    private const string ResumedRequest = """
        {"model":"gpt-5","stream":false,"input":[
          {"type":"reasoning","id":"rs_old","summary":[],"encrypted_content":"gAAAA-old"},
          {"type":"message","role":"assistant","content":[{"type":"output_text","text":"done"}]},
          {"type":"message","role":"user","content":[{"type":"input_text","text":"next"}]}]}
        """;

    private static List<JsonObject> GenerationBodies(GatewayFixture gw) => gw.Upstream.Requests
        .Where(r => r.Url.AbsolutePath == "/v1/responses").Select(r => r.Json).ToList();

    private static bool CarriesEncryptedReasoning(JsonObject body) =>
        body["input"]!.AsArray().Any(i => i!["type"]!.GetValue<string>() == "reasoning" && i.AsObject().ContainsKey("encrypted_content"));

    [Theory]
    [InlineData("balanced")]
    [InlineData("manual")]
    public async Task Stale_Reasoning_Is_Dropped_And_The_Request_Sent_Once_More(string mode)
    {
        await using var gw = await StartAsync(mode, true, seen => CarriesEncryptedReasoning(seen.Json)
            ? FakeUpstream.Json(StaleItem("input item does not belong to this connection"), HttpStatusCode.Unauthorized)
            : FakeUpstream.Json(Completed));

        using var response = await gw.PostAsync("/v1/responses", ResumedRequest);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Same account, no refresh; the resend keeps every item and only loses the encrypted content.
        Assert.Equal(["Bearer " + TokenA, "Bearer " + TokenA], GenerationTokens(gw));
        var bodies = GenerationBodies(gw);
        Assert.True(CarriesEncryptedReasoning(bodies[0]));
        var resent = bodies[1]["input"]!.AsArray();
        Assert.Equal(3, resent.Count);
        Assert.Equal("rs_old", resent[0]!["id"]!.GetValue<string>());
        Assert.False(resent[0]!.AsObject().ContainsKey("encrypted_content"));
        var account = (await gw.Host.Db.Accounts.GetAsync("acc-a"))!;
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Null(account.CooldownUntilUtc);
        Assert.Equal(0, gw.Host.App.Services.GetRequiredService<AccountScheduler>().InFlight("acc-a"));
        var attempts = await AttemptsAsync(gw, response);
        Assert.Equal(2, attempts.Count);
        Assert.Equal(GatewayPipeline.StaleReasoningRetry, attempts[0]["astra.attempt.retry"]!.GetValue<string>());
        Assert.Equal(401, attempts[0]["http.response.status_code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Stale_Reasoning_Refused_Again_Is_A_Bad_Request()
    {
        await using var gw = await StartAsync("balanced", true,
            _ => FakeUpstream.Json(StaleItem("input item does not belong to this connection"), HttpStatusCode.Unauthorized));

        using var response = await gw.PostAsync("/v1/responses", ResumedRequest);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("重试过一次", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["error"]!["message"]!.GetValue<string>());
        Assert.Equal(["Bearer " + TokenA, "Bearer " + TokenA], GenerationTokens(gw));
        Assert.Null((await gw.Host.Db.Accounts.GetAsync("acc-a"))!.CooldownUntilUtc);
    }

    [Fact]
    public async Task Stale_Reasoning_Is_Left_Alone_When_The_Setting_Is_Off()
    {
        await using var gw = await StartAsync("balanced", true, seen => CarriesEncryptedReasoning(seen.Json)
            ? FakeUpstream.Json(StaleItem("input item does not belong to this connection"), HttpStatusCode.Unauthorized)
            : FakeUpstream.Json(Completed));
        await gw.Host.App.Services.GetRequiredService<SettingsService>().UpdateAsync(s => s.StripStaleReasoning = false);

        using var response = await gw.PostAsync("/v1/responses", ResumedRequest);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("自动丢弃过期的推理内容", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["error"]!["message"]!.GetValue<string>());
        Assert.Single(GenerationBodies(gw));
    }

    [Fact]
    public async Task A_Stale_Input_Item_Is_Recognised_After_A_Refresh_Too()
    {
        await using var gw = await StartAsync("balanced", true, seen => seen.Url.AbsolutePath == "/copilot_internal/v2/token"
            ? FakeUpstream.Json($$"""{"token":"{{RenewedA}}","expires_at":4102444800}""")
            : seen.Headers["authorization"] == "Bearer " + TokenA
                ? FakeUpstream.Json(Denied, HttpStatusCode.Unauthorized)
                : FakeUpstream.Json(StaleItem("input item does not belong to this connection"), HttpStatusCode.Unauthorized));

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["Bearer " + TokenA, "Bearer " + RenewedA], GenerationTokens(gw));
        Assert.Null((await gw.Host.Db.Accounts.GetAsync("acc-a"))!.CooldownUntilUtc);
    }

    [Fact]
    public async Task A_Stale_Input_Item_Answers_In_The_Inbound_Protocols_Shape()
    {
        await using var gw = await StartAsync("balanced", false,
            _ => FakeUpstream.Json(StaleItem("input item does not belong to this connection"), HttpStatusCode.Unauthorized));

        using var response = await gw.PostAsync("/v1/chat/completions",
            """{"model":"gpt-5","stream":false,"messages":[{"role":"user","content":"hi"}]}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("新开一个会话", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["error"]!["message"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("failover")]
    [InlineData("balanced")]
    public async Task An_Expired_Direct_Token_Does_Not_Block_The_Next_Usable_Account(string mode)
    {
        await using var gw = await StartAsync(mode, false, _ => FakeUpstream.Json(Completed));
        var expired = (await gw.Host.Db.Accounts.GetAsync("acc-a"))!;
        expired.ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        await gw.Host.Db.Accounts.UpdateAsync(expired);

        using var response = await gw.PostAsync("/v1/responses", Request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Bearer " + TokenB], GenerationTokens(gw));
        Assert.Single(gw.Upstream.Requests);
        Assert.Equal(AccountStatus.Expired, (await gw.Host.Db.Accounts.GetAsync("acc-a"))!.Status);
    }

    private static async Task<GatewayFixture> StartGeminiChatAsync(
        string mode, Func<FakeUpstream.Seen, HttpResponseMessage> respond, bool autoCacheControl = true)
    {
        var gw = await GatewayFixture.StartAsync(ClientKinds.GeminiCli, ApiProtocol.OpenAIChat, respond,
            authScheme: AuthSchemes.OAuthSubscription, routeOAuthThroughUpstream: true);
        gw.Provider.TemplateId = "github-copilot-subscription";
        gw.Provider.Settings = new JsonObject
        {
            ["subscription"] = new JsonObject { ["switch_mode"] = mode },
            ["auto_cache_control"] = autoCacheControl,
        };
        await gw.Host.Db.Providers.UpdateAsync(gw.Provider);
        await gw.Host.Db.Providers.InsertModelAsync(new ProviderModel
        {
            ProviderId = gw.Provider.Id, ModelId = "gemini-4-argon", UpstreamProtocols = [ApiProtocol.OpenAIChat],
        });
        var protector = gw.Host.App.Services.GetRequiredService<ISecretProtector>();
        foreach (var (id, token, order) in new[] { ("acc-a", TokenA, 0), ("acc-b", TokenB, 1) })
            await gw.Host.Db.Accounts.InsertAsync(new ProviderAccount
            {
                Id = id, ProviderId = gw.Provider.Id, DisplayName = id, SortOrder = order,
                AccessTokenEnc = protector.Protect(token),
                ExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(4102444800),
            });
        return gw;
    }

    [Theory]
    [InlineData("balanced")]
    [InlineData("smart")]
    public async Task Gemini_Conversation_Stays_On_One_Copilot_Account_And_Gets_Cache_Markers(string mode)
    {
        const string turn1Reply = """
            {"id":"c1","object":"chat.completion","model":"gemini-4-argon",
             "choices":[{"index":0,"message":{"role":"assistant","content":"Checking."},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":8000,"completion_tokens":10,"total_tokens":8010,"prompt_tokens_details":{"cached_tokens":0}}}
            """;
        const string turn2Reply = """
            {"id":"c2","object":"chat.completion","model":"gemini-4-argon",
             "choices":[{"index":0,"message":{"role":"assistant","content":"Done."},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":8200,"completion_tokens":10,"total_tokens":8210,"prompt_tokens_details":{"cached_tokens":7900}}}
            """;
        var call = 0;
        await using var gw = await StartGeminiChatAsync(mode, _ => FakeUpstream.Json(++call == 1 ? turn1Reply : turn2Reply));

        const string conv1Turn1 = """
            {"systemInstruction":{"parts":[{"text":"You are a coding assistant."}]},"contents":[
              {"role":"user","parts":[{"text":"Fix the cache miss."}]}]}
            """;
        const string conv1Turn2 = """
            {"systemInstruction":{"parts":[{"text":"You are a coding assistant."}]},"contents":[
              {"role":"user","parts":[{"text":"Fix the cache miss."}]},
              {"role":"model","parts":[{"text":"Checking."}]},
              {"role":"user","parts":[{"text":"Now apply it."}]}]}
            """;
        const string conv2Turn1 = """
            {"systemInstruction":{"parts":[{"text":"You are a coding assistant."}]},"contents":[
              {"role":"user","parts":[{"text":"Write release notes."}]}]}
            """;

        using var r1 = await gw.PostAsync("/v1beta/models/gemini-4-argon:generateContent", conv1Turn1);
        if (mode == "smart")
        {
            // Give acc-b much more remaining quota after Turn 1: a conversation without implicit-cache affinity
            // would immediately move Turn 2 to acc-b, whereas ours stays on acc-a and only a new conversation picks acc-b.
            foreach (var (id, used) in new[] { ("acc-a", 60), ("acc-b", 10) })
            {
                var acc = (await gw.Host.Db.Accounts.GetAsync(id))!;
                acc.Extra["quota"] = new JsonObject
                {
                    ["fetchedAtUtc"] = DateTimeOffset.UtcNow.ToString("o"),
                    ["session"] = new JsonObject { ["usedPercent"] = used, ["resetsAtUtc"] = DateTimeOffset.UtcNow.AddHours(3).ToString("o") },
                };
                await gw.Host.Db.Accounts.UpdateAsync(acc);
            }
        }
        using var r2 = await gw.PostAsync("/v1beta/models/gemini-4-argon:generateContent", conv1Turn2);
        using var r3 = await gw.PostAsync("/v1beta/models/gemini-4-argon:generateContent", conv2Turn1);

        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r3.StatusCode);

        var chatCalls = gw.Upstream.Requests.Where(r => r.Url.AbsolutePath == "/v1/chat/completions").ToList();
        Assert.Equal(3, chatCalls.Count);
        // Conversation 1 stays on acc-a across turns even after Turn 1's implicit-cache cached_tokens=0; Conversation 2 spreads to acc-b.
        Assert.Equal(["Bearer " + TokenA, "Bearer " + TokenA, "Bearer " + TokenB],
            chatCalls.Select(r => r.Headers["authorization"]).ToArray());
        // Copilot Chat breakpoints are added on the translated messages.
        var turn2Messages = chatCalls[1].Json["messages"]!.AsArray();
        Assert.Contains(turn2Messages, m => m!["copilot_cache_control"]?["type"]?.GetValue<string>() == "ephemeral");
    }

    [Fact]
    public async Task Gemini_Tool_Turn_Without_Echoed_Signature_Gets_Copilot_Reasoning_Opaque_Backfilled()
    {
        const string toolCallReply = """
            {"id":"c1","object":"chat.completion","model":"gemini-4-argon",
             "choices":[{"index":0,"message":{"role":"assistant","content":null,"reasoning_text":"Need weather.","reasoning_opaque":"OPAQUE-TURN-1",
               "tool_calls":[{"id":"call_w1","type":"function","function":{"name":"get_weather","arguments":"{\"city\":\"Tokyo\"}"}}]},
               "finish_reason":"tool_calls"}],
             "usage":{"prompt_tokens":4000,"completion_tokens":30,"total_tokens":4030}}
            """;
        const string finalReply = """
            {"id":"c2","object":"chat.completion","model":"gemini-4-argon",
             "choices":[{"index":0,"message":{"role":"assistant","content":"Sunny 22C."},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":4200,"completion_tokens":12,"total_tokens":4212,"prompt_tokens_details":{"cached_tokens":4000}}}
            """;
        var turn = 0;
        await using var gw = await StartGeminiChatAsync("balanced", _ => FakeUpstream.Json(++turn == 1 ? toolCallReply : finalReply));

        const string turn1 = """
            {"contents":[{"role":"user","parts":[{"text":"Weather in Tokyo?"}]}],
             "tools":[{"functionDeclarations":[{"name":"get_weather","parameters":{"type":"OBJECT","properties":{"city":{"type":"STRING"}}}}]}]}
            """;
        // Turn 2 simulates a Gemini client that dropped thoughtSignature but preserved the call id.
        const string turn2 = """
            {"contents":[
              {"role":"user","parts":[{"text":"Weather in Tokyo?"}]},
              {"role":"model","parts":[{"functionCall":{"id":"call_w1","name":"get_weather","args":{"city":"Tokyo"}}}]},
              {"role":"user","parts":[{"functionResponse":{"id":"call_w1","name":"get_weather","response":{"output":"22C, sunny"}}}]}],
             "tools":[{"functionDeclarations":[{"name":"get_weather","parameters":{"type":"OBJECT","properties":{"city":{"type":"STRING"}}}}]}]}
            """;

        using var r1 = await gw.PostAsync("/v1beta/models/gemini-4-argon:generateContent", turn1);
        using var r2 = await gw.PostAsync("/v1beta/models/gemini-4-argon:generateContent", turn2);

        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);

        var chatCalls = gw.Upstream.Requests.Where(r => r.Url.AbsolutePath == "/v1/chat/completions").ToList();
        Assert.Equal(2, chatCalls.Count);
        Assert.Equal("Bearer " + TokenA, chatCalls[0].Headers["authorization"]);
        Assert.Equal("Bearer " + TokenA, chatCalls[1].Headers["authorization"]);
        var replayedAssistant = chatCalls[1].Json["messages"]!.AsArray().Single(m => m!["role"]!.GetValue<string>() == "assistant")!;
        Assert.Equal("OPAQUE-TURN-1", replayedAssistant["reasoning_opaque"]!.GetValue<string>());
    }
}
