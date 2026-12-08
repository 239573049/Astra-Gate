namespace Astra.Core.Clients;

/// <summary>Supported client kinds (fixed set shown in the client tabs).</summary>
public static class ClientKinds
{
    public const string Codex = "codex";
    public const string ClaudeCode = "claude-code";
    public const string GeminiCli = "gemini-cli";
    public const string OpenCode = "opencode";
    public const string ClaudeDesktop = "claude-desktop";
    public const string GrokBuild = "grok-build";
    public const string Pi = "pi";
    public const string HermesAgent = "hermes-agent";
    public const string MiniMaxCode = "minimax-code";
    public const string CopilotCli = "copilot-cli";
    public const string VsCodeCopilot = "vscode-copilot";
    public const string Crush = "crush";
    public const string QwenCode = "qwen-code";
    public const string Droid = "droid";
    public const string KimiCode = "kimi-code";
    public const string Zed = "zed";
    public const string VsCodeInsiders = "vscode-insiders";
    public const string VsCodium = "vscodium";
    public const string Omp = "omp";
    public const string MiMoCode = "mimo-code";
    public const string DeepSeekHarness = "deepseek-harness";
    public const string WorkBuddy = "workbuddy";
    public const string WorkBuddyAi = "workbuddy-ai";
    public const string MuseCode = "muse-code";
    public const string NextCoWork = "nextcowork";
    public const string Paseo = "paseo";
    public const string ZCode = "zcode";
    public const string TKCode = "tkcode";
    public const string OpenChamber = "openchamber";
    public const string DevEcoCode = "deveco-code";
    public const string StepCode = "stepcode";
    public const string Aside = "aside";
    public const string OmO = "omo";
    public const string PrimeAgent = "prime-agent";
    public const string Mu = "mu";
    public const string MothX = "mothx";
    public const string PenguinHarness = "penguin-harness";
    public const string AntigravityCli = "antigravity-cli";
    public const string Antigravity = "antigravity";
    public const string Dim = "dim";
    public const string CommandCode = "command-code";
    public const string Fx = "fx";
    public const string Goose = "goose";
    public const string ZooCode = "zoo-code";
    public const string JetBrainsAir = "jetbrains-air";
    public const string AirIde = "air-ide";
    public const string CopilotJetBrains = "copilot-jetbrains";
    public const string CodeBuddy = "codebuddy";
    public const string Qoder = "qoder";
    public const string QoderCn = "qoder-cn";
    public const string T3Code = "t3code";
    public const string Pencil = "pencil";
    public const string OpenPencil = "openpencil";
    public const string Raycast = "raycast";
    public const string Obsidian = "obsidian";
    public const string Reasonix = "reasonix";
    public const string Morph = "morph";
    public const string Jcode = "jcode";
    public const string Vibe = "vibe";
    public const string Empryo = "empryo";
    public const string Nanobot = "nanobot";
    public const string MiniQ = "miniq";
    public const string Paimon = "paimon";
    public const string Cline = "cline";
    public const string GrokApp = "grok-app";
    public const string AtomCode = "atomcode";
    public const string Snow = "snow";
    public const string Ante = "ante";
    public const string CraftAgents = "craft-agents";
    public const string TuanjieCowork = "tuanjie-cowork";
    public const string LiveAgent = "liveagent";
    public const string OpenMausBot = "openmausbot";
    public const string AstrBot = "astrbot";
    public const string QwenPaw = "qwenpaw";
    public const string OpenClaw = "openclaw";
    public const string OpenBot = "openbot";
    public const string Octopus = "octopus";

