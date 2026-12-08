using System.Text.Json.Nodes;
using Astra.Clients.Adapters;
using Astra.Clients.Config;
using Astra.Clients.Install;
using Astra.Core;
using Astra.Core.Clients;

namespace Astra.Clients.Tests;

/// <summary>Octopus ADE client: per-protocol entries in providers.json + fallback secrets.json.</summary>
public class OctopusClientTests
{
    private readonly TestHome _home = new();
    private readonly InMemoryClientConfigStateStore _store = new();

    private string ProvidersFile => _home.File(".octopus", "providers.json");
    private string SecretsFile => _home.File(".octopus", "secrets.json");

    private static EnableContext MultiProtocolContext(string key = "astra-local-octopus") => TestGateway.Context(key, "claude-sonnet-4-5", new JsonObject
    {
        ["models"] = new JsonObject
        {
            ["m1"] = new JsonObject
            {
                ["id"] = "claude-sonnet-4-5",
                ["name"] = "Claude Sonnet 4.5",
                ["contextWindow"] = 200_000,
                ["protocols"] = new JsonArray("anthropic"),
            },
            ["m2"] = new JsonObject
            {
                ["id"] = "gpt-5.4",
                ["name"] = "GPT-5.4",
                ["contextWindow"] = 400_000,
                ["protocols"] = new JsonArray("openai-responses"),
            },
            ["m3"] = new JsonObject
            {
                ["id"] = "gemini-2.5-pro",
                ["name"] = "Gemini 2.5 Pro",
                ["contextWindow"] = 1_000_000,
                ["protocols"] = new JsonArray("gemini"),
            },
            ["m4"] = new JsonObject
            {
                ["id"] = "deepseek-chat",
                ["name"] = "DeepSeek Chat",
                ["contextWindow"] = 128_000,
                ["protocols"] = new JsonArray("openai-chat"),
            },
        },
    });

