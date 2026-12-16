using System.Text.Json.Nodes;
using Astra.Clients.Editing;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Models;

using Astra.Clients.Config;

namespace Astra.Clients.Adapters;

/// <summary>
/// GitHub Copilot Chat in VS Code (Coexist): adds a bring-your-own-key "Custom Endpoint" model group to
/// <c>chatLanguageModels.json</c> in the VS Code user directory (macOS <c>~/Library/Application Support/Code/User</c>,
/// Windows <c>%APPDATA%\Code\User</c>, Linux <c>$XDG_CONFIG_HOME/Code/User</c>). The group
/// <c>{"name":"Astra","vendor":"customendpoint","apiType":"chat-completions","models":[…]}</c> lists the bound
/// provider's models (VS Code docs: "Add a custom endpoint model"). A model may override the group's <c>apiType</c>
/// (<c>chat-completions</c> | <c>responses</c> | <c>messages</c>), so each one names its native protocol and the matching
/// gateway URL — an explicit path in <c>url</c> wins over <c>apiType</c>, so the two always change together. Responses models
/// set <c>zeroDataRetentionEnabled</c>: Copilot then sends <c>store:false</c> and never a <c>previous_response_id</c>, which the
/// gateway cannot honour for an upstream that keeps no server-side state. The local key travels as a per-model <c>requestHeaders.Authorization</c>: the group-level <c>apiKey</c> is a
/// secret VS Code only resolves from its secret storage (a literal value in the file is read as a storage reference),
/// while a user-supplied Authorization header replaces the inferred one (verified against the Copilot Chat extension
/// bundled with VS Code). The file is a JSON array; the group is addressed with a selector
/// (<see cref="JsoncEditor.Selector"/>) and owned as a whole (<see cref="ConfigChangeKind.Table"/>), so the user's
/// other groups and the per-model "settings" VS Code stores inside our group never count as drift. Models are
/// picked in VS Code's model picker; Astra selects none. VS Code Insiders ("Code - Insiders") and VSCodium ("VSCodium") share the
/// code base and user-directory layout and are served by the same adapter through a <see cref="VsCodeFlavour"/>; VSCodium
/// ships without Copilot, which its card warns about.
/// </summary>
public sealed class VsCodeCopilotClientAdapter(ClientEnvironment env, IClientConfigStateStore store, VsCodeFlavour flavour)
    : ClientAdapterBase(env, store)
{
    /// <summary>VS Code (stable).</summary>
    public VsCodeCopilotClientAdapter(ClientEnvironment env, IClientConfigStateStore store)
        : this(env, store, VsCodeFlavour.Stable)
    {
    }

    public const string GroupName = "Astra";

    /// <summary>Context window and output limit used when the model catalog does not know them.</summary>
    public const long DefaultContextWindow = 128_000;

    public const long DefaultMaxOutputTokens = 16_384;

    private static readonly string GroupPath = JsoncEditor.Selector(("vendor", "customendpoint"), ("name", GroupName));

    private static readonly string[] ManagedKeys = ["apiType", "models"];

    private string UserDir => Env.Os switch
    {
        "osx" => Env.Combine("Library", "Application Support", flavour.UserDirName, "User"),
        "windows" => Path.Combine(
            Env.GetEnvironmentVariable("APPDATA") is { Length: > 0 } appData ? appData : Env.Combine("AppData", "Roaming"),
            flavour.UserDirName, "User"),
        _ => Path.Combine(
            Env.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg : Env.Combine(".config"),
            flavour.UserDirName, "User"),
    };

    private string ConfigFile => Path.Combine(UserDir, "chatLanguageModels.json");

    public override string Kind => flavour.Kind;

    public override ClientMode Mode => ClientMode.Coexist;

    public override ClientAvailability Availability => ClientAvailability.Available;

    public override ClientDetection Detect()
    {
        var dir = UserDir;
        if (Env.DirectoryExists(dir)) return ClientDetection.Found(null, $"config directory {dir}");
        var exe = Env.FindOnPath(flavour.Executable);
        return exe is not null ? ClientDetection.Found(null, $"executable {exe}") : ClientDetection.NotFound($"no {dir} and no {flavour.Executable} executable on PATH");
    }

    public override IReadOnlyList<string> ConfigPaths() => [ConfigFile];

    public override ConfigChangePlan PlanEnable(EnableContext ctx)
    {
        var file = ConfigFile;
        var changes = new List<ConfigChange>();
        if (CurrentValue(file, ConfigFileFormat.Json, GroupPath, ConfigChangeKind.Table) is null)
        {
            changes.Add(new ConfigChange(file, ConfigFileFormat.Json, GroupPath, null,
                new JsonObject { ["name"] = GroupName, ["vendor"] = "customendpoint" }.ToJsonString(), ConfigChangeKind.Table));
        }
        changes.Add(Key("apiType", JsonString("chat-completions")));
        changes.Add(Key("models", Models(ctx).ToJsonString()));
        return BuildPlan(changes);
    }

    public override ConfigChangePlan PlanDisable()
    {
        var file = ConfigFile;
        var changes = new List<ConfigChange>();
        foreach (var key in ManagedKeys)
        {
            var path = $"{GroupPath}.{key}";
            if (Store.Get(Kind, file, path) is null) continue;
            var current = CurrentValue(file, ConfigFileFormat.Json, path);
            if (current is not null) changes.Add(new ConfigChange(file, ConfigFileFormat.Json, path, current, null));
        }
        // The group Astra created goes last, together with whatever VS Code stored inside it.
        if (Store.Get(Kind, file, GroupPath) is { OriginalAbsent: true })
        {
            changes.Add(new ConfigChange(file, ConfigFileFormat.Json, GroupPath,
                CurrentValue(file, ConfigFileFormat.Json, GroupPath, ConfigChangeKind.Table), null, ConfigChangeKind.Table));
        }
        return BuildPlan(changes);
    }

    public override ConfigChangePlan PlanPurge() => PlanDisable();

    public override ClientStatus Inspect()
    {
        var detection = Detect();
        var path = $"{GroupPath}.models";
        var entry = Store.Get(Kind, ConfigFile, path);
        var enabled = entry is not null && ConfigValueCodec.EqualsValue(
            ConfigFileFormat.Json, CurrentValue(ConfigFile, ConfigFileFormat.Json, path), entry.AppliedValueJson);
        return BuildStatus(detection, enabled, flavour.Warning is null ? [] : [flavour.Warning]);
    }

    protected override bool IsTableKeyPath(string keyPath) => keyPath == GroupPath;

    private ConfigChange Key(string key, string valueJson)
    {
        var path = $"{GroupPath}.{key}";
        return new ConfigChange(ConfigFile, ConfigFileFormat.Json, path, CurrentValue(ConfigFile, ConfigFileFormat.Json, path), valueJson);
    }

    /// <summary>One Custom Endpoint model per bound model, with limits from the model catalog where known.</summary>
    private JsonArray Models(EnableContext ctx)
    {
        var protocols = ModelProtocols(ctx, ApiProtocol.OpenAIChat);
        var details = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (_, value) in ctx.ExtraObject("models") ?? new JsonObject())
        {
            if (value is JsonObject m && m["id"] is JsonValue id && id.TryGetValue(out string? s) && !string.IsNullOrEmpty(s))
                details.TryAdd(s, m);
        }

        var models = new JsonArray();
        foreach (var (id, name) in ModelEntries(ctx))
        {
            details.TryGetValue(id, out var info);
            var maxOutput = Long(info?["maxOutputTokens"]) ?? DefaultMaxOutputTokens;
            var context = Long(info?["contextWindow"]) ?? DefaultContextWindow;
            if (maxOutput >= context) maxOutput = Math.Max(1, context / 4);
            var protocol = protocols[id];
            var apiType = protocol switch
            {
                ApiProtocol.OpenAIResponses => "responses",
                ApiProtocol.Anthropic => "messages",
                _ => "chat-completions",
            };
            var headers = protocol == ApiProtocol.Anthropic && ctx.Direct?.AuthScheme == AuthSchemes.XApiKey
                ? new JsonObject { ["x-api-key"] = ctx.LocalKey }
                : new JsonObject { ["Authorization"] = "Bearer " + ctx.LocalKey };
            var model = new JsonObject
            {
                ["id"] = id,
                ["name"] = name ?? id,
                ["url"] = ctx.EndpointUrlFor(protocol),
                ["apiType"] = apiType,
                ["toolCalling"] = true,
                ["vision"] = Bool(info?["vision"]) ?? false,
                ["thinking"] = Bool(info?["reasoning"]) ?? false,
                ["maxInputTokens"] = context - maxOutput,
                ["maxOutputTokens"] = maxOutput,
                ["requestHeaders"] = headers,
            };
            if (protocol == ApiProtocol.OpenAIResponses) model["zeroDataRetentionEnabled"] = true;
            models.AddNode(model);
        }
        return models;
    }

    private static long? Long(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
        && long.TryParse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var l) && l > 0 ? l : null;

    private static bool? Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue(out bool b) ? b : null;
}