    public static readonly IReadOnlyList<string> All =
    [
        Codex, ClaudeCode, GeminiCli, OpenCode, ClaudeDesktop, GrokBuild, Pi, HermesAgent, MiniMaxCode, CopilotCli, VsCodeCopilot,
        Crush, QwenCode, Droid, KimiCode, Zed, VsCodeInsiders, VsCodium, Omp, MiMoCode,
        DeepSeekHarness, WorkBuddy, WorkBuddyAi, MuseCode, NextCoWork, Paseo, ZCode, TKCode,
        OpenChamber, DevEcoCode, StepCode, Aside, OmO, PrimeAgent, Mu, MothX, PenguinHarness, AntigravityCli, Antigravity, Dim, CommandCode, Fx, Goose,
        ZooCode, JetBrainsAir, AirIde, CopilotJetBrains, CodeBuddy, Qoder, QoderCn, T3Code, Pencil, OpenPencil, Raycast, Obsidian,
        Reasonix, Morph, Jcode, Vibe, Empryo, Nanobot, MiniQ, Paimon, Cline, GrokApp, AtomCode, Snow, Ante, CraftAgents, TuanjieCowork,
        LiveAgent, OpenMausBot, AstrBot, QwenPaw, OpenClaw, OpenBot, Octopus,
    ];

    /// <summary>
    /// Clients whose configuration lists the bound provider's models (kept current when that list changes). Muse Code
    /// writes no list, but takes its default model from it when none is selected (its model catalog needs one). Codex
    /// writes it only with its "modelCatalog" option (a <c>model_catalog_json</c> file). Grok Build and Hermes Agent write no
    /// list either, but configure their one model from the selected model's hints (its native protocol, Grok's context window).
    /// </summary>
    public static readonly IReadOnlyList<string> WithModelList =
    [
        OpenCode, Pi, MiniMaxCode, CopilotCli, VsCodeCopilot,
        Crush, QwenCode, Droid, KimiCode, Zed, VsCodeInsiders, VsCodium, Omp, MiMoCode, DeepSeekHarness, WorkBuddy, WorkBuddyAi, NextCoWork,
        Paseo, ZCode, TKCode, MuseCode, Codex, GrokBuild, HermesAgent,
        OpenChamber, DevEcoCode, StepCode, Aside, OmO, PrimeAgent, Mu, MothX, PenguinHarness, AntigravityCli, Antigravity, Dim, CommandCode, Fx, Goose,
        ZooCode, JetBrainsAir, AirIde, CopilotJetBrains, CodeBuddy, Qoder, QoderCn, T3Code, Pencil, OpenPencil, Raycast, Obsidian,
        Reasonix, Morph, Jcode, Vibe, Empryo, Nanobot, MiniQ, Paimon, Cline, GrokApp, AtomCode, Snow, Ante, CraftAgents, TuanjieCowork,
        LiveAgent, OpenMausBot, AstrBot, QwenPaw, OpenClaw, OpenBot, Octopus,
    ];

    /// <summary>The prefix of a client a plugin adds (a magpie agent plugin): "plugin-&lt;agent id&gt;".</summary>
    public const string PluginPrefix = "plugin-";

    /// <summary>Whether <paramref name="kind"/> is a client a plugin adds: "plugin-" and magpie's agent id rule.</summary>
    public static bool IsPluginKind(string kind) =>
        kind.StartsWith(PluginPrefix, StringComparison.Ordinal) && IsAgentId(kind.AsSpan(PluginPrefix.Length));

    /// <summary>The magpie agent id of a plugin client kind ("aider" of "plugin-aider").</summary>
    public static string AgentIdOf(string kind) => IsPluginKind(kind) ? kind[PluginPrefix.Length..] : kind;

    /// <summary>A built-in client kind, or a plugin's.</summary>
    public static bool IsKnown(string kind) => All.Contains(kind) || IsPluginKind(kind);

    /// <summary>Whether a client's configuration is written from the bound provider's model list: plugin clients' are
    /// (their connect is given the models).</summary>
    public static bool HasModelList(string kind) => WithModelList.Contains(kind) || IsPluginKind(kind);

