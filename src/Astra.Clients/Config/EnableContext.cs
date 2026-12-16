using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Core;
using Astra.Core.Clients;

namespace Astra.Clients.Config;

/// <summary>
/// Direct-provider connection info when Astra writes a configured provider's own endpoints and credentials
/// directly into a client's config (bypassing Astra's gateway). Null in gateway mode.
/// </summary>
public sealed class DirectConnection
{
    public required string ProviderId { get; init; }
    public required string ProviderName { get; init; }
    public required string AuthScheme { get; init; }
    public required ApiProtocol PrimaryProtocol { get; init; }
    public required IReadOnlyDictionary<ApiProtocol, string> Endpoints { get; init; }
}

/// <summary>The parameters an enable operation writes into a client's configuration.</summary>
public sealed class EnableContext
{
    public const string DefaultGatewayBaseUrl = "http://127.0.0.1:17321";

    /// <summary>Gateway base URL, e.g. "http://127.0.0.1:17321" (no trailing slash).</summary>
    public required string GatewayBaseUrl { get; init; }

    /// <summary>This client's local gateway key ("astra-&lt;client&gt;-&lt;random&gt;"), or the direct provider's key in direct mode.</summary>
    public required string LocalKey { get; init; }

    /// <summary>Optional model to write into the client configuration.</summary>
    public string? Model { get; init; }

    /// <summary>Direct-provider connection target when connection mode is "direct"; null in Astra gateway mode.</summary>
    public DirectConnection? Direct { get; init; }

    /// <summary>
    /// Versioned base URL for <paramref name="protocol"/> (e.g. <c>…/v1</c> for OpenAI, <c>…/v1beta</c> for Gemini,
    /// <c>…/v1</c> for Anthropic SDKs that append <c>/messages</c>). In gateway mode this is identical to
    /// <c>GatewayBaseUrl.TrimEnd('/') + "/v1"</c> (or <c>"/v1beta"</c>).
    /// </summary>
    public string BaseUrlFor(ApiProtocol protocol)
    {
        if (Direct is null)
        {
            var root = GatewayBaseUrl.TrimEnd('/');
            return protocol == ApiProtocol.Gemini ? root + "/v1beta" : root + "/v1";
        }
        return ClientDirectSupport.BaseUrlFor(protocol, DirectEndpointFor(protocol));
    }

    /// <summary>
    /// SDK root URL for <paramref name="protocol"/> when the client's SDK appends its own version path
    /// (<c>/v1/messages</c> for Anthropic, <c>/v1beta/models/…</c> for Gemini, <c>/v1/…</c> for Paseo Codex).
    /// In gateway mode this is <c>GatewayBaseUrl.TrimEnd('/')</c>.
    /// </summary>
    public string RootUrlFor(ApiProtocol protocol)
    {
        if (Direct is null) return GatewayBaseUrl.TrimEnd('/');
        return ClientDirectSupport.RootUrlFor(protocol, DirectEndpointFor(protocol));
    }

    /// <summary>Full request endpoint URL (<c>…/chat/completions</c>, <c>…/responses</c>, <c>…/messages</c>).</summary>
    public string EndpointUrlFor(ApiProtocol protocol)
    {
        var baseUrl = BaseUrlFor(protocol);
        return protocol switch
        {
            ApiProtocol.OpenAIResponses => baseUrl + "/responses",
            ApiProtocol.Anthropic => baseUrl + "/messages",
            _ => baseUrl + "/chat/completions",
        };
    }

    private string DirectEndpointFor(ApiProtocol protocol)
    {
        if (Direct is null) return GatewayBaseUrl.TrimEnd('/');
        if (Direct.Endpoints.TryGetValue(protocol, out var exact)) return exact;
        if (Direct.Endpoints.TryGetValue(Direct.PrimaryProtocol, out var primary)) return primary;
        return Direct.Endpoints.Values.FirstOrDefault() ?? GatewayBaseUrl.TrimEnd('/');
    }

    /// <summary>
    /// Client-specific extras (JSON object). Known keys: claude-code "models" ({"&lt;env var&gt;": "&lt;model&gt;"},
    /// typically <c>ANTHROPIC_MODEL</c> and the <c>ANTHROPIC_DEFAULT_*_MODEL</c> tiers — see
    /// <c>ClaudeCodeModels.Slots</c>; an empty slot is never written) and the older single-key "smallFastModel";
    /// claude-desktop "roleMap" ({"sonnet":…,"opus":…,"haiku":…}); opencode, pi, minimax-code, copilot-cli and
    /// vscode-copilot and every other client in <c>ClientKinds.WithModelList</c> (crush, qwen-code, droid, kimi-code, zed,
    /// vscode-insiders, vscodium, omp, mimo-code, deepseek-harness, workbuddy, workbuddy-ai, nextcowork, paseo, codex) "models" ({"…": {"id":…,"name":…, optional "contextWindow", "maxOutputTokens",
    /// "vision", "reasoning", "pdf", "protocols"}}, the bound provider's enabled models; "protocols" lists the protocol ids
    /// the gateway passes the model through in untranslated, preferred first) and "protocolOverrides" ({"&lt;model&gt;":
    /// "&lt;protocol id&gt;"}, the user's per-model choices — see <c>ClientProtocols</c> and <c>ClientAdapterBase.ModelProtocols</c>).
    /// </summary>
    public JsonObject? Extras { get; init; }

