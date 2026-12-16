using Astra.Clients.Editing;
using Astra.Core;
using Astra.Core.Clients;

namespace Astra.Clients.Config;

/// <summary>Shared plumbing for client adapters: config file IO, plan building with diffs, and inspection.</summary>
public abstract class ClientAdapterBase : IClientAdapter
{
    protected ClientAdapterBase(ClientEnvironment env, IClientConfigStateStore store)
    {
        Env = env;
        Store = store;
    }

    protected ClientEnvironment Env { get; }

    protected IClientConfigStateStore Store { get; }

    public abstract string Kind { get; }

    public abstract ClientMode Mode { get; }

    public abstract ClientAvailability Availability { get; }

    public virtual string? UnavailableReason => null;

    public abstract ClientDetection Detect();

    public abstract IReadOnlyList<string> ConfigPaths();

    public abstract ConfigChangePlan PlanEnable(EnableContext ctx);

    public abstract ConfigChangePlan PlanDisable();

    public abstract ConfigChangePlan PlanPurge();

    public abstract ClientStatus Inspect();

    // ---------------------------------------------------------------- helpers for subclasses

    /// <summary>The primary config file path (first existing candidate, else the first candidate).</summary>
    protected string PrimaryConfigPath(IReadOnlyList<string> candidates) =>
        candidates.FirstOrDefault(Env.FileExists) ?? candidates[0];

    protected (string Text, bool Bom) ReadFile(string path) => Env.ReadTextWithBom(path) ?? ("", false);

    /// <summary>Set while <see cref="ChangesOnly"/> runs a plan on this thread.</summary>
    [ThreadStatic] private static bool t_changesOnly;

    /// <summary>
    /// Runs <paramref name="plan"/> (a call to an adapter's <c>Plan*</c> method) for its changes alone: <see cref="BuildPlan"/>
    /// then returns no diffs, so nothing re-reads, simulates and diffs the files. For callers that show no preview — the
    /// status card's staleness check runs on every <c>GET /api/clients</c>, which the tray polls, and the line diff of a
    /// 4,000-line config is a ~70 MB LCS table. Plans are built synchronously, so the flag stays on this thread.
    /// </summary>
    public static ConfigChangePlan ChangesOnly(Func<ConfigChangePlan> plan)
    {
        var outer = t_changesOnly;
        t_changesOnly = true;
        try
        {
            return plan();
        }
        finally
        {
            t_changesOnly = outer;
        }
    }

    /// <summary>Builds the plan and computes a unified diff per affected file by simulating the changes (no diffs inside <see cref="ChangesOnly"/>).</summary>
    protected ConfigChangePlan BuildPlan(IReadOnlyList<ConfigChange> changes)
    {
        if (t_changesOnly) return new ConfigChangePlan(Kind, changes, []);
        var diffs = new List<FileDiff>();
        var warnings = new List<string>();
        foreach (var group in changes.GroupBy(c => c.File))
        {
            var ops = ConfigEditorOps.Create(group.First().Format, ReadFile(group.Key).Text);
            var before = ops.Text;
            foreach (var change in group) ops.Apply(change, warnings);
            if (ops.Text != before)
                diffs.Add(new FileDiff(group.Key, DiffTool.Unified(group.Key, before, ops.Text)));
        }
        return new ConfigChangePlan(Kind, changes, diffs);
    }

    /// <summary>Current value of a key through the same machinery the applier uses.</summary>
    protected string? CurrentValue(string file, ConfigFileFormat format, string keyPath, ConfigChangeKind kind = ConfigChangeKind.Key)
    {
        var ops = ConfigEditorOps.Create(format, ReadFile(file).Text);
        return ops.Read(new ConfigChange(file, format, keyPath, null, null, kind));
    }

    /// <summary>TOML key paths that were recorded as table entries (subclasses with table entries override this).</summary>
    protected virtual bool IsTableKeyPath(string keyPath) => false;

    /// <summary>
    /// Keys the client itself rewrites in normal use (e.g. the model the user picks in its UI). A changed value there is
    /// not drift: it neither marks the client drifted nor stops Astra from keeping its other entries current. Restore
    /// still treats it like any edited value (left alone unless forced).
    /// </summary>
    protected virtual bool IsClientManagedKey(string file, string keyPath) => false;

    /// <summary>
    /// Whether the current value of a key (source text) is still what Astra wrote (<paramref name="appliedJson"/>). Exact by
    /// default; an adapter whose client rewrites parts of an Astra-owned value in normal use (NextCoWork normalises the
    /// models it lists) compares only the parts Astra owns, and hands the same comparison to restores through
    /// <see cref="ConfigChange.StillOurs"/>.
    /// </summary>
    protected virtual bool ValueStillOurs(string file, string keyPath, ConfigFileFormat format, string? current, string? appliedJson) =>
        ConfigValueCodec.EqualsValue(format, current, appliedJson);

