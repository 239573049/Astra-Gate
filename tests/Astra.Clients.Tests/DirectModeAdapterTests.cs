using System.Text.Json.Nodes;
using Astra.Clients.Adapters;
using Astra.Clients.Config;
using Astra.Core;
using Astra.Core.Models;

namespace Astra.Clients.Tests;

public sealed class DirectModeAdapterTests
{
    private static EnableContext DirectCtx(
        string key,
        string authScheme,
        ApiProtocol primary,
        IReadOnlyDictionary<ApiProtocol, string> endpoints,
        string? model = null,
        JsonObject? extras = null) => new()
    {
        GatewayBaseUrl = TestGateway.BaseUrl,
        LocalKey = key,
        Model = model,
        Extras = extras,
        Direct = new DirectConnection
        {
            ProviderId = "p-direct",
            ProviderName = "Direct Vendor",
            AuthScheme = authScheme,
            PrimaryProtocol = primary,
            Endpoints = endpoints,
        },
    };

    [Fact]
    public void Codex_direct_mode_writes_provider_url_and_key_and_roundtrips_back_to_original()
    {
        using var home = new TestHome();
        var configPath = home.File(".codex", "config.toml");
        const string original = "# my codex config\nmodel_provider = \"openai\"\nmodel = \"gpt-4.1\"\n";
        home.WriteFile(configPath, original);

        var store = new InMemoryClientConfigStateStore();
        var applier = new ClientConfigApplier(store, home.Env, home.BackupRoot);
        var adapter = new CodexClientAdapter(home.Env, store);

        // Direct mode with custom path
        var directCtx = DirectCtx(
            "sk-direct-secret-999",
            AuthSchemes.Bearer,
            ApiProtocol.OpenAIResponses,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.OpenAIResponses] = "https://codex.vendor.example/custom/v1" },
            model: "gpt-5.4");
        applier.Apply(adapter.PlanEnable(directCtx));

        var written = home.ReadFile(configPath);
        Assert.Contains("base_url = \"https://codex.vendor.example/custom/v1\"", written);
        Assert.Contains("experimental_bearer_token = \"sk-direct-secret-999\"", written);
        Assert.Contains("model = \"gpt-5.4\"", written);
        Assert.DoesNotContain(TestGateway.BaseUrl, written);

        // Switch to gateway mode while staying managed
        applier.Apply(adapter.PlanEnable(TestGateway.Context("sk-astra-tok.codex", "gpt-5")));
        var gwWritten = home.ReadFile(configPath);
        Assert.Contains($"{TestGateway.BaseUrl}/v1", gwWritten);
        Assert.Contains("experimental_bearer_token = \"sk-astra-tok.codex\"", gwWritten);
        Assert.DoesNotContain("sk-direct-secret-999", gwWritten);

        // Disable restores original bytes verbatim
        var disable = applier.Disable(adapter.PlanDisable());
        Assert.False(disable.HasDrift);
        Assert.Equal(original, home.ReadFile(configPath));
    }

    [Fact]
    public void ClaudeCode_direct_mode_switches_auth_env_between_x_api_key_and_bearer_and_restores_cleanly()
    {
        using var home = new TestHome();
        var settingsPath = home.File(".claude", "settings.json");
        const string original = "{\n  \"theme\": \"dark\",\n  \"env\": {\n    \"USER_FLAG\": \"1\"\n  }\n}\n";
        home.WriteFile(settingsPath, original);

        var store = new InMemoryClientConfigStateStore();
        var applier = new ClientConfigApplier(store, home.Env, home.BackupRoot);
        var adapter = new ClaudeCodeClientAdapter(home.Env, store);

        // 1) Enable in gateway mode first -> sets ANTHROPIC_AUTH_TOKEN
        applier.Apply(adapter.PlanEnable(TestGateway.Context("sk-astra-local.claude-code", "claude-sonnet-4-5")));
        var gwJson = JsonNode.Parse(home.ReadFile(settingsPath))!["env"]!.AsObject();
        Assert.Equal(TestGateway.BaseUrl, gwJson["ANTHROPIC_BASE_URL"]!.GetValue<string>());
        Assert.Equal("sk-astra-local.claude-code", gwJson["ANTHROPIC_AUTH_TOKEN"]!.GetValue<string>());
        Assert.Null(gwJson["ANTHROPIC_API_KEY"]);

        // 2) Switch to direct mode with x-api-key (official Anthropic: strips /v1, sets ANTHROPIC_API_KEY, clears ANTHROPIC_AUTH_TOKEN)
        var xKeyCtx = DirectCtx(
            "sk-ant-direct-1234",
            AuthSchemes.XApiKey,
            ApiProtocol.Anthropic,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.Anthropic] = "https://api.anthropic.com/v1" },
            model: "claude-sonnet-4-5");
        applier.Apply(adapter.PlanEnable(xKeyCtx));
        var xKeyJson = JsonNode.Parse(home.ReadFile(settingsPath))!["env"]!.AsObject();
        Assert.Equal("https://api.anthropic.com", xKeyJson["ANTHROPIC_BASE_URL"]!.GetValue<string>());
        Assert.Equal("sk-ant-direct-1234", xKeyJson["ANTHROPIC_API_KEY"]!.GetValue<string>());
        Assert.Null(xKeyJson["ANTHROPIC_AUTH_TOKEN"]);

        // 3) Switch to direct mode with bearer (DeepSeek Anthropic compat: preserves /anthropic, sets ANTHROPIC_AUTH_TOKEN, clears ANTHROPIC_API_KEY)
        var bearerCtx = DirectCtx(
            "sk-ds-bearer-5678",
            AuthSchemes.Bearer,
            ApiProtocol.Anthropic,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.Anthropic] = "https://api.deepseek.com/anthropic" },
            model: "deepseek-chat");
        applier.Apply(adapter.PlanEnable(bearerCtx));
        var bearerJson = JsonNode.Parse(home.ReadFile(settingsPath))!["env"]!.AsObject();
        Assert.Equal("https://api.deepseek.com/anthropic", bearerJson["ANTHROPIC_BASE_URL"]!.GetValue<string>());
        Assert.Equal("sk-ds-bearer-5678", bearerJson["ANTHROPIC_AUTH_TOKEN"]!.GetValue<string>());
        Assert.Null(bearerJson["ANTHROPIC_API_KEY"]);

        // 4) Disable restores original settings.json
        var disable = applier.Disable(adapter.PlanDisable());
        Assert.False(disable.HasDrift);
        Assert.Equal(original, home.ReadFile(settingsPath));
    }

    [Fact]
    public void GeminiCli_direct_mode_strips_v1beta_from_base_url()
    {
        using var home = new TestHome();
        var envPath = home.File(".gemini", ".env");
        var store = new InMemoryClientConfigStateStore();
        var applier = new ClientConfigApplier(store, home.Env, home.BackupRoot);
        var adapter = new GeminiCliClientAdapter(home.Env, store);

        var ctx = DirectCtx(
            "AIzaSyDirectTestKey",
            AuthSchemes.XGoogApiKey,
            ApiProtocol.Gemini,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.Gemini] = "https://generativelanguage.googleapis.com/v1beta" },
            model: "gemini-2.5-pro");
        applier.Apply(adapter.PlanEnable(ctx));

        var env = home.ReadFile(envPath);
        Assert.Contains("GOOGLE_GEMINI_BASE_URL=https://generativelanguage.googleapis.com", env);
        Assert.Contains("GEMINI_API_KEY=AIzaSyDirectTestKey", env);
        Assert.DoesNotContain("/v1beta", env);
    }

    [Fact]
    public void OpenCode_direct_mode_preserves_custom_base_url_and_appends_v1_for_anthropic()
    {
        using var home = new TestHome();
        var configPath = home.File(".config", "opencode", "opencode.json");
        var store = new InMemoryClientConfigStateStore();
        var applier = new ClientConfigApplier(store, home.Env, home.BackupRoot);
        var adapter = new OpenCodeClientAdapter(home.Env, store);

        var extras = new JsonObject
        {
            ["models"] = new JsonObject
            {
                ["glm-4.5"] = new JsonObject { ["id"] = "glm-4.5", ["name"] = "GLM 4.5", ["protocols"] = new JsonArray("openai-chat") },
            },
        };
        var chatCtx = DirectCtx(
            "sk-oc-direct",
            AuthSchemes.Bearer,
            ApiProtocol.OpenAIChat,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.OpenAIChat] = "https://open.bigmodel.cn/api/paas/v4" },
            model: "glm-4.5",
            extras: extras);

        applier.Apply(adapter.PlanEnable(chatCtx));
        var root = JsonNode.Parse(home.ReadFile(configPath))!.AsObject();
        var astra = root["provider"]!["astra"]!.AsObject();
        Assert.Equal("@ai-sdk/openai-compatible", astra["npm"]!.GetValue<string>());
        Assert.Equal("https://open.bigmodel.cn/api/paas/v4", astra["options"]!["baseURL"]!.GetValue<string>());
        Assert.Equal("sk-oc-direct", astra["options"]!["apiKey"]!.GetValue<string>());

        // Anthropic-only direct provider switches npm package and appends /v1 when absent.
        var antCtx = DirectCtx(
            "sk-oc-ant",
            AuthSchemes.Bearer,
            ApiProtocol.Anthropic,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.Anthropic] = "https://api.deepseek.com/anthropic" },
            model: "deepseek-chat");
        applier.Apply(adapter.PlanEnable(antCtx));
        var antRoot = JsonNode.Parse(home.ReadFile(configPath))!.AsObject();
        var antAstra = antRoot["provider"]!["astra"]!.AsObject();
        Assert.Equal("@ai-sdk/anthropic", antAstra["npm"]!.GetValue<string>());
        Assert.Equal("https://api.deepseek.com/anthropic/v1", antAstra["options"]!["baseURL"]!.GetValue<string>());
    }

    [Fact]
    public void WorkBuddy_and_VsCodeCopilot_direct_mode_build_full_endpoints_and_headers()
    {
        using var home = new TestHome();
        var store = new InMemoryClientConfigStateStore();
        var applier = new ClientConfigApplier(store, home.Env, home.BackupRoot);

        // WorkBuddy uses EndpointUrlFor -> appends /chat/completions to direct base URL
        var wbExtras = new JsonObject
        {
            ["models"] = new JsonObject
            {
                ["deepseek-chat"] = new JsonObject { ["id"] = "deepseek-chat", ["name"] = "DeepSeek Chat", ["protocols"] = new JsonArray("openai-chat") },
            },
        };
        var wbCtx = DirectCtx(
            "sk-wb-key",
            AuthSchemes.Bearer,
            ApiProtocol.OpenAIChat,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.OpenAIChat] = "https://api.deepseek.com/v1" },
            model: "deepseek-chat",
            extras: wbExtras);
        var wb = new WorkBuddyClientAdapter(home.Env, store);
        applier.Apply(wb.PlanEnable(wbCtx));
        var wbContent = home.ReadFile(wb.ConfigPaths()[0]);
        Assert.Contains("https://api.deepseek.com/v1/chat/completions", wbContent);
        Assert.Contains("sk-wb-key", wbContent);

        // VS Code Copilot uses x-api-key header when provider AuthScheme is x-api-key
        var vscExtras = new JsonObject
        {
            ["models"] = new JsonObject
            {
                ["claude-sonnet-4-5"] = new JsonObject { ["id"] = "claude-sonnet-4-5", ["name"] = "Claude Sonnet", ["protocols"] = new JsonArray("anthropic") },
            },
        };
        var vscCtx = DirectCtx(
            "sk-ant-vsc",
            AuthSchemes.XApiKey,
            ApiProtocol.Anthropic,
            new Dictionary<ApiProtocol, string> { [ApiProtocol.Anthropic] = "https://api.anthropic.com/v1" },
            extras: vscExtras);
        var vsc = new VsCodeCopilotClientAdapter(home.Env, store);
        applier.Apply(vsc.PlanEnable(vscCtx));
        var vscJson = JsonNode.Parse(home.ReadFile(vsc.ConfigPaths()[0]))!.AsArray();
        var group = vscJson.First(n => n!["name"]?.GetValue<string>() == "Astra")!;
        var model = group["models"]!.AsArray()[0]!;
        Assert.Equal("https://api.anthropic.com/v1/messages", model["url"]!.GetValue<string>());
        Assert.Equal("messages", model["apiType"]!.GetValue<string>());
        Assert.Equal("sk-ant-vsc", model["requestHeaders"]!["x-api-key"]!.GetValue<string>());
        Assert.Null(model["requestHeaders"]!["Authorization"]);
    }
}
