using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Models;

using Astra.Clients.Config;
using Astra.Clients.Editing;

namespace Astra.Clients.Adapters;

/// <summary>
/// Octopus (AIDotNet/Octopus, a cross-platform Agentic Development Environment; Coexist). Managed model providers live in
/// <c>&lt;dataDir&gt;/providers.json</c> (<c>OCTOPUS_DATA_DIR</c> when set, else <c>~/.octopus</c> on macOS, Linux and Windows)
/// as elements of the <c>providers</c> array, and API keys are read through <c>FallbackSecretStore</c> — OS keychain first,
/// then <c>&lt;dataDir&gt;/secrets.json</c> under <c>"Octopus/providers/&lt;id&gt;"</c>.
/// <para>
/// Each Octopus provider speaks one wire protocol (<c>anthropic</c>, <c>openAIResponses</c>, <c>openAIChat</c> or <c>gemini</c>),
/// so bound models are grouped by their resolved protocol (<see cref="ClientAdapterBase.ModelProtocols"/>) into up to four
/// Astra-owned entries (<c>astra</c>, <c>astra-responses</c>, <c>astra-anthropic</c>, <c>astra-gemini</c>). Only protocols with
/// models are written (falling back to <c>astra</c> when the model list is empty), and previously written entries whose protocol
/// is no longer needed are removed along with their <c>secrets.json</c> keys. Existing user providers and pinned presets stay
/// untouched. Anthropic and Gemini take the gateway root (Octopus's materializers append the version path); OpenAI Chat and
/// Responses take <c>&lt;gateway&gt;/v1</c>.
/// </para>
/// </summary>
public sealed class OctopusClientAdapter(ClientEnvironment env, IClientConfigStateStore store)
    : ClientAdapterBase(env, store)
{
    public const string ProviderId = "astra";

    public const string SecretServiceName = "Octopus/providers";

    private const string ProvidersKey = "providers";

    /// <summary>The providers Astra writes, one per wire protocol: id, Octopus <c>protocol</c> enum name and display name.</summary>
    private static readonly (ApiProtocol Protocol, string Id, string WireProtocol, string Name)[] Providers =
    [
        (ApiProtocol.OpenAIChat, ProviderId, "openAIChat", "Astra"),
        (ApiProtocol.OpenAIResponses, ProviderId + "-responses", "openAIResponses", "Astra (Responses)"),
        (ApiProtocol.Anthropic, ProviderId + "-anthropic", "anthropic", "Astra (Anthropic)"),
        (ApiProtocol.Gemini, ProviderId + "-gemini", "gemini", "Astra (Gemini)"),
    ];

    private string DataDir =>
        Env.GetEnvironmentVariable("OCTOPUS_DATA_DIR")?.Trim() is { Length: > 0 } dir ? dir : Env.Combine(".octopus");

    private string ProvidersFile => Path.Combine(DataDir, "providers.json");

    private string SecretsFile => Path.Combine(DataDir, "secrets.json");

    private static string ProviderPath(string id) => $"{ProvidersKey}." + JsoncEditor.Selector(("id", id));

    private static string SecretPath(string id) => $"{SecretServiceName}/{id}";

    public override string Kind => ClientKinds.Octopus;

    public override ClientMode Mode => ClientMode.Coexist;

    public override ClientAvailability Availability => ClientAvailability.Available;

    public override ClientDetection Detect()
    {
        if (Env.FileExists(ProvidersFile)) return ClientDetection.Found(null, $"providers {ProvidersFile}");
        var settingsFile = Path.Combine(DataDir, "settings.json");
        if (Env.FileExists(settingsFile)) return ClientDetection.Found(null, $"settings {settingsFile}");
        if (Env.DirectoryExists(DataDir)) return ClientDetection.Found(null, $"data folder {DataDir}");
        if (Env.Os == "osx")
        {
            var app = Env.ApplicationDirectories.Select(a => Path.Combine(a, "Octopus.app")).FirstOrDefault(Env.DirectoryExists);
            if (app is not null) return ClientDetection.Found(null, $"application {app}");
        }
        var exe = Env.FindOnPath("octopus");
        return exe is not null
            ? ClientDetection.Found(null, $"executable {exe}")
            : ClientDetection.NotFound($"no {DataDir} and no octopus executable on PATH");
    }

    public override IReadOnlyList<string> ConfigPaths() => [ProvidersFile, SecretsFile];

    public override ConfigChangePlan PlanEnable(EnableContext ctx)
    {
        var providersFile = ProvidersFile;
        var secretsFile = SecretsFile;
        var protocols = ModelProtocols(ctx, ApiProtocol.OpenAIChat);
        var hints = ModelHints(ctx);
        var entries = ModelEntries(ctx);
        var changes = new List<ConfigChange>();

        foreach (var (protocol, id, wireProtocol, name) in Providers)
        {
            var own = entries.Where(e => protocols.GetValueOrDefault(e.Id, ApiProtocol.OpenAIChat) == protocol).ToList();
            var needed = own.Count > 0 || (entries.Count == 0 && protocol == ApiProtocol.OpenAIChat);
            var providerPath = ProviderPath(id);
            var secretPath = SecretPath(id);
            var beforeProvider = CurrentValue(providersFile, ConfigFileFormat.Json, providerPath);
            var beforeSecret = CurrentValue(secretsFile, ConfigFileFormat.Json, secretPath);

            if (!needed)
            {
                if (beforeProvider is not null && Store.Get(Kind, providersFile, providerPath) is not null)
                    changes.Add(new ConfigChange(providersFile, ConfigFileFormat.Json, providerPath, beforeProvider, null));
                if (beforeSecret is not null && Store.Get(Kind, secretsFile, secretPath) is not null)
                    changes.Add(new ConfigChange(secretsFile, ConfigFileFormat.Json, secretPath, beforeSecret, null));
                continue;
            }

            var models = new JsonArray();
            foreach (var (modelId, displayName) in own)
            {
                var model = new JsonObject { ["id"] = modelId };
                if (!string.IsNullOrWhiteSpace(displayName)) model["displayName"] = displayName;
                model["enabled"] = true;
                model["tier"] = "none";
                if (hints.TryGetValue(modelId, out var info)
                    && PositiveLong(info?["contextWindow"]) is { } context
                    && context <= int.MaxValue)
                {
                    model["contextWindow"] = (int)context;
                }
                models.AddNode(model);
            }

            var provider = new JsonObject
            {
                ["id"] = id,
                ["name"] = name,
                ["protocol"] = wireProtocol,
                ["baseUrl"] = protocol is ApiProtocol.Anthropic or ApiProtocol.Gemini ? ctx.RootUrlFor(protocol) : ctx.BaseUrlFor(protocol),
            };
            if (protocol == ApiProtocol.Anthropic)
                provider["authEnvPreference"] = ctx.Direct?.AuthScheme == AuthSchemes.XApiKey ? "ANTHROPIC_API_KEY" : "ANTHROPIC_AUTH_TOKEN";
            provider["headers"] = new JsonObject();
            provider["enabled"] = true;
            provider["isolateConfigDir"] = true;
            provider["allowRemoteTunnel"] = true;
            provider["source"] = "astra";
            provider["models"] = models;

            changes.Add(new ConfigChange(providersFile, ConfigFileFormat.Json, providerPath, beforeProvider, provider.ToJsonString()));
            changes.Add(new ConfigChange(secretsFile, ConfigFileFormat.Json, secretPath, beforeSecret, JsonString(ctx.LocalKey)));
        }

        return BuildPlan(changes);
    }

    public override ConfigChangePlan PlanDisable()
    {
        var changes = new List<ConfigChange>();
        foreach (var entry in Store.List(Kind))
        {
            if (CurrentValue(entry.FilePath, ConfigFileFormat.Json, entry.KeyPath) is { } current)
                changes.Add(new ConfigChange(entry.FilePath, ConfigFileFormat.Json, entry.KeyPath, current, null));
        }
        return BuildPlan(changes);
    }

    public override ConfigChangePlan PlanPurge() => PlanDisable();

    public override ClientStatus Inspect()
    {
        var detection = Detect();
        var enabled = Providers.Any(p => StillOurs(ProvidersFile, ConfigFileFormat.Json, ProviderPath(p.Id)));
        var warnings = new List<string>();
        if (enabled)
        {
            warnings.Add("Octopus reads providers.json at start-up: restart Octopus to see Astra's providers and models.");
            warnings.Add("API keys are written to secrets.json (Octopus's fallback secret store); if you saved a key for the same provider id in Octopus's UI, the OS keychain entry takes precedence.");
        }
        return BuildStatus(detection, enabled, warnings);
    }
}