    /// <summary>
    /// Model ids known to have a context window below 1M. Claude Code's "context1m" option leaves these without the
    /// <c>[1m]</c> suffix; models whose window is unknown are assumed to accept it. Computed per request, never persisted.
    /// </summary>
    public IReadOnlySet<string>? ModelsWithoutContext1M { get; init; }

    /// <summary>Returns a string extra value, or null.</summary>
    public string? ExtraString(string name)
    {
        if (Extras is null) return null;
        return Extras.TryGetPropertyValue(name, out var node) && node is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    }

    /// <summary>Returns a nested JSON object extra value, or null.</summary>
    public JsonObject? ExtraObject(string name)
    {
        if (Extras is null) return null;
        return Extras.TryGetPropertyValue(name, out var node) && node is JsonObject o ? o : null;
    }
}

/// <summary>The file format of one client configuration file.</summary>
public enum ConfigFileFormat
{
    Toml,
    Json,
    Env,

    /// <summary>YAML block mapping; values are exchanged as JSON text, like <see cref="Json"/>.</summary>
    Yaml,

    /// <summary>
    /// POSIX shell rc file: one Astra-managed <c># &gt;&gt;&gt; astra &lt;id&gt; &gt;&gt;&gt;</c> block. The key path is the block id; the
    /// value is the block body, exchanged like <see cref="Env"/> (raw text, JSON-quoted in plans and state).
    /// </summary>
    ShellBlock,
}

/// <summary>Whether a config change targets a plain key or a whole container (TOML table, owned JSON element).</summary>
public enum ConfigChangeKind
{
    Key,

    /// <summary>
    /// The key path names a container Astra creates and owns as a whole: a TOML table header such as
    /// [model_providers.astra], or a JSON array element such as a VS Code model group. Reads as "true"/null.
    /// </summary>
    Table,
}

/// <summary>One key (or table) Astra plans to write, restore or remove in one client config file.</summary>
public sealed class ConfigChange
{
    /// <param name="file">Absolute path of the config file.</param>
    /// <param name="format">File format.</param>
    /// <param name="keyPath">Dotted key path inside the file, e.g. "env.ANTHROPIC_BASE_URL".</param>
    /// <param name="before">Value before the change as JSON text, or null when absent. For TOML/.env this is the JSON-encoded raw source text of the value; for JSON and YAML it is the JSON value text itself.</param>
    /// <param name="after">Value after the change (same encoding), or null to remove the key.</param>
    public ConfigChange(string file, ConfigFileFormat format, string keyPath, string? before, string? after,
        ConfigChangeKind kind = ConfigChangeKind.Key)
    {
        File = file;
        Format = format;
        KeyPath = keyPath;
        Before = before;
        After = after;
        Kind = kind;
    }

    public string File { get; }
    public ConfigFileFormat Format { get; }
    public string KeyPath { get; }
    public ConfigChangeKind Kind { get; }
    public string? Before { get; }
    public string? After { get; }

    /// <summary>
    /// How a restore decides that the current value (first argument, source text) is still what Astra wrote (second, the
    /// recorded JSON): null compares them exactly. An adapter whose client rewrites parts of an Astra-owned value in normal
    /// use passes a comparison that looks only at the parts Astra owns (see <c>ClientAdapterBase.ValueStillOurs</c>).
    /// </summary>
    public Func<string?, string?, bool>? StillOurs { get; init; }

    public override string ToString() => $"{Path.GetFileName(File)}:{KeyPath}: {Before ?? "<absent>"} -> {After ?? "<absent>"}";
}

/// <summary>A per-file unified diff for the UI change preview.</summary>
public sealed record FileDiff(string File, string UnifiedDiff);

/// <summary>The complete, human-reviewable set of file modifications for an enable/disable/purge.</summary>
public sealed class ConfigChangePlan
{
    public ConfigChangePlan(string clientKind, IReadOnlyList<ConfigChange> changes, IReadOnlyList<FileDiff> diffs)
    {
        ClientKind = clientKind;
        Changes = changes;
        Diffs = diffs;
    }

    public string ClientKind { get; }

    public IReadOnlyList<ConfigChange> Changes { get; }

    /// <summary>One unified diff per affected file, computed against the current file contents.</summary>
    public IReadOnlyList<FileDiff> Diffs { get; }

    public IEnumerable<IGrouping<string, ConfigChange>> ByFile => Changes.GroupBy(c => c.File);

    public bool IsEmpty => Changes.Count == 0;
}
