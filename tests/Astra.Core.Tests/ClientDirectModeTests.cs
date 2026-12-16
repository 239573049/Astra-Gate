using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Models;

namespace Astra.Core.Tests;

public sealed class ClientDirectModeTests
{
    private static ProviderEndpoint Ep(ApiProtocol protocol, string baseUrl, bool fullUrl = false) =>
        new() { Protocol = protocol, BaseUrl = baseUrl, FullUrl = fullUrl };

    private static Provider MakeProvider(
        string authScheme,
        IReadOnlyList<ProviderEndpoint> endpoints,
        IReadOnlyList<ApiProtocol>? preferred = null,
        Dictionary<string, string>? extraHeaders = null,
        string? httpProxy = null,
        string? settingsJson = null) => new()
    {
        Id = "p-test",
        Name = "Test Provider",
        AuthScheme = authScheme,
        Endpoints = [.. endpoints],
        PreferredUpstreamProtocols = preferred is null ? [] : [.. preferred],
        ExtraHeaders = extraHeaders ?? [],
        HttpProxy = httpProxy,
        Settings = JsonNode.Parse(settingsJson ?? "{}")!.AsObject(),
    };

    [Fact]
    public void ConnectionMode_helpers_store_only_direct_and_omit_default_gateway()
    {
        Assert.Equal(ClientConnectionModes.Gateway, ClientConnectionModes.Of((JsonObject?)null));
        Assert.Equal(ClientConnectionModes.Gateway, ClientConnectionModes.Of("{}"));
        Assert.Equal(ClientConnectionModes.Direct, ClientConnectionModes.Of("""{"connectionMode":"direct"}"""));
        Assert.Equal(ClientConnectionModes.Gateway, ClientConnectionModes.Of("""{"connectionMode":"bogus"}"""));

        var extras = new JsonObject();
        ClientConnectionModes.Set(extras, ClientConnectionModes.Direct);
        Assert.Equal("direct", extras[ClientConnectionModes.ExtrasKey]?.GetValue<string>());
        ClientConnectionModes.Set(extras, ClientConnectionModes.Gateway);
        Assert.False(extras.ContainsKey(ClientConnectionModes.ExtrasKey));
    }

    [Fact]
    public void Claude_desktop_always_rejects_direct_mode()
    {
        Assert.False(ClientDirectSupport.SupportsClient(ClientKinds.ClaudeDesktop));
        var p = MakeProvider(AuthSchemes.Bearer, [Ep(ApiProtocol.Anthropic, "https://api.anthropic.com/v1")]);
        var res = Assert.IsType<DirectResolution.Unsupported>(ClientDirectSupport.Resolve(ClientKinds.ClaudeDesktop, p, hasUsableKey: true));
        Assert.Equal(DirectRejectReasons.ClientRequiresGateway, res.Reason);
    }

    [Theory]
    [InlineData(AuthSchemes.OAuthSubscription, DirectRejectReasons.AuthOAuthSubscription)]
    [InlineData(AuthSchemes.Plugin, DirectRejectReasons.AuthPlugin)]
    [InlineData(AuthSchemes.AwsSigV4, DirectRejectReasons.AuthAwsSigV4)]
    [InlineData(AuthSchemes.GcpServiceAccount, DirectRejectReasons.AuthGcpServiceAccount)]
    [InlineData(AuthSchemes.ApiKeyHeader, DirectRejectReasons.AuthApiKeyHeader)]
    public void Gateway_only_auth_schemes_are_rejected_with_specific_reason(string authScheme, string expectedReason)
    {
        var p = MakeProvider(authScheme, [Ep(ApiProtocol.OpenAIResponses, "https://api.example.com/v1")]);
        var res = Assert.IsType<DirectResolution.Unsupported>(ClientDirectSupport.Resolve(ClientKinds.Codex, p, hasUsableKey: true));
        Assert.Equal(expectedReason, res.Reason);
    }