    // magpie's agent id: ^[a-z0-9][a-z0-9._-]{0,63}$
    private static bool IsAgentId(ReadOnlySpan<char> id)
    {
        if (id.Length is 0 or > 64 || !(char.IsAsciiLetterLower(id[0]) || char.IsAsciiDigit(id[0]))) return false;
        foreach (var c in id)
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-')) return false;
        return true;
    }

    /// <summary>The inbound protocol each client speaks to the gateway.</summary>
    public static ApiProtocol ProtocolOf(string kind) => kind switch
    {
        Codex or GrokBuild or MuseCode or PenguinHarness or Morph => ApiProtocol.OpenAIResponses,
        ClaudeCode or ClaudeDesktop or Paseo or T3Code or OpenMausBot => ApiProtocol.Anthropic,
        GeminiCli or AntigravityCli or Antigravity => ApiProtocol.Gemini,
        _ => ApiProtocol.OpenAIChat,
    };
}

/// <summary>A client known to Astra (row of the <c>clients</c> table).</summary>
public sealed class ClientRecord
{
    public string Kind { get; set; } = "";
    public bool Enabled { get; set; }

    /// <summary>The token written into this client's configuration (as "&lt;token&gt;.&lt;kind&gt;"); null = the default token.</summary>
    public string? TokenId { get; set; }

    public string? SelectedModel { get; set; }

    /// <summary>Client-specific extras (Claude Code small model, Claude Desktop role map …) as JSON.</summary>
    public string? ExtraJson { get; set; }

    public DateTimeOffset? AppliedAt { get; set; }

    /// <summary>An independent copy (every member is an immutable value), for handing out cached rows.</summary>
    public ClientRecord Clone() => (ClientRecord)MemberwiseClone();
}

public sealed class ClientBinding
{
    /// <summary>An independent copy (every member is an immutable value), for handing out cached rows.</summary>
    public ClientBinding Clone() => (ClientBinding)MemberwiseClone();

    public string ClientKind { get; set; } = "";
    public string ProviderId { get; set; } = "";

    /// <summary>
    /// 0 = primary. A client may bind several providers: the gateway routes a request to the first one (lowest
    /// priority) that serves the requested model id — one of its enabled models, or its model mapping onto one
    /// (<c>Provider.ModelMap</c>) — else to the primary.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Pins a concrete subscription account of the bound provider; null = the provider's default
    /// (first active) account. Only meaningful for providers with scheme "oauth-subscription".
    /// </summary>
    public string? AccountId { get; set; }
}

/// <summary>
/// The original and applied value of one key Astra wrote into a client config file.
/// Values are JSON text; <see cref="OriginalAbsent"/> means the key did not exist before we wrote it.
/// </summary>
public sealed class ClientConfigStateEntry
{
    public string ClientKind { get; set; } = "";
    public string FilePath { get; set; } = "";

    /// <summary>Dotted key path inside the file, e.g. "env.ANTHROPIC_BASE_URL" or "model_providers.astra".</summary>
    public string KeyPath { get; set; } = "";

    public bool OriginalAbsent { get; set; }
    public string? OriginalValueJson { get; set; }
    public string? AppliedValueJson { get; set; }
    public DateTimeOffset AppliedAt { get; set; }
}

/// <summary>Persistence for <see cref="ClientConfigStateEntry"/> (implemented with Dapper in Astra.Data).</summary>
public interface IClientConfigStateStore
{
    IReadOnlyList<ClientConfigStateEntry> List(string clientKind);
    ClientConfigStateEntry? Get(string clientKind, string filePath, string keyPath);

    /// <summary>Insert or update by (client_kind, file_path, key_path).</summary>
    void Upsert(ClientConfigStateEntry entry);

    void Delete(string clientKind, string filePath, string keyPath);
    void DeleteAll(string clientKind);
}

/// <summary>Encrypts secrets at rest (API keys, gateway tokens). Implemented with ASP.NET DataProtection in the server.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}
