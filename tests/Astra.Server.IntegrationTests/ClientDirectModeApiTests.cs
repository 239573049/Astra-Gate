using System.Net;
using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Models;
using Astra.Core.Tokens;
using Microsoft.Extensions.DependencyInjection;

namespace Astra.Server.IntegrationTests;

public sealed class ClientDirectModeApiTests
{
    private const string OriginalCodex =
        "# user codex config\nmodel_provider = \"openai\"\nmodel = \"original-model\"\n\n[projects.\"/work\"]\ntrust_level = \"trusted\"\n";

    private const string OriginalClaude =
        "{\n  \"theme\": \"dark\",\n  \"env\": {\n    \"USER_VAR\": \"keep\"\n  }\n}\n";

    private static ProviderEndpoint Ep(ApiProtocol protocol, string baseUrl, bool fullUrl = false) =>
        new() { Protocol = protocol, BaseUrl = baseUrl, FullUrl = fullUrl };

    private static async Task<string> WriteCodexConfigAsync(TestHost host)
    {
        var path = Path.Combine(host.ClientHome, ".codex", "config.toml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, OriginalCodex);
        return path;
    }

    private static async Task<string> WriteClaudeConfigAsync(TestHost host)
    {
        var path = Path.Combine(host.ClientHome, ".claude", "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, OriginalClaude);
        return path;
    }

    private static async Task<Provider> AddProviderAsync(
        TestHost host,
        string name,
        string authScheme,
        string? apiKey,
        IReadOnlyList<ProviderEndpoint> endpoints,
        IReadOnlyList<string> models,
        string settingsJson = "{}")
    {
        var protector = host.App.Services.GetRequiredService<ISecretProtector>();
        var p = new Provider
        {
            Id = "p-" + Guid.NewGuid().ToString("N")[..8],
            Name = name,
            AuthScheme = authScheme,
            ApiKeyEnc = string.IsNullOrEmpty(apiKey) ? null : protector.Protect(apiKey),
            Endpoints = [.. endpoints],
            PreferredUpstreamProtocols = [.. endpoints.Select(e => e.Protocol)],
            Settings = JsonNode.Parse(settingsJson)!.AsObject(),
        };
        await host.Db.Providers.InsertAsync(p);
        for (var i = 0; i < models.Count; i++)
            await host.Db.Providers.InsertModelAsync(new ProviderModel
            {
                ProviderId = p.Id,
                ModelId = models[i],
                SortOrder = i,
            });
        return p;
    }

    [Fact]
    public async Task Codex_gateway_direct_gateway_and_disable_round_trip_with_secret_redaction_in_previews()
    {
        await using var host = await TestHost.StartAsync();
        const string directSecret = "sk-codex-direct-supersecret-987654";
        var p = await AddProviderAsync(
            host,
            "My Codex Vendor",
            AuthSchemes.Bearer,
            directSecret,
            [Ep(ApiProtocol.OpenAIResponses, "https://codex.vendor.example/v1")],
            ["gpt-5.4", "gpt-5.3-codex"]);
        var configPath = await WriteCodexConfigAsync(host);

        // 1) Enable in gateway mode first
        var (st, gwEnabled) = await host.SendAsync(HttpMethod.Post, "/api/clients/codex/enable",
            new { providerId = p.Id, model = "gpt-5.4", connectionMode = "gateway" });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.True(gwEnabled!["enabled"]!.GetValue<bool>());
        Assert.Equal("gateway", gwEnabled["connectionMode"]!.GetValue<string>());
        Assert.True(gwEnabled["supportsDirectMode"]!.GetValue<bool>());
        Assert.Contains("http://127.0.0.1:17321/v1", await File.ReadAllTextAsync(configPath));

        // 2) Preview switching to direct mode: MUST NOT leak plaintext provider API key in changes or unifiedDiff
        (st, var directPreview) = await host.SendAsync(HttpMethod.Post, "/api/clients/codex/preview-enable",
            new { providerId = p.Id, model = "gpt-5.4", connectionMode = "direct" });
        Assert.Equal(HttpStatusCode.OK, st);
        var previewText = directPreview!.ToJsonString();
        var diffText = directPreview["diffs"]![0]!["unifiedDiff"]!.GetValue<string>();
        Assert.DoesNotContain(directSecret, previewText);
        Assert.Contains("https://codex.vendor.example/v1", diffText);
        Assert.Contains("sk-…7654", diffText);

        // 3) Apply direct mode: writes real base URL and real provider key into config.toml, but API response stays clean
        (st, var directEnabled) = await host.SendAsync(HttpMethod.Post, "/api/clients/codex/enable",
            new { providerId = p.Id, model = "gpt-5.4", connectionMode = "direct" });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.True(directEnabled!["enabled"]!.GetValue<bool>());
        Assert.Equal("direct", directEnabled["connectionMode"]!.GetValue<string>());
        Assert.DoesNotContain(directSecret, directEnabled.ToJsonString());

        var directDisk = await File.ReadAllTextAsync(configPath);
        Assert.Contains("base_url = \"https://codex.vendor.example/v1\"", directDisk);
        Assert.Contains($"experimental_bearer_token = \"{directSecret}\"", directDisk);
        Assert.DoesNotContain("127.0.0.1:17321", directDisk);

        // Summary endpoint also reports connectionMode == "direct"
        var summary = (await host.GetJsonAsync("/api/clients/summary")).AsArray();
        var codexSummary = summary.First(c => c!["kind"]!.GetValue<string>() == "codex")!;
        Assert.Equal("direct", codexSummary["connectionMode"]!.GetValue<string>());

        // 4) Preview switching back to gateway mode: MUST NOT leak currently-on-disk directSecret in Before or unifiedDiff!
        (st, var backPreview) = await host.SendAsync(HttpMethod.Post, "/api/clients/codex/preview-enable",
            new { providerId = p.Id, model = "gpt-5.4", connectionMode = "gateway" });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.DoesNotContain(directSecret, backPreview!.ToJsonString());

        // 5) Apply switch back to gateway mode
        (st, var backEnabled) = await host.SendAsync(HttpMethod.Post, "/api/clients/codex/enable",
            new { providerId = p.Id, model = "gpt-5.4", connectionMode = "gateway" });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal("gateway", backEnabled!["connectionMode"]!.GetValue<string>());
        var backDisk = await File.ReadAllTextAsync(configPath);
        Assert.Contains("http://127.0.0.1:17321/v1", backDisk);
        Assert.DoesNotContain(directSecret, backDisk);

        // 6) Disable restores the pre-Astra original file byte-for-byte
        (st, var disabled) = await host.SendAsync(HttpMethod.Post, "/api/clients/codex/disable");
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Empty(disabled!["drifted"]!.AsArray());
        Assert.Equal(OriginalCodex, await File.ReadAllTextAsync(configPath));
    }

    [Fact]
    public async Task Direct_mode_disable_directly_from_direct_mode_restores_original_config()
    {
        await using var host = await TestHost.StartAsync();
        var p = await AddProviderAsync(
            host,
            "Anthropic Official",
            AuthSchemes.XApiKey,
            "sk-ant-api03-direct-key-123456",
            [Ep(ApiProtocol.Anthropic, "https://api.anthropic.com/v1")],
            ["claude-sonnet-4-5"]);
        var settingsPath = await WriteClaudeConfigAsync(host);

        var (st, enabled) = await host.SendAsync(HttpMethod.Post, "/api/clients/claude-code/enable",
            new { providerId = p.Id, model = "claude-sonnet-4-5", connectionMode = "direct" });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal("direct", enabled!["connectionMode"]!.GetValue<string>());
        var env = JsonNode.Parse(await File.ReadAllTextAsync(settingsPath))!["env"]!.AsObject();
        Assert.Equal("https://api.anthropic.com", env["ANTHROPIC_BASE_URL"]!.GetValue<string>());
        Assert.Equal("sk-ant-api03-direct-key-123456", env["ANTHROPIC_API_KEY"]!.GetValue<string>());
        Assert.Null(env["ANTHROPIC_AUTH_TOKEN"]);

        (st, var disabled) = await host.SendAsync(HttpMethod.Post, "/api/clients/claude-code/disable");
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Empty(disabled!["drifted"]!.AsArray());
        Assert.Equal(OriginalClaude, await File.ReadAllTextAsync(settingsPath));
    }

    [Fact]
    public async Task Direct_mode_models_endpoint_returns_only_raw_provider_models()
    {
        await using var host = await TestHost.StartAsync();
        var p = await AddProviderAsync(
            host,
            "DeepSeek",
            AuthSchemes.Bearer,
            "sk-ds-123456",
            [Ep(ApiProtocol.OpenAIChat, "https://api.deepseek.com/v1"), Ep(ApiProtocol.Anthropic, "https://api.deepseek.com/anthropic")],
            ["deepseek-chat", "deepseek-reasoner"],
            settingsJson: """{"model_map":{"my-alias":"deepseek-chat"}}""");

        // Create a routing group to verify direct mode excludes group/<slug>
        var (grpStatus, _) = await host.SendAsync(HttpMethod.Post, "/api/routing/groups", new
        {
            name = "fast-group",
            mode = "weight",
            members = new[] { new { provider = p.Id, model = "deepseek-chat", weight = 1 } },
        });
        Assert.Equal(HttpStatusCode.Created, grpStatus);

        var directModels = (await host.GetJsonAsync($"/api/clients/opencode/models?mode=direct&providerId={p.Id}"))
            .AsArray()
            .Select(n => n!.GetValue<string>())
            .ToList();
        Assert.Equal(["deepseek-chat", "deepseek-reasoner"], directModels);
        Assert.DoesNotContain("my-alias", directModels);
        Assert.DoesNotContain(directModels, m => m.StartsWith("group/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Direct_mode_supports_key_pool_pinning_and_provider_updates_mark_config_outdated()
    {
        await using var host = await TestHost.StartAsync();
        var p = await AddProviderAsync(
            host,
            "Pool Vendor",
            AuthSchemes.Bearer,
            "sk-pool-primary-111111",
            [Ep(ApiProtocol.OpenAIResponses, "https://pool.vendor.example/v1")],
            ["gpt-5"]);
        var configPath = await WriteCodexConfigAsync(host);

        // Add a second key to the pool via the admin API
        var (st, keysRes) = await host.SendAsync(HttpMethod.Post, $"/api/providers/{p.Id}/keys",
            new { key = "sk-pool-secondary-222222", name = "Key B" });
        Assert.Equal(HttpStatusCode.OK, st);
        var keyBId = keysRes!.AsArray().First(k => k!["displayName"]!.GetValue<string>() == "Key B")!["id"]!.GetValue<string>();

        // Enable direct mode pinned to Key B
        (st, var info) = await host.SendAsync(HttpMethod.Post, "/api/clients/codex/enable",
            new { providerId = p.Id, model = "gpt-5", connectionMode = "direct", accountId = keyBId });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal(keyBId, info!["accountId"]!.GetValue<string>());
        Assert.Contains("experimental_bearer_token = \"sk-pool-secondary-222222\"", await File.ReadAllTextAsync(configPath));

        // Rotating Astra's default token skips direct-mode clients
        (st, var rot) = await host.SendAsync(HttpMethod.Post, $"/api/tokens/{TokenIds.Default}/reset");
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.DoesNotContain("codex", rot!["rewritten"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Contains("experimental_bearer_token = \"sk-pool-secondary-222222\"", await File.ReadAllTextAsync(configPath));

        // Updating the provider's base URL auto-syncs model-list clients (codex) immediately
        (st, _) = await host.SendAsync(HttpMethod.Patch, $"/api/providers/{p.Id}", new
        {
            endpoints = new[] { new { protocol = "openai-responses", baseUrl = "https://pool-v2.vendor.example/v1" } },
        });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Contains("base_url = \"https://pool-v2.vendor.example/v1\"", await File.ReadAllTextAsync(configPath));

        // For non-model-list direct clients (claude-code), updating the provider marks configOutdated=true and reapply updates it
        var ant = await AddProviderAsync(
            host,
            "Anthropic Direct",
            AuthSchemes.XApiKey,
            "sk-ant-outdated-111111",
            [Ep(ApiProtocol.Anthropic, "https://ant-v1.vendor.example/v1")],
            ["claude-sonnet-4-5"]);
        var claudePath = await WriteClaudeConfigAsync(host);
        (st, _) = await host.SendAsync(HttpMethod.Post, "/api/clients/claude-code/enable",
            new { providerId = ant.Id, model = "claude-sonnet-4-5", connectionMode = "direct" });
        Assert.Equal(HttpStatusCode.OK, st);
        (st, _) = await host.SendAsync(HttpMethod.Patch, $"/api/providers/{ant.Id}", new
        {
            endpoints = new[] { new { protocol = "anthropic", baseUrl = "https://ant-v2.vendor.example/v1" } },
        });
        Assert.Equal(HttpStatusCode.OK, st);
        var list = (await host.GetJsonAsync("/api/clients")).AsArray();
        var claude = list.First(c => c!["kind"]!.GetValue<string>() == "claude-code")!;
        Assert.True(claude["configOutdated"]!.GetValue<bool>());

        (st, _) = await host.SendAsync(HttpMethod.Post, "/api/clients/reapply", new { });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Contains("https://ant-v2.vendor.example", await File.ReadAllTextAsync(claudePath));

        // Deleting the direct provider disables and restores the client
        (st, _) = await host.SendAsync(HttpMethod.Delete, $"/api/providers/{p.Id}");
        Assert.Equal(HttpStatusCode.NoContent, st);
        Assert.Equal(OriginalCodex, await File.ReadAllTextAsync(configPath));
    }

    [Fact]
    public async Task Unsupported_providers_and_clients_return_409_with_machine_readable_reason()
    {
        await using var host = await TestHost.StartAsync();
        await WriteCodexConfigAsync(host);

        var oauth = await AddProviderAsync(host, "OAuth Sub", AuthSchemes.OAuthSubscription, null,
            [Ep(ApiProtocol.OpenAIResponses, "https://api.openai.com/v1")], ["gpt-5"]);
        var plugin = await AddProviderAsync(host, "Plugin Prov", AuthSchemes.Plugin, null,
            [Ep(ApiProtocol.OpenAIResponses, "plugin://demo")], ["m1"]);
        var aws = await AddProviderAsync(host, "Bedrock", AuthSchemes.AwsSigV4, """{"accessKeyId":"a","secretAccessKey":"b"}""",
            [Ep(ApiProtocol.Anthropic, "https://bedrock-runtime.us-east-1.amazonaws.com")], ["claude"]);
        var gcp = await AddProviderAsync(host, "Vertex", AuthSchemes.GcpServiceAccount, """{"type":"service_account"}""",
            [Ep(ApiProtocol.Gemini, "https://us-central1-aiplatform.googleapis.com/v1")], ["gemini-2.5-pro"]);
        var azure = await AddProviderAsync(host, "Azure", AuthSchemes.ApiKeyHeader, "azure-key-123",
            [Ep(ApiProtocol.OpenAIResponses, "https://my.openai.azure.com/openai/v1")], ["gpt-5"]);
        var noKey = await AddProviderAsync(host, "Missing Key", AuthSchemes.Bearer, null,
            [Ep(ApiProtocol.OpenAIResponses, "https://api.openai.com/v1")], ["gpt-5"]);
        var chatOnly = await AddProviderAsync(host, "Chat Only", AuthSchemes.Bearer, "sk-chat-only",
            [Ep(ApiProtocol.OpenAIChat, "https://api.deepseek.com/v1")], ["deepseek-chat"]);
        var fullUrl = await AddProviderAsync(host, "Full Url", AuthSchemes.Bearer, "sk-full-url",
            [Ep(ApiProtocol.OpenAIResponses, "https://example.com/v1/responses", fullUrl: true)], ["gpt-5"]);

        async Task AssertReject(string clientKind, string providerId, string expectedReason)
        {
            var (st, body) = await host.SendAsync(HttpMethod.Post, $"/api/clients/{clientKind}/preview-enable",
                new { providerId, connectionMode = "direct" });
            Assert.Equal(HttpStatusCode.Conflict, st);
            Assert.Equal(expectedReason, body!["details"]!["reason"]!.GetValue<string>());
        }

        await AssertReject("codex", oauth.Id, DirectRejectReasons.AuthOAuthSubscription);
        await AssertReject("codex", plugin.Id, DirectRejectReasons.AuthPlugin);
        await AssertReject("claude-code", aws.Id, DirectRejectReasons.AuthAwsSigV4);
        await AssertReject("gemini-cli", gcp.Id, DirectRejectReasons.AuthGcpServiceAccount);
        await AssertReject("codex", azure.Id, DirectRejectReasons.AuthApiKeyHeader);
        await AssertReject("codex", noKey.Id, DirectRejectReasons.MissingApiKey);
        await AssertReject("codex", chatOnly.Id, DirectRejectReasons.ProtocolIncompatible);
        await AssertReject("codex", fullUrl.Id, DirectRejectReasons.FullUrlUnsupported);
        await AssertReject("zed", chatOnly.Id, DirectRejectReasons.ClientNoApiKey);
        await AssertReject("claude-desktop", chatOnly.Id, DirectRejectReasons.ClientRequiresGateway);
    }

    [Fact]
    public async Task None_auth_local_provider_works_in_direct_mode_for_keyless_and_standard_clients()
    {
        await using var host = await TestHost.StartAsync();
        var ollama = await AddProviderAsync(
            host,
            "Ollama Local",
            AuthSchemes.None,
            null,
            [Ep(ApiProtocol.OpenAIChat, "http://127.0.0.1:11434/v1"), Ep(ApiProtocol.OpenAIResponses, "http://127.0.0.1:11434/v1")],
            ["qwen3:32b"]);

        var (st, zedInfo) = await host.SendAsync(HttpMethod.Post, "/api/clients/zed/enable",
            new { providerId = ollama.Id, model = "qwen3:32b", connectionMode = "direct" });
        Assert.Equal(HttpStatusCode.OK, st);
        Assert.Equal("direct", zedInfo!["connectionMode"]!.GetValue<string>());
    }
}