    [Fact]
    public void Keyless_clients_reject_authenticated_providers_but_allow_none_auth()
    {
        Assert.True(ClientDirectSupport.IsKeylessClient(ClientKinds.Zed));
        var bearer = MakeProvider(AuthSchemes.Bearer, [Ep(ApiProtocol.OpenAIChat, "https://api.openai.com/v1")]);
        var rejected = Assert.IsType<DirectResolution.Unsupported>(ClientDirectSupport.Resolve(ClientKinds.Zed, bearer, hasUsableKey: true));
        Assert.Equal(DirectRejectReasons.ClientNoApiKey, rejected.Reason);

        var local = MakeProvider(AuthSchemes.None, [Ep(ApiProtocol.OpenAIChat, "http://127.0.0.1:11434/v1")]);
        var ok = Assert.IsType<DirectResolution.Supported>(ClientDirectSupport.Resolve(ClientKinds.Zed, local, hasUsableKey: false));
        Assert.Equal(ApiProtocol.OpenAIChat, ok.PrimaryProtocol);
        Assert.Equal("http://127.0.0.1:11434/v1", ok.Endpoints[ApiProtocol.OpenAIChat]);
    }

    [Fact]
    public void Missing_api_key_is_rejected_unless_auth_is_none()
    {
        var p = MakeProvider(AuthSchemes.Bearer, [Ep(ApiProtocol.OpenAIResponses, "https://api.openai.com/v1")]);
        var rejected = Assert.IsType<DirectResolution.Unsupported>(ClientDirectSupport.Resolve(ClientKinds.Codex, p, hasUsableKey: false));
        Assert.Equal(DirectRejectReasons.MissingApiKey, rejected.Reason);

        var none = MakeProvider(AuthSchemes.None, [Ep(ApiProtocol.OpenAIResponses, "http://127.0.0.1:11434/v1")]);
        Assert.IsType<DirectResolution.Supported>(ClientDirectSupport.Resolve(ClientKinds.Codex, none, hasUsableKey: false));
    }

    [Fact]
    public void Protocol_mismatch_full_url_and_auth_protocol_mismatch_are_distinguished()
    {
        // Codex speaks OpenAI Responses only; Chat-only provider fails protocol check.
        var chatOnly = MakeProvider(AuthSchemes.Bearer, [Ep(ApiProtocol.OpenAIChat, "https://api.deepseek.com/v1")]);
        var r1 = Assert.IsType<DirectResolution.Unsupported>(ClientDirectSupport.Resolve(ClientKinds.Codex, chatOnly, hasUsableKey: true));
        Assert.Equal(DirectRejectReasons.ProtocolIncompatible, r1.Reason);

        // FullUrl endpoint cannot be written as a base URL.
        var fullUrl = MakeProvider(AuthSchemes.Bearer, [Ep(ApiProtocol.OpenAIResponses, "https://example.com/custom/responses", fullUrl: true)]);
        var r2 = Assert.IsType<DirectResolution.Unsupported>(ClientDirectSupport.Resolve(ClientKinds.Codex, fullUrl, hasUsableKey: true));
        Assert.Equal(DirectRejectReasons.FullUrlUnsupported, r2.Reason);

        // x-api-key cannot authenticate OpenAI Responses.
        var wrongAuth = MakeProvider(AuthSchemes.XApiKey, [Ep(ApiProtocol.OpenAIResponses, "https://api.example.com/v1")]);
        var r3 = Assert.IsType<DirectResolution.Unsupported>(ClientDirectSupport.Resolve(ClientKinds.Codex, wrongAuth, hasUsableKey: true));
        Assert.Equal(DirectRejectReasons.AuthProtocolMismatch, r3.Reason);
    }

