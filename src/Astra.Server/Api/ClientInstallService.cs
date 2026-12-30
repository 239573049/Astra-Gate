using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Astra.Clients.Config;
using Astra.Clients.Install;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Server.Hosting;

namespace Astra.Server.Api;






/// <summary>
/// Client versions, update checks, installs and uninstalls. Installed versions come from <c>&lt;command&gt; --version</c>
/// (VS Code's extensions.json, the app bundle for Claude Desktop), cached per executable fingerprint so listing
/// clients does not spawn processes every time. Latest versions come from the npm registry the user's npm uses or
/// the client's own feed (only on <see cref="CheckUpdatesAsync"/>, never while listing). Installs, updates and
/// uninstalls run one at a time, with commands taken only from <see cref="ClientInstallCatalog"/>; output is kept in memory for
/// the UI to poll.
/// </summary>
public sealed partial class ClientInstallService(ClientEnvironment env, IHttpClientFactory http, ILogger<ClientInstallService> logger)
    : IDisposable
{
    public const string HttpClientName = "client-updates";

    /// <summary>Latest versions older than this are re-fetched by a non-forced check.</summary>
    private static readonly TimeSpan LatestTtl = TimeSpan.FromHours(6);

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);
    /// <summary>Cached probes older than this are refreshed in the background (and still served meanwhile).</summary>
    private static readonly TimeSpan ProbeTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan JobTimeout = TimeSpan.FromMinutes(15);
    private const int MaxLogLines = 2000;

    private readonly ConcurrentDictionary<string, (string Fingerprint, string? Version, DateTimeOffset At)> _probes = new();

    /// <summary>
    /// How long a PATH lookup (where a command's copies are, where npm is) is reused. Listing the clients looks up every
    /// client's command in every search directory — about 2,000 stats, ~50 ms, and the desktop tray lists them every
    /// 10 s; a command installed outside Astra shows up within this, one installed through Astra at once (jobs clear it).
    /// </summary>
    private static readonly TimeSpan LookupTtl = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<string, (IReadOnlyList<string> Found, DateTimeOffset At)> _lookups = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lock> _probeLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _refreshing = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LatestEntry> _latest = new();
    private readonly SemaphoreSlim _checkMutex = new(1, 1);
    private readonly Lock _jobLock = new();
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private readonly Lock _npmLock = new();
    private Job? _running;
    private (string NpmPath, string? Root, DateTimeOffset At)? _npm;
    private bool _npmRefreshing;

    private sealed record LatestEntry(string? Version, DateTimeOffset CheckedAt, string? Error);

    // ------------------------------------------------------------------ state

    /// <summary>Install state of every client (probes run in parallel; cached probes cost one stat each).</summary>
    public async Task<IReadOnlyDictionary<string, ClientInstallDto>> DescribeAllAsync(CancellationToken ct)
    {
        // Threads of their own, not the pool's: a probe blocks on the login shell and on version commands, whose output is read on
        // pool threads. On the pool the probes took every thread and waited for each other, and the server answered nobody for up to a minute.
        var tasks = ClientInstallCatalog.All.Select(spec => Task.Factory.StartNew(() => (spec.Kind, Dto: Describe(spec)), ct,
            TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToList();
        var result = new Dictionary<string, ClientInstallDto>(StringComparer.Ordinal);
        foreach (var (kind, dto) in await Task.WhenAll(tasks)) result[kind] = dto;
        return result;
    }

    /// <summary>Install state of one client; null for a client Astra has no install spec for.</summary>
    public ClientInstallDto? Describe(string kind) =>
        ClientInstallCatalog.Get(kind) is { } spec ? Describe(spec) : null;

    private ClientInstallDto Describe(ClientInstallSpec spec)
    {
        var (state, version) = Inspect(spec);
        var plan = ClientInstallPlanner.Plan(spec, state, env.Os);
        var latest = _latest.GetValueOrDefault(spec.Kind);
        var updateAvailable = state.Installed && version is not null && ClientVersions.IsNewer(latest?.Version, version);
        var others = OtherCopies(spec, state, version);
        // The latest version is already installed, just behind the copy that runs: updating again would change
        // nothing the terminal sees (the "updated, but still the old version" loop). The fix is PATH, not another run.
        if (updateAvailable && others.Any(c => c.Newer && !ClientVersions.IsNewer(latest!.Version, c.Version)))
            plan = plan with { Update = null, UpdateVia = null, Blocker = "shadowed" };
        bool busy;
        lock (_jobLock) busy = _running?.Kind == spec.Kind;
        // Admin rights only matter for the npm command that is on offer right now (an update, else an uninstall, of an
        // installed client — both write the same directories).
        var npmCommand = state.Installed
            ? ClientInstallPlanner.NpmCommand(spec, plan, "update") ?? ClientInstallPlanner.NpmCommand(spec, plan, "uninstall")
            : ClientInstallPlanner.NpmCommand(spec, plan, "install");
        var needsAdmin = npmCommand is not null && !NpmWritable(spec, state);
        return new ClientInstallDto(
            MethodName(spec.Method), spec.Package, spec.HomepageUrl, state.Installed, state.ExecutablePath, version,
            latest?.Version, latest?.CheckedAt, latest?.Error, updateAvailable,
            plan.Install?.Display, plan.Update?.Display, plan.UpdateVia, plan.Blocker, busy,
            needsAdmin, npmCommand is not null && Elevator() is not null, needsAdmin ? AdminFixCommand(spec, state) : null,
            others, NotOnTerminalPath(state), plan.Uninstall?.Display);
    }

    /// <summary>
    /// <c>sudo chown -R "$(whoami)" &lt;global node_modules&gt; &lt;bin&gt;</c>: hands npm's global directories back to the
    /// user once, so later installs and updates run without administrator rights.
    /// </summary>
    private string? AdminFixCommand(ClientInstallSpec spec, ClientToolState state)
    {
        if (TargetNpmRoot(spec, state) is not { } root) return null;
        var dirs = new[] { root, NpmBinDirectory(root) }.OfType<string>().Where(Directory.Exists).Select(ClientElevation.ShellQuote);
        return $"sudo chown -R \"$(whoami)\" {string.Join(' ', dirs)}";
    }

    private static string MethodName(ClientInstallMethod method) => method switch
    {
        ClientInstallMethod.Npm => "npm",
        ClientInstallMethod.VsCodeExtension => "vscode-extension",
        ClientInstallMethod.Script => "script",
        _ => "manual",
    };

    /// <summary>What is on the machine for this client, plus its installed version.</summary>
    private (ClientToolState State, string? Version) Inspect(ClientInstallSpec spec)
    {
        switch (spec.Kind)
        {
            case ClientKinds.ClaudeDesktop:
                return InspectClaudeDesktop();
            case ClientKinds.Zed when InspectMacApp("Zed.app") is { } zed:
                return zed;
            case ClientKinds.ZCode:
                return InspectMacApp("ZCode.app") ?? (new ClientToolState(false), null);
            case ClientKinds.TKCode:
                return InspectMacApp("TKCode.app") ?? (new ClientToolState(false), null);
            case ClientKinds.VsCodeCopilot:
            {
                var code = env.FindTool("code", VsCodeBinDirectories());
                var extensions = Path.Combine(env.GetEnvironmentVariable("VSCODE_EXTENSIONS") is { Length: > 0 } d ? d : env.Combine(".vscode", "extensions"),
                    "extensions.json");
                // A user-installed copy wins; otherwise recent VS Code ships Copilot Chat built in (which cannot be uninstalled).
                var userVersion = ClientVersions.VsCodeExtensionVersion(env.ReadTextOrNull(extensions), spec.Package!);
                var extensionVersion = userVersion ?? (code is null ? null : BuiltInExtensionVersion(code, "copilot", spec.Package!));
                return (new ClientToolState(extensionVersion is not null, code, BuiltIn: userVersion is null && extensionVersion is not null), extensionVersion);
            }
        }

        var npm = NpmInfo();
        var exe = Copies(spec, npm.Root).FirstOrDefault();
        var resolved = exe is null ? null : ResolveLinks(exe);
        var version = exe is null ? null : ProbeVersion(exe, resolved!);
        // Every catalogued client prints its version for --version; a command that does not is a placeholder (e.g.
        // VS Code's "copilot" shim, which says the CLI is missing, offers to install it and exits 0).
        var installed = version is not null;
        var packagePresent = spec.Package is not null && npm.Root is not null
                             && Directory.Exists(Path.Combine(npm.Root, spec.Package.Replace('/', Path.DirectorySeparatorChar)));
        return (new ClientToolState(installed, installed ? exe : null, installed ? resolved : null, npm.Path, npm.Root, packagePresent), version);
    }

    /// <summary>
    /// Every copy of the client's command, in the order a terminal finds them (login-shell PATH first, see
    /// <see cref="ClientEnvironment.ToolSearchPath"/>), plus npm's global bin directory. The first one is what runs.
    /// </summary>
    private IReadOnlyList<string> Copies(ClientInstallSpec spec, string? npmRoot)
    {
        if (spec.Executable is null) return [];
        string[] extra = NpmBinDirectory(npmRoot) is { } npmBin ? [npmBin] : [];
        return Lookup($"copies|{spec.Executable}|{string.Join('|', extra)}|{spec.Kind}", () =>
        {
            var copies = env.FindAllTools(spec.Executable, extra);
            // Some Linux packages ship Zed's command as "zeditor".
            return copies.Count == 0 && spec.Kind == ClientKinds.Zed ? env.FindAllTools("zeditor") : copies;
        });
    }

    /// <summary>A PATH lookup, reused for <see cref="LookupTtl"/>.</summary>
    private IReadOnlyList<string> Lookup(string key, Func<IReadOnlyList<string>> find)
    {
        var now = DateTimeOffset.UtcNow;
        if (_lookups.TryGetValue(key, out var hit) && now - hit.At < LookupTtl) return hit.Found;
        var found = find();
        _lookups[key] = (found, now);
        return found;
    }

    /// <summary>
    /// Copies of the client other than the one that runs, with their versions (placeholders without a version and
    /// links to the running copy are left out). A newer copy here means an install or update went somewhere the
    /// terminal does not look first — the classic "updated, but still the old version".
    /// </summary>
    private List<ClientCopyDto> OtherCopies(ClientInstallSpec spec, ClientToolState state, string? runningVersion)
    {
        if (!state.Installed || spec.Method == ClientInstallMethod.VsCodeExtension) return [];
        var result = new List<ClientCopyDto>();
        foreach (var path in Copies(spec, state.NpmGlobalRoot).Skip(1))
        {
            var resolved = ResolveLinks(path);
            if (resolved == state.ResolvedPath) continue;
            if (ProbeVersion(path, resolved) is { } version) result.Add(new ClientCopyDto(path, version, ClientVersions.IsNewer(version, runningVersion)));
        }
        return result;
    }

    /// <summary>
    /// The running copy sits in a directory the user's terminal does not search (it was found only through npm's bin
    /// directory or Astra's extra directories). Unknown — false — when the login-shell PATH could not be read.
    /// </summary>
    private bool NotOnTerminalPath(ClientToolState state)
    {
        var shellPath = env.LoginShellPath();
        return state.ExecutablePath is { } exe && shellPath.Count > 0 && !shellPath.Contains(Path.GetDirectoryName(exe));
    }

    /// <summary>
    /// Version of an extension bundled with VS Code itself: <c>&lt;app&gt;/extensions/&lt;folder&gt;</c> next to the
    /// <c>bin</c> directory of the <c>code</c> command (macOS), or <c>&lt;install&gt;/resources/app/extensions</c> (Windows / Linux).
    /// </summary>
    private string? BuiltInExtensionVersion(string code, string folder, string extensionId)
    {
        if (Path.GetDirectoryName(Path.GetDirectoryName(ResolveLinks(code))) is not { } root) return null;
        foreach (var extensions in new[] { Path.Combine(root, "extensions"), Path.Combine(root, "resources", "app", "extensions") })
        {
            var version = ClientVersions.PackageJsonVersion(env.ReadTextOrNull(Path.Combine(extensions, folder, "package.json")), extensionId);
            if (version is not null) return version;
        }
        return null;
    }

    private (ClientToolState, string?) InspectClaudeDesktop()
    {
        if (env.Os == "osx")
        {
            foreach (var apps in env.ApplicationDirectories)
            {
                var plist = Path.Combine(apps, "Claude.app", "Contents", "Info.plist");
                if (!File.Exists(plist)) continue;
                return (new ClientToolState(true, Path.Combine(apps, "Claude.app")), ClientVersions.PlistShortVersion(env.ReadTextOrNull(plist)));
            }
        }
        else if (env.Os == "windows")
        {
            // Squirrel layout: %LOCALAPPDATA%\AnthropicClaude\app-<version>\claude.exe
            foreach (var apps in env.ApplicationDirectories)
            {
                var root = Path.Combine(apps, "AnthropicClaude");
                if (!Directory.Exists(root)) continue;
                var newest = Directory.GetDirectories(root, "app-*").Select(d => Path.GetFileName(d)[4..])
                    .Aggregate((string?)null, (best, v) => best is null || ClientVersions.IsNewer(v, best) ? v : best);
                if (newest is not null) return (new ClientToolState(true, root), newest);
            }
        }
        return (new ClientToolState(false), null);
    }

    /// <summary>
    /// A macOS app bundle (Zed, ZCode, TKCode; version from its Info.plist); null when absent and on other systems, where Zed's
    /// <c>zed --version</c> is probed and ZCode and TKCode have no version Astra can read.
    /// </summary>
    private (ClientToolState, string?)? InspectMacApp(string bundle)
    {
        if (env.Os != "osx") return null;
        foreach (var apps in env.ApplicationDirectories)
        {
            var plist = Path.Combine(apps, bundle, "Contents", "Info.plist");
            if (!File.Exists(plist)) continue;
            return (new ClientToolState(true, Path.Combine(apps, bundle)), ClientVersions.PlistShortVersion(env.ReadTextOrNull(plist)));
        }
        return null;
    }

    private string[] VsCodeBinDirectories() => env.Os == "osx"
        ? env.ApplicationDirectories.Select(a => Path.Combine(a, "Visual Studio Code.app", "Contents", "Resources", "app", "bin")).ToArray()
        : [];

    /// <summary>
    /// <c>&lt;command&gt; --version</c>, cached per executable path until it changes (size or mtime of the resolved
    /// file). Past <see cref="ProbeTtl"/> the cached version is still returned and a background probe refreshes it — a
    /// wrapper script (like a ~/.local/bin launcher) does not change when the copy it starts is updated, but listing
    /// clients must not wait on a process. Null unless the command exits with 0 and prints a version (an error such
    /// as "requires node 18.0.0" must not read as the client's version).
    /// </summary>
    private string? ProbeVersion(string exe, string resolved)
    {
        var fingerprint = Fingerprint(exe, resolved);
        if (_probes.TryGetValue(exe, out var cached) && cached.Fingerprint == fingerprint)
        {
            if (DateTimeOffset.UtcNow - cached.At >= ProbeTtl && _refreshing.TryAdd(exe, 0))
                _ = Task.Run(() =>
                {
                    try { RunProbe(exe, fingerprint); }
                    finally { _refreshing.TryRemove(exe, out _); }
                });
            return cached.Version;
        }
        // The startup warm-up and a first listing can ask at the same time: one probe per executable.
        lock (_probeLocks.GetOrAdd(exe, _ => new Lock()))
        {
            if (_probes.TryGetValue(exe, out cached) && cached.Fingerprint == fingerprint) return cached.Version;
            return RunProbe(exe, fingerprint);
        }
    }

    private string? RunProbe(string exe, string fingerprint)
    {
        string? version = null;
        try
        {
            var (exit, output) = RunCapture(new ToolCommand(exe, ["--version"]), ProbeTimeout);
            if (exit == 0) version = ClientVersions.Parse(output);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            logger.LogDebug(ex, "版本探测失败：{Exe}", exe);
        }
        _probes[exe] = (fingerprint, version, DateTimeOffset.UtcNow);
        return version;
    }

    private static string Fingerprint(string exe, string resolved)
    {
        var info = new FileInfo(resolved);
        return info.Exists ? $"{exe}|{resolved}|{info.Length}|{info.LastWriteTimeUtc.Ticks}" : exe;
    }

    private static string ResolveLinks(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(path);
        }
        catch (IOException)
        {
            return path;
        }
    }

    /// <summary>
    /// npm and its global root (<c>npm root -g</c>, cached until npm moves; past <see cref="ProbeTtl"/> the cached root
    /// is returned while a background run refreshes it).
    /// </summary>
    private (string? Path, string? Root) NpmInfo()
    {
        var npm = Lookup("npm", () => env.FindTool("npm") is { } found ? [found] : []).FirstOrDefault();
        if (npm is null) return (null, null);
        // Listing describes every client in parallel; only one of them should spawn npm on a cold cache.
        lock (_npmLock)
        {
            if (_npm is { } c && c.NpmPath == npm)
            {
                if (DateTimeOffset.UtcNow - c.At >= ProbeTtl && !_npmRefreshing)
                {
                    _npmRefreshing = true;
                    _ = Task.Run(() =>
                    {
                        var fresh = NpmRoot(npm);
                        lock (_npmLock)
                        {
                            _npm = (npm, fresh, DateTimeOffset.UtcNow);
                            _npmRefreshing = false;
                        }
                    });
                }
                return (npm, c.Root);
            }
            var root = NpmRoot(npm);
            _npm = (npm, root, DateTimeOffset.UtcNow);
            return (npm, root);
        }
    }

    private string? NpmRoot(string npm)
    {
        try
        {
            var (exit, output) = RunCapture(new ToolCommand(npm, ["root", "-g"]), TimeSpan.FromSeconds(15));
            var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(Path.IsPathRooted);
            return exit == 0 ? line : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            logger.LogDebug(ex, "npm root -g 失败");
            return null;
        }
    }

    /// <summary>Where npm puts global commands: <c>&lt;prefix&gt;/bin</c> on macOS / Linux, the prefix itself on Windows.</summary>
    private string? NpmBinDirectory(string? root)
    {
        if (root is null || Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)) is not { } parent) return null;
        if (env.Os == "windows") return parent; // <prefix>\node_modules
        return Path.GetDirectoryName(parent) is { } prefix ? Path.Combine(prefix, "bin") : null; // <prefix>/lib/node_modules
    }

    // ------------------------------------------------------------------ administrator rights

    /// <summary>
    /// Whether the current user can write every directory the npm command touches (see
    /// <see cref="ClientElevation.NpmWriteTargets"/>). Directories that do not exist yet are skipped (npm creates
    /// them inside a parent that is checked). Results are cached for 30 seconds — listing runs this per client.
    /// </summary>
    private bool NpmWritable(ClientInstallSpec spec, ClientToolState state)
    {
        if (env.Os == "windows" || TargetNpmRoot(spec, state) is not { } root) return true;
        return ClientElevation.NpmWriteTargets(spec, root, NpmBinDirectory(root)).Where(Directory.Exists).All(DirectoryWritable);
    }

    /// <summary>
    /// The global node_modules the npm command writes: for an update of a copy installed under another prefix
    /// (see <see cref="ClientInstallPlanner.InstalledNpmPrefix"/>) that prefix's, otherwise npm's current one.
    /// </summary>
    private string? TargetNpmRoot(ClientInstallSpec spec, ClientToolState state) =>
        state.Installed && !ClientInstallPlanner.IsNpmManaged(spec, state, env.Os)
                        && ClientInstallPlanner.InstalledNpmPrefix(spec, state, env.Os) is { } prefix
            ? Path.Combine(prefix, "lib", "node_modules")
            : state.NpmGlobalRoot;

    private readonly ConcurrentDictionary<string, (bool Writable, DateTimeOffset At)> _writable = new();

    /// <summary>Tries to create (and immediately delete) a file: the only check that also honours ACLs and read-only mounts.</summary>
    private bool DirectoryWritable(string dir)
    {
        if (_writable.TryGetValue(dir, out var cached) && DateTimeOffset.UtcNow - cached.At < TimeSpan.FromSeconds(30)) return cached.Writable;
        bool writable;
        try
        {
            using (new FileStream(Path.Combine(dir, $".astra-write-test-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write,
                       FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            writable = true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            writable = false;
        }
        _writable[dir] = (writable, DateTimeOffset.UtcNow);
        return writable;
    }

    /// <summary>osascript (macOS) or pkexec (Linux) — whatever shows the system's administrator prompt; null when neither is usable.</summary>
    private string? Elevator() => env.Os switch
    {
        "osx" => ClientElevation.MacOsascript(env.Os),
        "linux" => env.FindTool("pkexec", "/usr/bin"),
        _ => null,
    };

    /// <summary>The npm command run as root, with the environment npm needs spelled out (the elevated shell starts empty).</summary>
    private ToolCommand? Elevate(ToolCommand npm, ClientToolState state, string kind)
    {
        var environment = new List<KeyValuePair<string, string>>
        {
            new("PATH", string.Join(Path.PathSeparator, env.ToolSearchPath(ExtraPathFor(state)).Concat(["/usr/bin", "/bin", "/usr/sbin", "/sbin"]).Distinct())),
            new("NO_COLOR", "1"),
            new("npm_config_fund", "false"),
            new("npm_config_audit", "false"),
            new("npm_config_update_notifier", "false"),
            new("npm_config_progress", "false"),
            // Root's npm must not write into ~/.npm (it would leave root-owned files the user's npm then trips over),
            // and it would not read the user's ~/.npmrc, so the registry is passed along.
            new("npm_config_cache", ClientElevation.RootNpmCache),
            new("npm_config_registry", NpmRegistry()),
        };
        // The root shell starts without the user's environment: pass the proxy explicitly — the inherited
        // variables when the server has them, otherwise the system proxy (or the one chosen in settings).
        if (SystemProxy.Mode == SystemProxy.ModeSystem)
            environment.AddRange(ProxyVariables.Select(v => (v, env.GetEnvironmentVariable(v)))
                .Where(p => p.Item2 is { Length: > 0 }).Select(p => new KeyValuePair<string, string>(p.v, p.Item2!)));
        environment.AddRange(ProxyEnvironment());
        var name = ClientInstallCatalog.Get(kind) is { } spec ? spec.Executable ?? kind : kind;
        return ClientElevation.Wrap(npm, env.Os, Elevator(), environment, $"Astra 需要管理员权限来安装、更新或卸载 {name}（npm 全局目录属于系统管理员）。");
    }

    // ------------------------------------------------------------------ update check

    /// <summary>
    /// Fetches the latest version of every npm-installed client from the registry npm itself uses, and of
    /// script-installed clients from their <see cref="ClientInstallSpec.LatestUrl"/>. Without
    /// <paramref name="force"/>, versions fetched within the last six hours are kept. Failures are recorded per client.
    /// </summary>
    public async Task CheckUpdatesAsync(bool force, CancellationToken ct)
    {
        await _checkMutex.WaitAsync(ct);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var registry = NpmRegistry();
            var due = ClientInstallCatalog.All
                .Where(s => LatestUrl(s, registry) is not null)
                .Where(s => force || !_latest.TryGetValue(s.Kind, out var e) || now - e.CheckedAt > LatestTtl)
                .ToList();
            await Task.WhenAll(due.Select(async spec =>
            {
                try
                {
                    _latest[spec.Kind] = new LatestEntry(await FetchLatestAsync(LatestUrl(spec, registry)!, ct), DateTimeOffset.UtcNow, null);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
                {
                    if (ct.IsCancellationRequested) throw;
                    logger.LogWarning("客户端更新检查失败（{Package}）：{Error}", spec.Package, ex.Message);
                    var previous = _latest.GetValueOrDefault(spec.Kind)?.Version;
                    _latest[spec.Kind] = new LatestEntry(previous, DateTimeOffset.UtcNow, ex.Message);
                }
            }));
        }
        finally
        {
            _checkMutex.Release();
        }
    }

    /// <summary>Where the newest version of a client is published: the npm registry, the spec's feed, or nowhere.</summary>
    private static string? LatestUrl(ClientInstallSpec spec, string registry) => spec.Method switch
    {
        // Scoped names keep their "@" and encode the slash ("@openai%2fcodex"), which every registry accepts.
        ClientInstallMethod.Npm => $"{registry.TrimEnd('/')}/{spec.Package!.Replace("/", "%2f")}/latest",
        _ => spec.LatestUrl,
    };

    private async Task<string> FetchLatestAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd($"Astra/{ServerOptions.Version}");
        req.Headers.Accept.ParseAdd("application/json");
        using var resp = await http.CreateClient(HttpClientName).SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var doc = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
        // npm answers {"version": …}; a GitHub releases feed answers {"tag_name": "v…"}.
        foreach (var field in new[] { "version", "tag_name" })
        {
            if ((doc?[field] as JsonValue)?.TryGetValue(out string? v) == true && !string.IsNullOrWhiteSpace(v)) return v;
        }
        throw new InvalidOperationException("registry response has no version");
    }

    /// <summary>
    /// The registry npm would install from: <c>npm_config_registry</c>, else the <c>registry=</c> line of
    /// <c>~/.npmrc</c>, else the public registry. Only that one line is read — .npmrc may hold auth tokens.
    /// </summary>
    private string NpmRegistry()
    {
        foreach (var name in new[] { "npm_config_registry", "NPM_CONFIG_REGISTRY" })
            if (env.GetEnvironmentVariable(name) is { Length: > 0 } fromEnv && IsHttpUrl(fromEnv)) return fromEnv;
        var npmrc = env.ReadTextOrNull(env.Combine(".npmrc"));
        if (npmrc is not null && RegistryLine().Match(npmrc) is { Success: true } m && IsHttpUrl(m.Groups[1].Value)) return m.Groups[1].Value;
        return "https://registry.npmjs.org";
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    [GeneratedRegex(@"^\s*registry\s*=\s*(\S+)\s*$", RegexOptions.Multiline)]
    private static partial Regex RegistryLine();

    // ------------------------------------------------------------------ install / update jobs

    /// <summary>
    /// Starts an install, update or uninstall. Only one runs at a time; the command comes from the planner. With
    /// <paramref name="elevated"/> the npm command runs with administrator rights (system prompt); other commands
    /// are never elevated. <paramref name="prelude"/> lines open the job's log (what was done before the command,
    /// e.g. the config restore <see cref="ClientService.UninstallAsync"/> runs first).
    /// </summary>
    public ClientInstallJobDto Start(string kind, string? action, bool elevated = false, IReadOnlyList<string>? prelude = null)
    {
        var (spec, state, previousVersion, command) = Prepare(kind, action, elevated);
        Job job;
        lock (_jobLock)
        {
            ThrowIfBusy();
            job = new Job(kind, action!, command, elevated);
            _jobs[kind] = job;
            _running = job;
        }
        foreach (var line in prelude ?? []) job.Append(line);
        _ = Task.Run(() => RunJobAsync(job, state, spec, previousVersion));
        return job.ToDto();
    }

    /// <summary>
    /// Throws the error <see cref="Start"/> would throw for this request (unknown client, nothing to run, another job
    /// running), without starting anything — so a caller can check before doing work the job depends on.
    /// </summary>
    public void EnsureCanStart(string kind, string? action, bool elevated = false)
    {
        Prepare(kind, action, elevated);
        lock (_jobLock) ThrowIfBusy();
    }

    private void ThrowIfBusy()
    {
        if (_running is { } busy)
            throw new AdminApiException(409, $"正在{ActionLabel(busy.Action)} {busy.Kind}，请等它完成");
    }

    private static string ActionLabel(string action) => action switch
    {
        "install" => "安装",
        "uninstall" => "卸载",
        _ => "更新",
    };

    /// <summary>The planned command for a request, or the 4xx explaining why there is none.</summary>
    private (ClientInstallSpec Spec, ClientToolState State, string? PreviousVersion, ToolCommand Command) Prepare(string kind, string? action, bool elevated)
    {
        var spec = ClientInstallCatalog.Get(kind) ?? (ClientKinds.IsKnown(kind)
            ? throw new AdminApiException(409, "该客户端暂不支持在 Astra 中安装")
            : throw new AdminApiException(404, "Unknown client kind"));
        if (action is not ("install" or "update" or "uninstall"))
            throw new AdminApiException(400, "action must be \"install\", \"update\" or \"uninstall\"");
        if (spec.Method == ClientInstallMethod.Manual)
            throw new AdminApiException(409, action == "uninstall" ? $"该客户端需要手动卸载：{spec.HomepageUrl}" : $"该客户端需要手动安装：{spec.HomepageUrl}");
        var (state, previousVersion) = Inspect(spec);
        var plan = ClientInstallPlanner.Plan(spec, state, env.Os);
        var command = action switch { "install" => plan.Install, "update" => plan.Update, _ => plan.Uninstall };
        if (command is null)
            throw new AdminApiException(409, action == "uninstall" ? UninstallUnavailable(spec, state) : plan.Blocker switch
            {
                "npm-missing" => "没有找到 npm，请先安装 Node.js",
                "vscode-missing" => "没有找到 VS Code 的 code 命令",
                "script-missing" => $"这里没有可用的安装脚本，请手动安装：{spec.HomepageUrl}",
                "external-install" => $"{state.ExecutablePath} 不是通过 npm 安装的，请用原来的方式更新",
                _ => action == "install" ? "客户端已经安装" : "客户端尚未安装",
            });
        if (elevated)
        {
            if (ClientInstallPlanner.NpmCommand(spec, plan, action) is null)
                throw new AdminApiException(409, "只有 npm 安装、更新和卸载可以使用管理员权限运行");
            command = Elevate(command, state, kind)
                      ?? throw new AdminApiException(409, $"这里无法弹出管理员授权，请在终端运行：sudo {command.Display}");
        }
        return (spec, state, previousVersion, command);
    }

    /// <summary>Why Astra will not uninstall this client (see <see cref="ClientInstallPlan.Uninstall"/>).</summary>
    private static string UninstallUnavailable(ClientInstallSpec spec, ClientToolState state)
    {
        if (!state.Installed) return "客户端尚未安装";
        if (spec.Method == ClientInstallMethod.Script) return $"该客户端由官方安装脚本安装，请按官方说明卸载：{spec.HomepageUrl}";
        if (spec.Method == ClientInstallMethod.VsCodeExtension)
            return state.BuiltIn ? "这个扩展是 VS Code 自带的，无法单独卸载" : "没有找到 VS Code 的 code 命令";
        if (state.NpmPath is null) return "没有找到 npm，请先安装 Node.js";
        return $"{state.ExecutablePath} 不是通过 npm 安装的，请用原来的方式卸载";
    }

    /// <summary>The current or last job of a client; 404 when there was none since the server started.</summary>
    public ClientInstallJobDto Get(string kind)
    {
        lock (_jobLock)
            return _jobs.TryGetValue(kind, out var job) ? job.ToDto() : throw new AdminApiException(404, "No install job");
    }

    public ClientInstallJobDto Cancel(string kind)
    {
        Job job;
        lock (_jobLock)
            job = _jobs.TryGetValue(kind, out var j) ? j : throw new AdminApiException(404, "No install job");
        // The elevated command runs as root under osascript / pkexec; killing our side would not stop it.
        if (job.Elevated && job.State == "running") throw new AdminApiException(409, "以管理员权限运行的命令无法中途停止，请等它结束");
        job.Cancel();
        return job.ToDto();
    }

    private async Task RunJobAsync(Job job, ClientToolState state, ClientInstallSpec spec, string? previousVersion)
    {
        job.Append($"$ {job.Command.Display}");
        if (job.Elevated)
        {
            job.Append(env.Os == "osx"
                ? "正在请求管理员权限，请在系统弹出的授权框中输入密码。以管理员身份运行时，输出会在命令结束后一次显示。"
                : "正在请求管理员权限，请在系统弹出的授权框中确认。");
        }
        try
        {
            using var process = CreateProcess(job.Command, ExtraPathFor(state));
            // npm is silent until it finishes (progress is off); its request lines show where a slow or stuck run is waiting.
            // Set here, not in CreateProcess: the version and root probes read their output.
            process.StartInfo.Environment["npm_config_loglevel"] = "http";
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) job.Append(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) job.Append(e.Data); };
            process.Start();
            process.StandardInput.Close(); // installers must never wait on a prompt
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            job.Attach(process);
            using var timeout = new CancellationTokenSource(JobTimeout);
            using var heartbeat = new CancellationTokenSource();
            // An elevated run shows its output only when it ends, so silence there is expected.
            if (!job.Elevated) _ = Task.Run(() => SilenceNoticesAsync(job, heartbeat.Token));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                job.Kill();
                job.Finish("failed", null, "timeout");
                return;
            }
            finally
            {
                heartbeat.Cancel();
            }
            process.WaitForExit(); // flush the async output readers
            var exit = process.ExitCode;
            if (job.Cancelled) job.Finish("cancelled", exit, null);
            else if (exit == 0) job.Finish("succeeded", exit, VerifyOutcome(job, spec, previousVersion));
            else job.Finish("failed", exit, FailureHint(job, exit));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            job.Append(ex.Message);
            job.Finish("failed", null, null);
        }
        finally
        {
            _probes.Clear();
            _npm = null;
            _lookups.Clear();
            _writable.Clear();
            lock (_jobLock) if (_running == job) _running = null;
            logger.LogInformation("客户端{Action}结束：{Kind} {State}", job.Action, job.Kind, job.State);
        }
    }

    private static readonly TimeSpan SilenceNotice = TimeSpan.FromSeconds(30);

    /// <summary>
    /// While a run prints nothing, says so in its log every <see cref="SilenceNotice"/> — a dialog stuck on "running…" with an empty
    /// log looks the same as a hung one (issue #32). The notice is not output: it does not restart the silence.
    /// </summary>
    private static async Task SilenceNoticesAsync(Job job, CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(SilenceNotice);
            while (await timer.WaitForNextTickAsync(ct))
            {
                var silent = job.SinceLastOutput;
                if (silent >= SilenceNotice)
                    job.Notice($"仍在运行…已 {(int)silent.TotalSeconds} 秒没有新输出，可能在等待网络或代理；需要时可点“停止”。");
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Known causes of a failed run: the administrator prompt was dismissed (osascript error -128; pkexec exits 126),
    /// or npm could not write its global directories.
    /// </summary>
    private string? FailureHint(Job job, int exit)
    {
        if (job.Elevated && ((env.Os == "osx" && job.LogContains("(-128)")) || (env.Os == "linux" && exit == 126))) return "admin-cancelled";
        return job.LogContains("EACCES") || job.LogContains("EPERM") ? "permission-denied" : null;
    }

    /// <summary>
    /// After a run that exited 0, checks what the user will actually run — a command can succeed and change nothing
    /// visible (e.g. <c>claude update</c> installs into ~/.npm-global while ~/.local/bin/claude keeps launching the
    /// old copy). Explains in the log and returns a hint: "shadowed" (a newer copy exists behind the one that runs),
    /// "unchanged" (an update left the version as it was), "not-on-path" (installed, but the terminal's PATH does not
    /// include its directory); null when the result is what was asked for. Only for clients with a command.
    /// </summary>
    private string? VerifyOutcome(Job job, ClientInstallSpec spec, string? previousVersion)
    {
        if (job.Action == "uninstall") return VerifyUninstall(job, spec);
        if (spec.Executable is not { } name || spec.Method == ClientInstallMethod.VsCodeExtension) return null;
        _probes.Clear();
        _npm = null;
        _lookups.Clear();
        env.RefreshLoginShellPath();
        var (state, version) = Inspect(spec);
        var newer = OtherCopies(spec, state, version).Where(c => c.Newer).MaxBy(c => c.Version, VersionComparer);
        if (!state.Installed)
        {
            job.Append("");
            job.Append($"注意：命令执行成功，但没有找到可运行的 {name}。");
            return "not-on-path";
        }
        if (job.Action == "update" && !ClientVersions.IsNewer(version, previousVersion))
        {
            job.Append("");
            if (newer is not null)
            {
                job.Append($"注意：命令执行成功，但终端里运行的 {name} 仍是 {state.ExecutablePath}（{version}）。");
                job.Append($"新版本 {newer.Version} 装在了 {newer.Path}，它在 PATH 中排在后面，或者不在 PATH 里。");
                job.Append($"把 {Path.GetDirectoryName(newer.Path)} 放到 PATH 最前面，或删掉旧的 {state.ExecutablePath}，就会用上新版本。");
                return "shadowed";
            }
            job.Append($"注意：命令执行成功，但 {name} 的版本仍是 {version}。");
            return "unchanged";
        }
        if (NotOnTerminalPath(state))
        {
            var dir = Path.GetDirectoryName(state.ExecutablePath!);
            job.Append("");
            job.Append($"注意：{name} 装在了 {dir}，但终端的 PATH 里没有这个目录，需要把它加入 PATH 才能在终端直接运行 {name}。");
            return "not-on-path";
        }
        return null;
    }

    /// <summary>
    /// After an uninstall that exited 0: "still-installed" when the client can still be found (another copy on PATH,
    /// installed some other way — the user removes that one as they installed it); null when it is gone.
    /// </summary>
    private string? VerifyUninstall(Job job, ClientInstallSpec spec)
    {
        _probes.Clear();
        _npm = null;
        _lookups.Clear();
        var (state, version) = Inspect(spec);
        if (!state.Installed) return null;
        job.Append("");
        job.Append(spec.Method == ClientInstallMethod.VsCodeExtension
            ? $"注意：命令执行成功，但 VS Code 仍然报告已安装 {spec.Package}（{version}）。"
            : $"注意：命令执行成功，但仍然找到了 {spec.Executable}：{state.ExecutablePath}（{version}）。它不是这次卸载的 npm 包，请用安装它的方式删除。");
        return "still-installed";
    }

    private static readonly Comparer<string?> VersionComparer =
        Comparer<string?>.Create((a, b) => ClientVersions.IsNewer(a, b) ? 1 : ClientVersions.IsNewer(b, a) ? -1 : 0);

    /// <summary>npm's own directory (node usually sits next to it) goes on the child's PATH, so npm finds node.</summary>
    private static string[] ExtraPathFor(ClientToolState state) =>
        state.NpmPath is { } npm && Path.GetDirectoryName(npm) is { } dir ? [dir] : [];

    // ------------------------------------------------------------------ processes

    private Process CreateProcess(ToolCommand command, string[] extraPath)
    {
        var info = new ProcessStartInfo(command.FileName)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (Directory.Exists(env.HomeDirectory)) info.WorkingDirectory = env.HomeDirectory;
        foreach (var argument in command.Arguments) info.ArgumentList.Add(argument);
        info.Environment["PATH"] = string.Join(Path.PathSeparator, env.ToolSearchPath(extraPath));
        info.Environment["NO_COLOR"] = "1";
        info.Environment["npm_config_fund"] = "false";
        info.Environment["npm_config_audit"] = "false";
        info.Environment["npm_config_update_notifier"] = "false";
        info.Environment["npm_config_progress"] = "false";
        foreach (var (key, value) in ProxyEnvironment()) info.Environment[key] = value;
        return new Process { StartInfo = info };
    }

    private static readonly string[] ProxyVariables = ["HTTPS_PROXY", "https_proxy", "HTTP_PROXY", "http_proxy", "ALL_PROXY", "all_proxy"];

    /// <summary>
    /// The system proxy as environment variables for child processes. npm and the clients' own updaters (Node)
    /// only read HTTPS_PROXY / HTTP_PROXY, never the macOS / Windows proxy settings, and a server started by the
    /// desktop app has none of those variables — without this, "claude update" and npm installs cannot reach the
    /// registry behind a proxy even though Astra's own update check (which uses <see cref="SystemProxy"/>) can.
    /// Nothing is added when the server already has proxy variables (the child inherits them) or there is no proxy; otherwise the
    /// proxy variables of the user's login shell come before the system proxy (a terminal's npm uses those).
    /// A proxy chosen in settings overrides inherited variables: "custom" sets them, "direct" blanks them.
    /// </summary>
    private List<KeyValuePair<string, string>> ProxyEnvironment()
    {
        if (SystemProxy.Mode == SystemProxy.ModeDirect)
            return [.. ProxyVariables.Select(v => new KeyValuePair<string, string>(v, ""))];
        if (SystemProxy.CustomForChildren is var (url, bypass))
        {
            var noProxy = string.Join(',', new[] { "localhost", "127.0.0.1", "::1" }
                .Concat((bypass ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
            return [.. ProxyVariables.Select(v => new KeyValuePair<string, string>(v, url)), new("NO_PROXY", noProxy), new("no_proxy", noProxy)];
        }
        if (ProxyVariables.Any(v => env.GetEnvironmentVariable(v) is { Length: > 0 })) return [];
        // What the user's terminal has: the same npm command works there, and a server the desktop app started has none of it.
        if (env.LoginShellProxy() is { Count: > 0 } fromShell) return [.. fromShell.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value))];
        if (SystemProxy.ProxyUrlFor(new Uri(NpmRegistry())) is not { } proxy) return [];
        var result = ProxyVariables.Take(4).Select(v => new KeyValuePair<string, string>(v, proxy)).ToList();
        if (env.GetEnvironmentVariable("NO_PROXY") is not { Length: > 0 } && env.GetEnvironmentVariable("no_proxy") is not { Length: > 0 })
        {
            result.Add(new("NO_PROXY", "localhost,127.0.0.1,::1"));
            result.Add(new("no_proxy", "localhost,127.0.0.1,::1"));
        }
        return result;
    }

    /// <summary>Runs a short read-only command (version probe, npm root) and returns its exit code and combined output.</summary>
    private (int Exit, string Output) RunCapture(ToolCommand command, TimeSpan timeout)
    {
        using var process = CreateProcess(command, []);
        process.Start();
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            return (-1, "");
        }
        return (process.ExitCode, stdout.GetAwaiter().GetResult() + "\n" + stderr.GetAwaiter().GetResult());
    }

    public void Dispose()
    {
        lock (_jobLock) _running?.Kill();
        _checkMutex.Dispose();
    }

    /// <summary>One install / update / uninstall run; the log is bounded and every member is thread-safe.</summary>
    private sealed partial class Job(string kind, string action, ToolCommand command, bool elevated)
    {
        private readonly Lock _lock = new();
        private readonly List<string> _log = [];
        private Process? _process;

        public string Kind { get; } = kind;
        public string Action { get; } = action;
        public ToolCommand Command { get; } = command;
        public bool Elevated { get; } = elevated;
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
        public string State { get; private set; } = "running";
        public bool Cancelled { get; private set; }
        private DateTimeOffset? _finishedAt;
        private int? _exitCode;
        private string? _hint;

        [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]")]
        private static partial Regex Ansi();

        private DateTimeOffset _lastOutput = DateTimeOffset.UtcNow;

        public void Append(string line)
        {
            lock (_lock) _lastOutput = DateTimeOffset.UtcNow;
            Add(line);
        }

        /// <summary>A line from Astra itself: it goes in the log without counting as output.</summary>
        public void Notice(string line) => Add(line);

        /// <summary>How long since the run last printed a line (or since it started).</summary>
        public TimeSpan SinceLastOutput
        {
            get { lock (_lock) return DateTimeOffset.UtcNow - _lastOutput; }
        }

        private void Add(string line)
        {
            var clean = Ansi().Replace(line, "").TrimEnd('\r');
            lock (_lock)
            {
                _log.Add(clean);
                if (_log.Count > MaxLogLines) _log.RemoveRange(0, _log.Count - MaxLogLines);
            }
        }

        public bool LogContains(string text)
        {
            lock (_lock) return _log.Any(l => l.Contains(text, StringComparison.Ordinal));
        }

        public void Attach(Process process)
        {
            lock (_lock) _process = process;
        }

        public void Cancel()
        {
            lock (_lock)
            {
                if (State != "running") return;
                Cancelled = true;
            }
            Kill();
        }

        public void Kill()
        {
            Process? process;
            lock (_lock) process = _process;
            try { process?.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }

        public void Finish(string state, int? exitCode, string? hint)
        {
            lock (_lock)
            {
                State = state;
                _exitCode = exitCode;
                _hint = hint;
                _finishedAt = DateTimeOffset.UtcNow;
                _process = null;
            }
        }

        public ClientInstallJobDto ToDto()
        {
            lock (_lock)
                return new ClientInstallJobDto(Kind, Action, State, Command.Display, StartedAt, _finishedAt, _exitCode, _log.ToList(), _hint, Elevated);
        }
    }
}