    /// <summary>
    /// JSON config files the client reads with a strict JSON parser, where a comment or trailing comma (both fine for
    /// the editors here) stops the client from reading the file. <see cref="BuildStatus"/> reports those as repairs.
    /// </summary>
    protected virtual IEnumerable<string> StrictJsonFiles() => [];

    private List<ConfigRepair> FindRepairs()
    {
        var repairs = new List<ConfigRepair>();
        foreach (var file in StrictJsonFiles())
        {
            if (Env.ReadTextOrNull(file) is { } text && StrictJson.FindProblem(text) is { } found)
                repairs.Add(new ConfigRepair(file, found.Problem, found.Line));
        }
        return repairs;
    }

    /// <summary>The file format of a config file, derived from its name.</summary>
    protected static ConfigFileFormat FormatOfPath(string path) =>
        Path.GetFileName(path) is ".zshrc" or ".bashrc" or ".zprofile" or ".bash_profile" ? ConfigFileFormat.ShellBlock
        : path.EndsWith(".toml", StringComparison.OrdinalIgnoreCase) ? ConfigFileFormat.Toml
        : path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
            ? ConfigFileFormat.Yaml
        : path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase)
            ? ConfigFileFormat.Json
            : path.Contains(".env", StringComparison.Ordinal) ? ConfigFileFormat.Env
            : ConfigFileFormat.Json;

    /// <summary>
    /// The last drift comparison of each recorded key: the file's content hash and the recorded value it was made with.
    /// <see cref="BuildStatus"/> runs on every <c>GET /api/clients</c> (the tray polls it), and a recorded value can be
    /// megabytes (Codex's model catalog), so a key is compared again only once either side changed.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string File, string KeyPath), DriftCheck> _driftChecks = new();

    private sealed record DriftCheck(string? FileHash, string? Applied, bool Matches);

    /// <summary>Builds the status card: enabled as given, drifted keys from state comparisons.</summary>
    protected ClientStatus BuildStatus(ClientDetection detection, bool enabled, IReadOnlyList<string> warnings)
    {
        var drifted = new List<string>();
        var appliedKeys = new List<string>();
        var hashes = new Dictionary<string, string?>(StringComparer.Ordinal);
        var seen = new HashSet<(string File, string KeyPath)>();
        foreach (var entry in Store.List(Kind))
        {
            if (!hashes.TryGetValue(entry.FilePath, out var hash)) hashes[entry.FilePath] = hash = ClientEnvironment.ContentHash(entry.FilePath);
            var id = (entry.FilePath, entry.KeyPath);
            seen.Add(id);
            bool matches;
            if (_driftChecks.TryGetValue(id, out var last) && last.FileHash == hash && string.Equals(last.Applied, entry.AppliedValueJson, StringComparison.Ordinal))
            {
                matches = last.Matches;
            }
            else
            {
                var format = FormatOfPath(entry.FilePath);
                var kind = IsTableKeyPath(entry.KeyPath) ? ConfigChangeKind.Table : ConfigChangeKind.Key;
                var current = CurrentValue(entry.FilePath, format, entry.KeyPath, kind);
                matches = ValueStillOurs(entry.FilePath, entry.KeyPath, format, current, entry.AppliedValueJson);
                _driftChecks[id] = new DriftCheck(hash, entry.AppliedValueJson, matches);
            }
            if (matches) appliedKeys.Add(entry.KeyPath);
            else if (!IsClientManagedKey(entry.FilePath, entry.KeyPath)) drifted.Add(entry.KeyPath);
        }
        foreach (var gone in _driftChecks.Keys.Where(k => !seen.Contains(k)).ToList()) _driftChecks.TryRemove(gone, out _);
        return new ClientStatus
        {
            ClientKind = Kind,
            Detection = detection,
            Enabled = enabled,
            DriftedKeys = drifted,
            AppliedKeys = appliedKeys,
            Warnings = warnings,
            Repairs = FindRepairs(),
        };
    }

    /// <summary>Shorthand for a .NET string as JSON text.</summary>
    protected static string JsonString(string value) => Astra.Core.Json.EncodeString(value);

    /// <summary>
    /// The bound provider's models from the "models" extra (<c>{"…": {"id": …, "name": …}}</c>), in order and
    /// without duplicates; the selected model is appended when the list does not contain it.
    /// </summary>
    protected static IReadOnlyList<(string Id, string? Name)> ModelEntries(EnableContext ctx)
    {
        var result = new List<(string Id, string? Name)>();
        foreach (var (_, value) in ctx.ExtraObject("models") ?? new System.Text.Json.Nodes.JsonObject())
        {
            if (value is not System.Text.Json.Nodes.JsonObject m) continue;
            var id = (m["id"] as System.Text.Json.Nodes.JsonValue)?.TryGetValue(out string? s) == true ? s : null;
            if (string.IsNullOrEmpty(id) || result.Any(e => e.Id == id)) continue;
            var name = (m["name"] as System.Text.Json.Nodes.JsonValue)?.TryGetValue(out string? n) == true ? n : null;
            result.Add((id, string.IsNullOrEmpty(name) ? null : name));
        }
        if (!string.IsNullOrEmpty(ctx.Model) && result.All(e => e.Id != ctx.Model)) result.Add((ctx.Model, null));
        return result;
    }

    /// <summary>
    /// Per-model capability hints from the "models" extra (<c>contextWindow</c>, <c>maxOutputTokens</c>, <c>vision</c>,
    /// <c>reasoning</c>), keyed by model id; ids without hints are absent.
    /// </summary>
    protected static IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonObject> ModelHints(EnableContext ctx)
    {
        var hints = new Dictionary<string, System.Text.Json.Nodes.JsonObject>(StringComparer.Ordinal);
        foreach (var (_, value) in ctx.ExtraObject("models") ?? new System.Text.Json.Nodes.JsonObject())
        {
            if (value is System.Text.Json.Nodes.JsonObject m && (m["id"] as System.Text.Json.Nodes.JsonValue)?.TryGetValue(out string? id) == true
                && !string.IsNullOrEmpty(id))
                hints.TryAdd(id, m);
        }
        return hints;
    }

    /// <summary>
    /// The protocol each listed model (<see cref="ModelEntries"/>) is configured with: the user's choice for it (extras
    /// "protocolOverrides") when the client can speak it, else the first of its native protocols (the "protocols" hint,
    /// preferred first) the client can speak, else <paramref name="fallback"/> — the client's default, which the gateway
    /// translates. <paramref name="supported"/> defaults to <see cref="ClientProtocols.For"/> of this client;
    /// <paramref name="accepts"/> narrows it per model id where the client decides by the id (Crush sends only some ids
    /// over Responses).
    /// </summary>
    protected IReadOnlyDictionary<string, ApiProtocol> ModelProtocols(EnableContext ctx, ApiProtocol fallback,
        IReadOnlyList<ApiProtocol>? supported = null, Func<string, ApiProtocol, bool>? accepts = null)
    {
        var protocolsOfClient = supported ?? ClientProtocols.For(Kind);
        var directEndpoints = ctx.Direct?.Endpoints;
        var effectiveFallback = directEndpoints is not null && !directEndpoints.ContainsKey(fallback)
            ? ctx.Direct!.PrimaryProtocol
            : fallback;
        var hints = ModelHints(ctx);
        var overrides = ClientProtocols.Overrides(ctx.Extras);
        var result = new Dictionary<string, ApiProtocol>(StringComparer.Ordinal);
        foreach (var (id, _) in ModelEntries(ctx))
        {
            bool Usable(ApiProtocol p) =>
                protocolsOfClient.Contains(p)
                && (directEndpoints is null || directEndpoints.ContainsKey(p))
                && (accepts?.Invoke(id, p) ?? true);
            if (overrides.TryGetValue(id, out var chosen) && Usable(chosen))
            {
                result[id] = chosen;
                continue;
            }
            var native = hints.TryGetValue(id, out var info) && info["protocols"] is System.Text.Json.Nodes.JsonArray protocols
                ? protocols.Select(p => p is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out string? s) && ApiProtocols.TryParse(s, out var parsed) ? parsed : (ApiProtocol?)null)
                    .FirstOrDefault(p => p is { } value && Usable(value))
                : null;
            result[id] = native ?? (Usable(effectiveFallback) ? effectiveFallback : directEndpoints?.Keys.FirstOrDefault(Usable) ?? effectiveFallback);
        }
        return result;
    }

    /// <summary>A positive integer hint (e.g. <c>contextWindow</c>), or null when missing or not a positive number.</summary>
    protected internal static long? PositiveLong(System.Text.Json.Nodes.JsonNode? node) =>
        node is System.Text.Json.Nodes.JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
        && long.TryParse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var l) && l > 0 ? l : null;

    /// <summary>A boolean hint (e.g. <c>vision</c>), or null when missing or not a boolean.</summary>
    protected internal static bool? BoolHint(System.Text.Json.Nodes.JsonNode? node) =>
        node is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out bool b) ? b : null;

    /// <summary>True when Astra recorded a value for the key and the file still holds exactly that value (not edited since).</summary>
    protected bool StillOurs(string file, ConfigFileFormat format, string keyPath, ConfigChangeKind kind = ConfigChangeKind.Key)
    {
        var entry = Store.Get(Kind, file, keyPath);
        return entry is not null && ValueStillOurs(file, keyPath, format, CurrentValue(file, format, keyPath, kind), entry.AppliedValueJson);
    }

    /// <summary>The string a JSON value text holds, or null when it is absent or not a JSON string.</summary>
    protected static string? StringOf(string? jsonText)
    {
        if (jsonText is null) return null;
        try
        {
            return System.Text.Json.Nodes.JsonNode.Parse(jsonText) is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out string? s) ? s : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
