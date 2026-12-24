using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The Settings page: every category, its states and its sheets.</summary>
public static partial class Scenes
{
    static partial void AddSettings(Dictionary<string, Func<Scene>> d)
    {
        // The machine's zone would shift every time text.
        Astra.Desktop.Core.Settings.SettingsFormat.DisplayZone = TimeZoneInfo.Utc;
        d["settings__data"] = () => Page(AppRoute.Settings, Fixtures());
        d["settings__gateway"] = () => Page(AppRoute.Settings, Fixtures(), param: "gateway");
        d["settings__models"] = () => Page(AppRoute.Settings, Fixtures(), param: "models");
        d["settings__network"] = () => Page(AppRoute.Settings, Fixtures(), param: "network");
        d["settings__usage"] = () => Page(AppRoute.Settings, Fixtures(), param: "usage");
        d["settings__logging"] = () => Page(AppRoute.Settings, Fixtures(), param: "logging");
        d["settings__about"] = () => Page(AppRoute.Settings, Fixtures(), param: "about");
        d["settings__error"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/settings", """{"error":"settings unavailable"}""", 500), param: "gateway");
        d["settings__update-available"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/update/status", UpdateAvailable), param: "about");
        d["settings__update-downloading"] = () => Downloading();
        d["settings__proxy-custom"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/settings", SettingsWith(("proxyMode", "\"custom\""), ("proxyUrl", "\"http://127.0.0.1:7890\""),
            ("proxyUsername", "\"dev\""), ("hasProxyPassword", "true"), ("proxyBypass", "\"example.com, *.lan\""))), param: "network");
        d["settings__lan-pending"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/server/listen", ListenLan).Override("/api/auth/status", """{"required":false,"signedIn":false,"remote":false,"adminBlocked":false}"""), param: "gateway");
        d["settings__listen-sheet"] = () => Page(AppRoute.Settings, Fixtures(), param: "gateway", prepare: h => Open(h, () => h.Click(Loc.T("settings.listen.lan"))));

        // ---- Settings › Notifications
        d["settings__notifications"] = () => Page(AppRoute.Settings, Alerts(Fixtures()), param: "notifications");
        d["settings__notifications-empty"] = () => Page(AppRoute.Settings, Fixtures()
            .Override("/api/webhooks", "[]").Override("/api/alerts/rules", "[]").Override("/api/alerts/states", "[]").Override("/api/alerts/events", AlertEvents), param: "notifications");
        d["settings__webhook-sheet"] = () => Page(AppRoute.Settings, Alerts(Fixtures()), param: "notifications", prepare: h => Open(h, () => h.Click(Loc.T("alerts.webhooks.add"))));
        d["settings__webhook-edit"] = () => Page(AppRoute.Settings, Alerts(Fixtures()), param: "notifications", prepare: h => Open(h, () => PickMore(h, 1, "alerts.webhooks.edit")));
        d["settings__webhook-deliveries"] = () => Page(AppRoute.Settings, Alerts(Fixtures()), param: "notifications", prepare: h => Open(h, () => PickMore(h, 0, "alerts.webhooks.deliveries")));
        d["settings__rule-sheet"] = () => Page(AppRoute.Settings, Alerts(Fixtures()), param: "notifications", prepare: h => Open(h, () => h.Click(Loc.T("alerts.rules.add"))));

        // ---- Settings › Remote access
        d["settings__remote-off"] = () => Page(AppRoute.Settings, Fixtures(), param: "remote");
        d["settings__remote-downloading"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/tunnel", Tunnel("downloading", enabled: true, downloading: true)), param: "remote");
        d["settings__remote-running"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/tunnel", Tunnel("connected", enabled: true, running: true)), param: "remote");
        d["settings__remote-error"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/tunnel",
            Tunnel("reconnecting", enabled: true, error: "failed to dial to edge with quic: timeout: no recent network activity", log: true)), param: "remote");
        d["settings__remote-named"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/tunnel", Tunnel("off", mode: "named")), param: "remote");
        d["settings__remote-admin"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/tunnel", Tunnel("connected", enabled: true, running: true, allowAdmin: true, password: true)), param: "remote");
        d["settings__remote-unsupported"] = () => Page(AppRoute.Settings, Fixtures().Override("/api/tunnel", Tunnel("off", supported: false)), param: "remote");

        // ---- Settings › Tray panel
        d["settings__tray"] = () => Page(AppRoute.Settings, Fixtures(), param: "tray");

        // ---- Settings › Backup & sync (the Avalonia client has no picture of it)
        d["settings__backup"] = () => Page(AppRoute.Settings, Backup(Fixtures()), param: "backup");
        d["settings__backup-sync"] = () => Page(AppRoute.Settings, Backup(Fixtures()), param: "backup", prepare: h => ScrollToEnd(h));
    }

    // Runs an input that opens a sheet and waits for its animation.
    private static void Open(TestHost host, Action input)
    {
        input();
        host.Advance(600);
    }

    // Picks an entry of the page's index-th "more" menu.
    internal static void PickMore(TestHost host, int index, string key)
    {
        host.Click(Loc.T("common.more"), index);
        host.Advance(300);
        host.Click(host.All(e => e.Role == Role.MenuItem && TestHost.TextOf(e) == Loc.T(key))[0]);
    }

    private static void ScrollToEnd(TestHost host)
    {
        host.All(e => e.Role == Role.TabPanel)[0].ScrollController!.JumpTo(0, 100_000);
        host.Frame();
    }

    internal static string SettingsWith(params (string Key, string Json)[] changes)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "settings.json")))!.AsObject();
        foreach (var (key, json) in changes) node[key] = System.Text.Json.Nodes.JsonNode.Parse(json);
        return node.ToJsonString();
    }

    private const string UpdateAvailable = """{"current":"0.11.7","available":"0.12.0","lastCheckAt":"2026-10-26T11:25:00Z","notes":null,"error":null,"channel":"stable","autoCheck":true,"feedConfigured":true}""";

    private const string ListenLan = """{"host":"127.0.0.1","port":17321,"configuredHost":"0.0.0.0","hostFromEnvironment":false,"passwordSet":true,"networkUrls":["http://192.168.1.23:17321","http://10.0.0.8:17321"]}""";

    /// <summary>A scene host whose update never finishes downloading: the apply button shows its busy state.</summary>
    private sealed class DownloadingHost(NullDesktopHost inner) : IDesktopHost
    {
        public string Platform => inner.Platform;
        public string Version => "0.11.7";
        public bool ApiVersionMismatch => false;
        public Task<string?> GetAccentColorAsync() => inner.GetAccentColorAsync();
        public event Action<string?>? AccentColorChanged { add { } remove { } }
        public Task<bool> SetThemeSourceAsync(Astra.Desktop.Core.Shell.ThemeSource source) => inner.SetThemeSourceAsync(source);
        public Task<bool> OpenPathAsync(string path) => inner.OpenPathAsync(path);
        public Task<bool> RevealLogsAsync() => inner.RevealLogsAsync();
        public Task<HostResult> StartServiceAsync() => inner.StartServiceAsync();
        public Task<HostResult> RestartServiceAsync() => inner.RestartServiceAsync();
        public Task<LoginItemState> GetLoginItemAsync() => Task.FromResult(new LoginItemState(true, true));
        public Task<LoginItemState> SetLoginItemAsync(bool enabled) => Task.FromResult(new LoginItemState(true, enabled));
        public event Action<LoginItemState>? LoginItemChanged { add { } remove { } }
        public Task<UpdateSummary> CheckForUpdateAsync() => inner.CheckForUpdateAsync();
        public Task<UpdateApplyOutcome> ApplyUpdateAsync() => new TaskCompletionSource<UpdateApplyOutcome>().Task;
        public Task<string?> ShowContextMenuAsync(IReadOnlyList<ContextMenuItem> items) => inner.ShowContextMenuAsync(items);
        public event Action<string>? MenuCommandReceived { add { } remove { } }
        public ITrayHost Tray => inner.Tray;
    }

    private static Scene Downloading()
    {
        var fixtures = Fixtures().Override("/api/update/status", UpdateAvailable);
        var shell = SettingsShell(fixtures, new DownloadingHost(new NullDesktopHost()), "about");
        return new Scene(new ShellView { Shell = shell }, async () =>
        {
            await shell.Context.Queries.WhenIdleAsync();
            await shell.Navigator.Current.WhenSettledAsync();
        }, h =>
        {
            // The host never answers, so the row stays in its "applying" state.
            if (h.All(e => e.GetAttribute("aria-busy") == "true").Count == 0) h.Click(Loc.T("settings.updateApply"));
        });
    }

    // The shell over a desktop host of the test's own.
    internal static ShellViewModel SettingsShell(FixtureSet fixtures, IDesktopHost host, string? tab, IFeedback? feedback = null, HttpMessageHandler? handler = null)
    {
        var api = FixtureApi(handler ?? fixtures.Handler());
        var context = PageContext.Create(api, UiThread.Instance, feedback: feedback, host: host, clock: new FixedClock(fixtures.Now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        var shell = new ShellViewModel(DesktopPrefs.InMemory(), connection, context, AppModules.All);
        shell.Navigator.Navigate(AppRoute.Settings, tab);
        return shell;
    }

    // ------------------------------------------------------------------ fixtures for what the default set does not have

    private const string AlertEvents = """
        [{"id":"provider.balance.low","subjectType":"provider","params":[{"name":"metric","kind":"choice","choices":["remaining","usedPercent"],"default":null,"required":false},{"name":"value","kind":"number","choices":null,"default":null,"required":true},{"name":"plan","kind":"text","choices":null,"default":null,"required":false}]},
         {"id":"provider.quota.failed","subjectType":"provider","params":[{"name":"value","kind":"number","choices":null,"default":3,"required":false}]},
         {"id":"account.quota.high","subjectType":"account","params":[{"name":"window","kind":"choice","choices":["any","session","weekly","credits"],"default":null,"required":false},{"name":"value","kind":"number","choices":null,"default":90,"required":false}]},
         {"id":"account.auth.invalid","subjectType":"account","params":[]},
         {"id":"account.quota.failed","subjectType":"account","params":[{"name":"value","kind":"number","choices":null,"default":3,"required":false}]},
         {"id":"token.usage.high","subjectType":"token","params":[{"name":"budget","kind":"text","choices":null,"default":null,"required":false},{"name":"value","kind":"number","choices":null,"default":80,"required":false}]},
         {"id":"token.limit.reached","subjectType":"token","params":[{"name":"budget","kind":"text","choices":null,"default":null,"required":false}]}]
        """;

    private static string Hook(string id, string name, string url, string format = "generic", bool enabled = true, bool hasSecret = true, string headers = "")
        => $$"""{"id":"{{id}}","name":"{{name}}","url":"{{url}}","format":"{{format}}","enabled":{{(enabled ? "true" : "false")}},"timeoutSec":10,"useProxy":true,"hasSecret":{{(hasSecret ? "true" : "false")}},"headerNames":[{{headers}}],"createdAt":"2026-10-20T08:00:00Z","updatedAt":"2026-10-20T08:00:00Z"}""";

    internal static FixtureSet Alerts(FixtureSet f) => f
        .Override("/api/alerts/events", AlertEvents)
        .Override("/api/webhooks", "[" + string.Join(",",
            Hook("wh_ops", "Ops channel", "https://hooks.example.com/astra"),
            Hook("wh_feishu", "Feishu on-call", "https://open.feishu.cn/open-apis/bot/v2/hook/9f1c2a", "feishu", headers: "\"X-Team\""),
            Hook("wh_slack", "Slack #alerts", "https://hooks.slack.com/services/T000/B000/XXXX", "slack", enabled: false, hasSecret: false)) + "]")
        .Override("/api/alerts/rules", """
            [{"id":"rule_balance","name":"Low balance","enabled":true,"event":"provider.balance.low","subjects":null,"condition":{"metric":"remaining","value":5},"notifyResolved":true,"repeatMinutes":60,"cooldownMinutes":60,"webhookIds":["wh_ops","wh_feishu"],"firing":1,"createdAt":"2026-10-20T08:00:00Z","updatedAt":"2026-10-20T08:00:00Z"},
             {"id":"rule_limit","name":"Token limit reached","enabled":false,"event":"token.limit.reached","subjects":["tok_ci"],"condition":{},"notifyResolved":false,"repeatMinutes":null,"cooldownMinutes":30,"webhookIds":["wh_ops"],"firing":0,"createdAt":"2026-10-20T08:00:00Z","updatedAt":"2026-10-20T08:00:00Z"}]
            """)
        .Override("/api/alerts/states", """
            [{"ruleId":"rule_balance","ruleName":"Low balance","event":"provider.balance.low","subjectType":"provider","subjectId":"anthropic","subjectName":"Anthropic","state":"firing","value":{"remaining":3.2},"changedAt":"2026-10-26T10:12:00Z","lastNotifiedAt":"2026-10-26T10:12:00Z"}]
            """)
        .Override("/api/webhooks/wh_ops/deliveries", """
            [{"id":"d1","webhookId":"wh_ops","ruleId":"rule_balance","event":"provider.balance.low","status":"success","attempts":1,"nextAttemptAt":null,"httpStatus":200,"error":null,"responseSnippet":"ok","payload":{"event":"provider.balance.low","subject":"Anthropic","remaining":3.2},"createdAt":"2026-10-26T10:12:00Z","finishedAt":"2026-10-26T10:12:01Z"},
             {"id":"d2","webhookId":"wh_ops","ruleId":null,"event":"test","status":"failed","attempts":3,"nextAttemptAt":null,"httpStatus":502,"error":"Bad Gateway","responseSnippet":null,"payload":{"event":"test"},"createdAt":"2026-10-25T09:00:00Z","finishedAt":"2026-10-25T09:05:00Z"},
             {"id":"d3","webhookId":"wh_ops","ruleId":"rule_balance","event":"provider.balance.low","status":"pending","attempts":1,"nextAttemptAt":"2026-10-26T12:05:00Z","httpStatus":null,"error":null,"responseSnippet":null,"payload":{"event":"provider.balance.low"},"createdAt":"2026-10-26T11:58:00Z","finishedAt":null}]
            """);

    internal static string Tunnel(string state, bool enabled = false, string mode = "quick", bool downloading = false, bool running = false, string? error = null, bool log = false,
        bool allowAdmin = false, bool password = false, bool supported = true)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "tunnel.json")))!.AsObject();
        node["supported"] = supported;
        node["enabled"] = enabled;
        node["state"] = state;
        node["mode"] = mode;
        node["allowAdmin"] = allowAdmin;
        node["checks"] = new System.Text.Json.Nodes.JsonObject { ["passwordSet"] = password, ["blocker"] = null };
        var cf = node["cloudflared"]!.AsObject();
        if (downloading)
        {
            cf["downloading"] = true;
            cf["progress"] = 0.42;
            cf["source"] = "github.com";
            cf["asset"] = "cloudflared-darwin-arm64.tgz";
            cf["version"] = "2026.3.0";
        }
        if (running || error is not null)
        {
            cf["path"] = "/Users/demo/.astra/tools/cloudflared-2026.3.0/cloudflared";
            cf["version"] = "2026.3.0";
            cf["asset"] = "cloudflared-darwin-arm64.tgz";
        }
        if (running)
        {
            node["publicUrl"] = "https://quiet-river-1234.trycloudflare.com";
            node["connectedAt"] = "2026-10-26T11:48:00Z";
        }
        if (error is not null) node["error"] = error;
        if (log || running)
            node["log"] = new System.Text.Json.Nodes.JsonArray("2026-10-26T11:47:58Z INF Starting tunnel", "2026-10-26T11:48:00Z INF Registered tunnel connection connIndex=0 location=hkg01");
        return node.ToJsonString();
    }

    internal static FixtureSet Backup(FixtureSet f) => f
        .Override("/api/backup/auto", """
            {"enabled":true,"hours":24,"keep":10,"hasPassphrase":true,"dir":"/Users/demo/.astra/backups/auto","files":[
             {"name":"astra-20261026-030000-auto.astra-backup","kind":"auto","at":"2026-10-26T03:00:00Z","size":48213,"encrypted":true},
             {"name":"astra-20261025-181200-update.astra-backup","kind":"update","at":"2026-10-25T18:12:00Z","size":47102,"encrypted":false}]}
            """)
        .Override("/api/sync/status", """
            {"enabled":true,"configured":true,"target":{"kind":"s3","url":"https://s3.example.com","username":"AKIDEMO","hasSecret":true,"folder":"astra","bucket":"backups","region":"auto","pathStyle":true,"branch":""},
             "hasPassphrase":true,"intervalMinutes":15,"sections":[],"includeKeys":true,"includeSignins":false,"deviceId":"dev-1a2b","lastSyncAt":"2026-10-26T11:45:00Z","lastError":"The bucket refused the write (403).",
             "lastPushed":2,"lastPulled":1,"running":false,"conflicts":[{"section":"providers","id":"anthropic","label":"Anthropic","winner":"local","at":"2026-10-26T11:45:00Z","device":"dev-9z8y"}],"tracked":42}
            """);
}