    [Fact]
    public void Multi_protocol_provider_and_single_base_url_client_filter_endpoints_correctly()
    {
        // DeepSeek-like provider with different base URLs for OpenAI Chat and Anthropic.
        var deepseek = MakeProvider(
            AuthSchemes.Bearer,
            [
                Ep(ApiProtocol.OpenAIChat, "https://api.deepseek.com/v1"),
                Ep(ApiProtocol.Anthropic, "https://api.deepseek.com/anthropic"),
            ],
            preferred: [ApiProtocol.OpenAIChat]);

        // Pi supports separate base URLs per protocol -> keeps both.
        var pi = Assert.IsType<DirectResolution.Supported>(ClientDirectSupport.Resolve(ClientKinds.Pi, deepseek, hasUsableKey: true));
        Assert.Equal(ApiProtocol.OpenAIChat, pi.PrimaryProtocol);
        Assert.Equal(2, pi.Endpoints.Count);
        Assert.Equal("https://api.deepseek.com/v1", pi.Endpoints[ApiProtocol.OpenAIChat]);
        Assert.Equal("https://api.deepseek.com/anthropic", pi.Endpoints[ApiProtocol.Anthropic]);

        // OpenCode and Hermes Agent have a single baseUrl -> keep only protocols sharing the primary base URL.
        var openCode = Assert.IsType<DirectResolution.Supported>(ClientDirectSupport.Resolve(ClientKinds.OpenCode, deepseek, hasUsableKey: true));
        Assert.Equal(ApiProtocol.OpenAIChat, openCode.PrimaryProtocol);
        Assert.Single(openCode.Endpoints);

        var hermes = Assert.IsType<DirectResolution.Supported>(ClientDirectSupport.Resolve(ClientKinds.HermesAgent, deepseek, hasUsableKey: true));
        Assert.Equal(ApiProtocol.OpenAIChat, hermes.PrimaryProtocol);
        Assert.Single(hermes.Endpoints);
        Assert.True(hermes.Endpoints.ContainsKey(ApiProtocol.OpenAIChat));
    }

    [Fact]
    public void Gateway_only_provider_features_emit_warnings_in_direct_mode()
    {
        var p = MakeProvider(
            AuthSchemes.Bearer,
            [Ep(ApiProtocol.OpenAIResponses, "https://api.openai.com/v1")],
            extraHeaders: new() { ["X-Custom"] = "1" },
            httpProxy: "http://127.0.0.1:7890",
            settingsJson: """{"model_map":{"alias":"real"}}""");
        var ok = Assert.IsType<DirectResolution.Supported>(ClientDirectSupport.Resolve(ClientKinds.Codex, p, hasUsableKey: true));
        var warning = Assert.Single(ok.Warnings);
        Assert.Contains("custom headers", warning);
        Assert.Contains("provider proxy", warning);
        Assert.Contains("model mappings", warning);
    }

    [Theory]
    [InlineData("https://api.anthropic.com/v1", ApiProtocol.Anthropic, "https://api.anthropic.com")]
    [InlineData("https://api.anthropic.com/v1/", ApiProtocol.Anthropic, "https://api.anthropic.com")]
    [InlineData("https://api.deepseek.com/anthropic", ApiProtocol.Anthropic, "https://api.deepseek.com/anthropic")]
    [InlineData("https://generativelanguage.googleapis.com/v1beta", ApiProtocol.Gemini, "https://generativelanguage.googleapis.com")]
    [InlineData("https://api.openai.com/v1", ApiProtocol.OpenAIChat, "https://api.openai.com")]
    [InlineData("https://open.bigmodel.cn/api/paas/v4", ApiProtocol.OpenAIChat, "https://open.bigmodel.cn/api/paas/v4")]
    public void RootUrlFor_strips_only_trailing_protocol_version_segment(string baseUrl, ApiProtocol protocol, string expected)
    {
        Assert.Equal(expected, ClientDirectSupport.RootUrlFor(protocol, baseUrl));
    }

    [Theory]
    [InlineData("https://api.anthropic.com", "https://api.anthropic.com/v1")]
    [InlineData("https://api.anthropic.com/v1", "https://api.anthropic.com/v1")]
    [InlineData("https://api.deepseek.com/anthropic", "https://api.deepseek.com/anthropic/v1")]
    public void EnsureAnthropicV1_appends_v1_only_when_missing(string raw, string expected)
    {
        Assert.Equal(expected, ClientDirectSupport.EnsureAnthropicV1(raw));
    }
}