    [Fact]
    public void Enable_Writes_Per_Protocol_Providers_And_Secrets_And_Disable_Restores_Cleanly()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProvidersFile)!);
        var originalProviders = "{\n  \"version\": 1,\n  \"providers\": [\n    {\n      \"id\": \"user-custom\",\n      \"name\": \"My Provider\",\n      \"protocol\": \"anthropic\",\n      \"baseUrl\": \"https://api.example.com\",\n      \"enabled\": true,\n      \"models\": []\n    }\n  ],\n  \"pinnedPresets\": []\n}\n";
        File.WriteAllText(ProvidersFile, originalProviders);

        var adapter = new OctopusClientAdapter(_home.Env, _store);
        var applier = new ClientConfigApplier(_store, _home.Env, _home.BackupRoot);

        applier.Apply(adapter.PlanEnable(MultiProtocolContext()));

        var doc = JsonNode.Parse(_home.ReadFile(ProvidersFile))!;
        var providers = doc["providers"]!.AsArray();
        Assert.Equal(5, providers.Count);
        Assert.Equal("user-custom", (string?)providers[0]!["id"]);

        var chat = providers.Single(p => (string?)p!["id"] == "astra")!;
        Assert.Equal("openAIChat", (string?)chat["protocol"]);
        Assert.Equal(TestGateway.BaseUrl + "/v1", (string?)chat["baseUrl"]);
        Assert.Null(chat["authEnvPreference"]);
        Assert.Equal("deepseek-chat", (string?)chat["models"]![0]!["id"]);

        var responses = providers.Single(p => (string?)p!["id"] == "astra-responses")!;
        Assert.Equal("openAIResponses", (string?)responses["protocol"]);
        Assert.Equal(TestGateway.BaseUrl + "/v1", (string?)responses["baseUrl"]);
        Assert.Equal("gpt-5.4", (string?)responses["models"]![0]!["id"]);

        var anthropic = providers.Single(p => (string?)p!["id"] == "astra-anthropic")!;
        Assert.Equal("anthropic", (string?)anthropic["protocol"]);
        Assert.Equal(TestGateway.BaseUrl, (string?)anthropic["baseUrl"]);
        Assert.Equal("ANTHROPIC_AUTH_TOKEN", (string?)anthropic["authEnvPreference"]);
        Assert.Equal("claude-sonnet-4-5", (string?)anthropic["models"]![0]!["id"]);
        Assert.Equal(200_000, (int?)anthropic["models"]![0]!["contextWindow"]);

        var gemini = providers.Single(p => (string?)p!["id"] == "astra-gemini")!;
        Assert.Equal("gemini", (string?)gemini["protocol"]);
        Assert.Equal(TestGateway.BaseUrl, (string?)gemini["baseUrl"]);
        Assert.Equal("gemini-2.5-pro", (string?)gemini["models"]![0]!["id"]);

        var secrets = JsonNode.Parse(_home.ReadFile(SecretsFile))!.AsObject();
        Assert.Equal("astra-local-octopus", (string?)secrets["Octopus/providers/astra"]);
        Assert.Equal("astra-local-octopus", (string?)secrets["Octopus/providers/astra-responses"]);
        Assert.Equal("astra-local-octopus", (string?)secrets["Octopus/providers/astra-anthropic"]);
        Assert.Equal("astra-local-octopus", (string?)secrets["Octopus/providers/astra-gemini"]);

        var status = adapter.Inspect();
        Assert.True(status.Enabled);
        Assert.Empty(status.DriftedKeys);
        Assert.NotEmpty(status.Warnings);

        var report = applier.Disable(adapter.PlanDisable());
        Assert.False(report.HasDrift);
        Assert.Equal(originalProviders, _home.ReadFile(ProvidersFile));
        Assert.False(File.Exists(SecretsFile), "secrets.json Astra created should be removed once empty");
        Assert.False(adapter.Inspect().Enabled);
    }

    [Fact]
    public void Resync_Drops_Protocol_Providers_And_Secrets_That_No_Longer_Have_Models()
    {
        var adapter = new OctopusClientAdapter(_home.Env, _store);
        var applier = new ClientConfigApplier(_store, _home.Env, _home.BackupRoot);

        applier.Apply(adapter.PlanEnable(MultiProtocolContext()));

        var anthropicOnly = TestGateway.Context("astra-local-octopus", "claude-sonnet-4-5", new JsonObject
        {
            ["models"] = new JsonObject
            {
                ["m1"] = new JsonObject
                {
                    ["id"] = "claude-sonnet-4-5",
                    ["name"] = "Claude Sonnet 4.5",
                    ["protocols"] = new JsonArray("anthropic"),
                },
            },
        });
        applier.Apply(adapter.PlanEnable(anthropicOnly));

        var providers = JsonNode.Parse(_home.ReadFile(ProvidersFile))!["providers"]!.AsArray();
        Assert.Single(providers);
        Assert.Equal("astra-anthropic", (string?)providers[0]!["id"]);

        var secrets = JsonNode.Parse(_home.ReadFile(SecretsFile))!.AsObject();
        Assert.Single(secrets);
        Assert.Equal("astra-local-octopus", (string?)secrets["Octopus/providers/astra-anthropic"]);
        Assert.True(adapter.Inspect().Enabled);
    }

    [Fact]
    public void Empty_Model_List_Falls_Back_To_Default_OpenAIChat_Provider()
    {
        var adapter = new OctopusClientAdapter(_home.Env, _store);
        var applier = new ClientConfigApplier(_store, _home.Env, _home.BackupRoot);

        applier.Apply(adapter.PlanEnable(TestGateway.Context("astra-local-octopus")));

        var providers = JsonNode.Parse(_home.ReadFile(ProvidersFile))!["providers"]!.AsArray();
        Assert.Single(providers);
        Assert.Equal("astra", (string?)providers[0]!["id"]);
        Assert.Equal("openAIChat", (string?)providers[0]!["protocol"]);
        Assert.Empty(providers[0]!["models"]!.AsArray());
        Assert.True(adapter.Inspect().Enabled);

        applier.Disable(adapter.PlanDisable());
        Assert.False(File.Exists(ProvidersFile));
        Assert.False(File.Exists(SecretsFile));
    }

    [Fact]
    public void Respects_OctopusDataDir_And_Detects_Install_And_Catalog()
    {
        var customDir = _home.File("custom-octopus");
        _home.Variables["OCTOPUS_DATA_DIR"] = customDir;
        var adapter = new OctopusClientAdapter(_home.Env, _store);

        Assert.False(adapter.Detect().Detected);
        Directory.CreateDirectory(customDir);
        Assert.True(adapter.Detect().Detected);
        Assert.Equal(Path.Combine(customDir, "providers.json"), adapter.ConfigPaths()[0]);
        Assert.Equal(Path.Combine(customDir, "secrets.json"), adapter.ConfigPaths()[1]);
        Assert.Equal(ClientAvailability.Available, adapter.Availability);
        Assert.Equal(ClientMode.Coexist, adapter.Mode);
        Assert.Equal(4, ClientProtocols.For(ClientKinds.Octopus).Count);
        Assert.NotNull(ClientInstallCatalog.Get(ClientKinds.Octopus));
    }
}