/// <summary>The VS Code build a <see cref="VsCodeCopilotClientAdapter"/> configures.</summary>
/// <param name="Kind">The client kind.</param>
/// <param name="UserDirName">The product's user-data directory name (<c>Code</c>, <c>Code - Insiders</c>, <c>VSCodium</c>).</param>
/// <param name="Executable">The command on PATH (<c>code</c>, <c>code-insiders</c>, <c>codium</c>).</param>
/// <param name="Warning">A prerequisite shown on the client card, or null.</param>
public sealed record VsCodeFlavour(string Kind, string UserDirName, string Executable, string? Warning = null)
{
    public static readonly VsCodeFlavour Stable = new(ClientKinds.VsCodeCopilot, "Code", "code");

    public static readonly VsCodeFlavour Insiders = new(ClientKinds.VsCodeInsiders, "Code - Insiders", "code-insiders");

    /// <summary>VSCodium disables Copilot and does not ship it (Copilot Chat is not on Open VSX); Astra only writes the endpoint file.</summary>
    public static readonly VsCodeFlavour VsCodium = new(ClientKinds.VsCodium, "VSCodium", "codium",
        "VSCodium ships without GitHub Copilot Chat: it needs \"chat.disableAIFeatures\": false, a custom product.json and a side-loaded "
        + "Copilot Chat extension before the Astra models appear (see VSCodium's docs/ext-github-copilot.md). Astra only writes the endpoint file.");
}
