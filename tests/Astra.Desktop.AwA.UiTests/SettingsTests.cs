using System.Net;
using System.Text;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The settings page driven with a pointer and a keyboard: what each control sends, what it shows, and what it keeps.</summary>
public class SettingsTests
{
    private const string Listen = """{"host":"127.0.0.1","port":17321,"configuredHost":"127.0.0.1","hostFromEnvironment":false,"passwordSet":true,"networkUrls":[]}""";
    private const string Lan = """{"host":"127.0.0.1","port":17321,"configuredHost":"0.0.0.0","hostFromEnvironment":false,"passwordSet":true,"networkUrls":[]}""";
    private const string NewHook = """{"id":"wh_new","name":"CI","url":"https://hooks.example.com/ci","format":"generic","enabled":true,"timeoutSec":10,"useProxy":true,"hasSecret":true,"headerNames":[],"createdAt":"2026-10-26T12:00:00Z","updatedAt":"2026-10-26T12:00:00Z"}""";
    private const string Delivery = """{"id":"d9","webhookId":"wh_ops","ruleId":null,"event":"test","status":"success","attempts":1,"nextAttemptAt":null,"httpStatus":200,"error":null,"responseSnippet":"ok","payload":{"event":"test"},"createdAt":"2026-10-26T12:00:00Z","finishedAt":"2026-10-26T12:00:01Z"}""";
    private const string Rule = """{"id":"rule_new","name":"CI","enabled":true,"event":"provider.balance.low","subjects":null,"condition":{},"notifyResolved":false,"repeatMinutes":null,"cooldownMinutes":60,"webhookIds":["wh_ops"],"firing":0,"createdAt":"2026-10-26T12:00:00Z","updatedAt":"2026-10-26T12:00:00Z"}""";

    // The settings page over the fixtures; writes are recorded and answered from Answers.
    private sealed class Stage : IFeedback, IDisposable
    {
        public Stage(string tab, FixtureSet? fixtures = null)
        {
            Fixtures = fixtures ?? Scenes.Fixtures();
            Shell = Scenes.SettingsShell(Fixtures, Desktop, tab, this, new Recorder(this, Fixtures.Handler()));
            Ui = new TestHost();
            Ui.Mount(new ShellView { Shell = Shell });
            Settle();
        }

        public FixtureSet Fixtures { get; }
        public NullDesktopHost Desktop { get; } = new();
        public ShellViewModel Shell { get; }
        public TestHost Ui { get; }
        public Dictionary<string, string> Answers { get; } = [];
        public List<(string Request, string Body)> Sent { get; } = [];
        public List<string> Toasts { get; } = [];
        public List<string> Confirmed { get; } = [];
        public bool Answer { get; set; } = true;

        public void Settle()
        {
            Ui.Advance(100);
            Ui.Await(Shell.Context.Queries.WhenIdleAsync());
            Ui.Advance(500);
        }

        public void Click(string key, int index = 0)
        {
            Ui.Click(Reveal(Ui.Control(Loc.T(key), index)));
            Settle();
        }

        // The host clicks where an element is, so one below the fold is scrolled to first.
        private Element Reveal(Element element)
        {
            if (element.GetBoundingClientRect().Center.Y is > 60 and < 880) return element;
            var scroller = Ui.All(e => e.Role == Role.TabPanel)[0].ScrollController!;
            scroller.JumpTo(0, 0);
            Ui.Frame();
            scroller.JumpTo(0, element.GetBoundingClientRect().Center.Y - 450);
            Ui.Frame();
            return element;
        }

        // A disabled button takes no focus, so it is no control to press.
        public void Disabled(string key) => Assert.Empty(Ui.All(e => e.IsFocusable && TestHost.TextOf(e) == Loc.T(key)));

        public void Pick(string control, string option)
        {
            Click(control);
            Ui.Click(Ui.All(e => e.Role == Role.Option && TestHost.TextOf(e).Contains(Loc.T(option), StringComparison.Ordinal))[0]);
            Settle();
        }

        public void Type(string key, string text) => Ui.Type(Ui.All(e => e is InputElement && Named(e, Loc.T(key)))[0], text);

        // A number field carries its name on the box around the input.
        private static bool Named(Element? e, string name)
        {
            for (var i = 0; e is not null && i < 4; e = e.Parent, i++)
            {
                if (e.AriaLabel == name || e.GetAttribute("aria-label") == name) return true;
            }
            return false;
        }

        public string Body(string request) => Sent.Last(s => s.Request == request).Body;

        public bool Wrote(string request) => Sent.Any(s => s.Request == request);

        public void Shows(string key) => Assert.Contains(Loc.T(key), Ui.Text());

        public void Hides(string key) => Assert.DoesNotContain(Loc.T(key), Ui.Text());

        public void Success(string title, string? description = null) => Toasts.Add(title);
        public void Error(string title, string? description = null) => Toasts.Add("error: " + title);
        public void Info(string title, string? description = null) => Toasts.Add(title);

        public Task<bool> ConfirmAsync(ConfirmRequest request, CancellationToken ct = default)
        {
            Confirmed.Add(request.Title);
            return Task.FromResult(Answer);
        }

        public void Dispose()
        {
            Assert.Empty(Ui.Diagnostics);
            Shell.Navigator.Current.Deactivate();
            Shell.Context.Queries.Dispose();
            Ui.Dispose();
        }

        private sealed class Recorder(Stage stage, HttpMessageHandler inner) : DelegatingHandler(inner)
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.Method == HttpMethod.Get) return await base.SendAsync(request, cancellationToken);
                var name = $"{request.Method} {request.RequestUri!.PathAndQuery}";
                stage.Sent.Add((name, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
                return stage.Answers.TryGetValue(name, out var body)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
                    : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"no fixture\"}", Encoding.UTF8, "application/json") };
            }
        }
    }

    private static string On(Element control) => control.GetAttribute("aria-checked") ?? "";

    [Fact]
    public void Typing_in_the_proxy_form_survives_a_settings_refresh()
    {
        using var s = new Stage("network", Scenes.Fixtures().Override("/api/settings", Scenes.SettingsWith(("proxyMode", "\"custom\""), ("proxyUrl", "\"http://127.0.0.1:7890\""))));
        s.Type("settings.proxy.url", "http://typed.example:1");
        s.Shell.Context.Queries.Invalidate("settings");
        s.Settle();
        s.Answers["PATCH /api/settings"] = Scenes.SettingsWith();
        s.Click("common.save");
        Assert.Contains("http://typed.example:1", s.Body("PATCH /api/settings"));
    }

    [Fact]
    public void A_language_switch_redraws_the_open_tab_and_keeps_it_selected()
    {
        using var s = new Stage("remote");
        try
        {
            Loc.Language = "en";
            s.Settle();
            s.Shows("settings.remote.status");
            Assert.Contains("Remote access", s.Ui.Text());
            Assert.DoesNotContain("远程访问", s.Ui.Text());
        }
        finally
        {
            Loc.Language = "zh";
            s.Settle();
        }
    }

    [Fact]
    public void The_arrow_keys_walk_the_tabs()
    {
        using var s = new Stage("gateway");
        string Selected() => TestHost.TextOf(s.Ui.All(e => e.Role == Role.Tab && e.GetAttribute("aria-selected") == "true")[0]);
        s.Ui.Click(s.Ui.All(e => e.Role == Role.Tab)[0]);
        s.Settle();
        var first = Selected();
        s.Ui.Key(PhysicalKey.ArrowDown, "ArrowDown");
        s.Settle();
        Assert.NotEqual(first, Selected());
        s.Shows("settings.gatewayUrl");
        s.Ui.Key(PhysicalKey.End, "End");
        s.Settle();
        s.Shows("settings.serverVersion");
        s.Ui.Key(PhysicalKey.ArrowDown, "ArrowDown");
        s.Settle();
        Assert.Equal(first, Selected());
    }

    [Fact]
    public void Choosing_the_LAN_without_an_admin_password_asks_for_one_first()
    {
        using var s = new Stage("gateway");
        s.Click("settings.listen.lan");
        s.Shows("settings.listen.passwordTitle");
        Assert.Empty(s.Sent);

        s.Type("settings.remote.passwordNew", "correct horse");
        s.Type("settings.listen.passwordRepeat", "correct hors");
        s.Shows("settings.listen.passwordMismatch");
        s.Disabled("settings.listen.passwordAction");

        s.Type("settings.listen.passwordRepeat", "correct horse");
        s.Hides("settings.listen.passwordMismatch");
        s.Answers["POST /api/auth/password"] = "{}";
        s.Answers["PUT /api/server/listen"] = Lan;
        s.Click("settings.listen.passwordAction");
        s.Settle();
        Assert.Contains("correct horse", s.Body("POST /api/auth/password"));
        Assert.Contains("0.0.0.0", s.Body("PUT /api/server/listen"));
        s.Hides("settings.listen.passwordTitle");
        Assert.Contains(Loc.T("settings.listen.saved"), s.Toasts);
    }

    [Fact]
    public void Cancelling_the_password_leaves_the_address_alone()
    {
        using var s = new Stage("gateway");
        s.Click("settings.listen.lan");
        s.Click("common.cancel");
        s.Hides("settings.listen.passwordTitle");
        Assert.Empty(s.Sent);
        s.Click("settings.listen.lan"); // still on "this machine", so choosing the LAN asks again
        s.Shows("settings.listen.passwordTitle");
    }

    [Fact]
    public void Choosing_the_LAN_with_a_password_confirms_then_saves_the_wildcard_address()
    {
        using var s = new Stage("gateway", Scenes.Fixtures().Override("/api/server/listen", Listen));
        s.Answer = false;
        s.Click("settings.listen.lan");
        Assert.Empty(s.Sent);
        s.Answer = true;
        s.Click("settings.listen.lan");
        Assert.Equal(2, s.Confirmed.Count);
        Assert.Contains("0.0.0.0", s.Body("PUT /api/server/listen"));
    }

    // The delay runs on real time, unlike the host's clock.
    private static void Rest(Stage s, int milliseconds = 900)
    {
        Thread.Sleep(milliseconds);
        s.Settle();
    }

    [Fact]
    public void A_typed_number_is_saved_once_it_rests_without_leaving_the_box()
    {
        using var s = new Stage("gateway");
        s.Answers["PATCH /api/settings"] = Scenes.SettingsWith(("streamIdleTimeoutSec", "300"));
        s.Type("settings.streamIdle", "300");
        Assert.Empty(s.Sent);
        Rest(s);
        Assert.Contains("\"streamIdleTimeoutSec\":300", Assert.Single(s.Sent).Body);
        s.Ui.Click(s.Ui.All(e => e.Role == Role.Tab)[0]); // leaving saves nothing twice
        Rest(s);
        Assert.Single(s.Sent);
    }

    [Fact]
    public void A_number_typed_just_before_the_tab_changes_is_dropped()
    {
        using var s = new Stage("gateway");
        s.Type("settings.streamIdle", "300");
        s.Ui.Click(s.Ui.All(e => e.Role == Role.Tab)[0]);
        Rest(s);
        Assert.Empty(s.Sent);
    }

    [Fact]
    public void A_number_off_the_step_grid_waits_for_enter_and_snaps()
    {
        using var s = new Stage("models");
        s.Type("settings.effort.low", "3000");
        Rest(s);
        Assert.Empty(s.Sent);
        s.Ui.Key(PhysicalKey.Enter, "Enter");
        Rest(s);
        Assert.Contains("3072", Assert.Single(s.Sent).Body);
    }

    [Fact]
    public void Escape_puts_the_number_back()
    {
        using var s = new Stage("gateway");
        s.Type("settings.streamIdle", "300");
        s.Ui.Key(PhysicalKey.Escape, "Escape");
        Rest(s);
        Assert.Empty(s.Sent);
        Assert.Equal("120", ((InputElement)s.Ui.All(e => e is InputElement)[0]).Value);
    }

    [Fact]
    public void Shift_and_the_wheel_step_the_focused_number()
    {
        using var s = new Stage("gateway");
        var box = (InputElement)s.Ui.All(e => e is InputElement)[0];
        s.Ui.Wheel(box, down: false);
        Assert.Equal("120", box.Value); // not focused: the page scrolls
        box.Focus();
        s.Ui.Key(PhysicalKey.ArrowUp, "ArrowUp", KeyModifiers.Shift);
        Assert.Equal("130", box.Value);
        s.Ui.Wheel(box, down: true);
        Assert.Equal("129", box.Value);
        Rest(s);
        Assert.Contains("\"streamIdleTimeoutSec\":129", Assert.Single(s.Sent).Body);
    }

    [Fact]
    public void A_currency_without_a_rate_is_refused_and_a_bad_rate_too()
    {
        using var s = new Stage("usage");
        s.Click("settings.currency.display");
        s.Ui.Click(s.Ui.All(e => e.Role == Role.Option && TestHost.TextOf(e).Contains("EUR", StringComparison.Ordinal))[0]);
        s.Settle();
        Assert.Contains("error: " + Loc.T("settings.currency.needRate", ("code", "EUR")), s.Toasts);
        s.Type("settings.currency.rates", "EUR=zero");
        s.Click("common.save");
        Assert.Empty(s.Sent);
        Assert.Equal(2, s.Toasts.Count);
        s.Type("settings.currency.rates", "EUR=0.92");
        s.Click("common.save");
        Assert.Contains("0.92", s.Body("PATCH /api/settings"));
    }

    [Fact]
    public void The_tray_tab_edits_prefs_through_the_host_and_reset_restores_the_defaults()
    {
        using var s = new Stage("tray");
        var name = Loc.T("settings.tray.section.compareYesterday");
        TrayPrefs Prefs()
        {
            var task = s.Desktop.Tray.GetPrefsAsync();
            s.Ui.Await(task);
            return task.Result;
        }
        Assert.Equal("false", On(s.Ui.Control(name)));
        s.Click("settings.tray.section.compareYesterday");
        Assert.True(Prefs().Sections[TraySection.CompareYesterday]);
        Assert.Equal("true", On(s.Ui.Control(name)));
        s.Click("settings.tray.reset");
        Assert.False(Prefs().Sections[TraySection.CompareYesterday]);
        Assert.Equal("false", On(s.Ui.Control(name)));
    }

    [Fact]
    public void A_new_webhook_shows_its_secret_once()
    {
        using var s = new Stage("notifications", Scenes.Alerts(Scenes.Fixtures()));
        s.Click("alerts.webhooks.add");
        s.Type("alerts.webhooks.name", "CI");
        s.Type("alerts.webhooks.url", "https://hooks.example.com/ci");
        s.Click("alerts.webhooks.addHeader");
        s.Type("alerts.webhooks.headerName", "X-Team");
        s.Type("alerts.webhooks.headerValue", "blue");
        s.Answers["POST /api/webhooks"] = $$"""{"webhook":{{NewHook}},"secret":"whsec_shown_once"}""";
        s.Click("common.save");
        s.Settle();
        var body = s.Body("POST /api/webhooks");
        Assert.Contains("https://hooks.example.com/ci", body);
        Assert.Contains("X-Team", body);
        s.Shows("alerts.webhooks.secretTitle");
        Assert.Contains("whsec_shown_once", s.Ui.Text());
        s.Click("common.done");
        Assert.DoesNotContain("whsec_shown_once", s.Ui.Text());
    }

    [Fact]
    public void A_webhook_can_be_tested_edited_reset_and_deleted()
    {
        using var s = new Stage("notifications", Scenes.Alerts(Scenes.Fixtures()));
        s.Answers["POST /api/webhooks/wh_ops/test"] = Delivery;
        s.Click("alerts.webhooks.test");
        Assert.Single(s.Toasts);

        Scenes.PickMore(s.Ui, 0, "alerts.webhooks.edit");
        s.Settle();
        s.Type("alerts.webhooks.name", "Ops 2");
        s.Click("common.save"); // refused: the sheet stays with what was typed
        Assert.Contains("Ops 2", s.Body("PATCH /api/webhooks/wh_ops"));
        s.Shows("alerts.webhooks.edit");
        s.Answers["PATCH /api/webhooks/wh_ops"] = NewHook;
        s.Click("common.save");
        s.Settle();
        s.Hides("alerts.webhooks.botSecret");
        Assert.Contains(Loc.T("common.saved"), s.Toasts);

        s.Answers["POST /api/webhooks/wh_ops/secret"] = $$"""{"webhook":{{NewHook}},"secret":"whsec_reset"}""";
        Scenes.PickMore(s.Ui, 0, "alerts.webhooks.resetSecret");
        s.Settle();
        Assert.Contains("whsec_reset", s.Ui.Text());
        s.Click("common.done");

        s.Answers["DELETE /api/webhooks/wh_ops"] = "{}";
        Scenes.PickMore(s.Ui, 0, "common.delete");
        s.Settle();
        Assert.True(s.Wrote("DELETE /api/webhooks/wh_ops"));
        Assert.Equal(2, s.Confirmed.Count);
    }

    [Fact]
    public void A_delivery_expands_and_is_sent_again()
    {
        using var s = new Stage("notifications", Scenes.Alerts(Scenes.Fixtures()));
        Scenes.PickMore(s.Ui, 0, "alerts.webhooks.deliveries");
        s.Settle();
        s.Hides("alerts.delivery.payload");
        s.Ui.Click(s.Ui.All(e => e.GetAttribute("aria-expanded") == "false" && TestHost.TextOf(e).Contains("HTTP 200", StringComparison.Ordinal))[0]);
        s.Settle();
        s.Shows("alerts.delivery.payload");
        s.Answers["POST /api/webhook-deliveries/d1/redeliver"] = Delivery;
        s.Click("alerts.delivery.redeliver");
        Assert.Contains(Loc.T("alerts.delivery.redelivered"), s.Toasts);
    }

    [Fact]
    public void A_rule_follows_its_event_and_is_created()
    {
        using var s = new Stage("notifications", Scenes.Alerts(Scenes.Fixtures()));
        s.Click("alerts.rules.add");
        s.Type("alerts.rules.name", "CI");
        s.Shows("alerts.param.metric");
        s.Type("alerts.param.value", "5");
        s.Click("alerts.rules.subjectsOnly");
        s.Ui.Click(s.Ui.All(e => e.IsFocusable && TestHost.TextOf(e) == "Anthropic").Last());
        s.Click("common.save");
        var body = s.Body("POST /api/alerts/rules");
        Assert.Contains("\"value\":5", body);
        Assert.Contains("prov_anthropic", body);

        s.Pick("alerts.rules.event", "alerts.event.token.limit.reached");
        s.Hides("alerts.param.metric");
        s.Click("alerts.rules.subjectsAll");
        s.Answers["POST /api/alerts/rules"] = Rule;
        s.Click("common.save");
        s.Settle();
        Assert.Contains("token.limit.reached", s.Body("POST /api/alerts/rules"));
        s.Hides("alerts.rules.cooldownHint");
        Assert.Contains(Loc.T("common.saved"), s.Toasts);
    }

    [Fact]
    public void Remote_access_warns_before_it_is_switched_on()
    {
        using var s = new Stage("remote");
        s.Answer = false;
        s.Click("settings.remote.enable", 1); // 0 is the tab
        Assert.Empty(s.Sent);
        Assert.Single(s.Confirmed);
        s.Answer = true;
        s.Answers["POST /api/tunnel/start"] = Scenes.Tunnel("connected", enabled: true, running: true);
        s.Click("settings.remote.enable", 1); // 0 is the tab
        Assert.True(s.Wrote("POST /api/tunnel/start"));
    }

    [Fact]
    public void A_named_tunnel_saves_its_token_and_hostname()
    {
        using var s = new Stage("remote", Scenes.Fixtures().Override("/api/tunnel", Scenes.Tunnel("off", mode: "named")));
        s.Type("settings.remote.token", "eyJ-token");
        s.Type("settings.remote.hostname", "astra.example.com");
        s.Answers["PUT /api/tunnel"] = Scenes.Tunnel("off", mode: "named");
        s.Click("common.save");
        Assert.Contains("eyJ-token", s.Body("PUT /api/tunnel"));
        Assert.Contains("astra.example.com", s.Body("PUT /api/tunnel"));
        Assert.Contains(Loc.T("settings.remote.saved"), s.Toasts);
        s.Click("settings.remote.mode.quick");
        Assert.Contains("quick", s.Body("PUT /api/tunnel"));
    }

    [Fact]
    public void An_installed_cloudflared_is_found_and_used()
    {
        using var s = new Stage("remote");
        s.Answers["POST /api/tunnel/cloudflared/detect"] = """{"path":"/opt/homebrew/bin/cloudflared","version":"2026.3.0"}""";
        s.Click("settings.remote.cf.choose");
        s.Answers["PUT /api/tunnel"] = Scenes.Tunnel("off");
        s.Click("settings.remote.cf.use");
        Assert.Contains("/opt/homebrew/bin/cloudflared", s.Body("PUT /api/tunnel"));
        s.Hides("settings.remote.cf.detect");
    }

    [Fact]
    public void The_admin_password_is_changed_in_its_row()
    {
        using var s = new Stage("remote");
        s.Click("settings.remote.passwordSetAction");
        s.Type("settings.remote.passwordNew", "short");
        s.Disabled("common.save");
        s.Type("settings.remote.passwordNew", "long enough");
        s.Answers["POST /api/auth/password"] = "{}";
        s.Click("common.save");
        Assert.Contains("long enough", s.Body("POST /api/auth/password"));
        s.Shows("settings.remote.passwordSetAction");
    }

    [Fact]
    public void A_backup_with_keys_needs_a_passphrase()
    {
        using var s = new Stage("backup", Scenes.Backup(Scenes.Fixtures()));
        s.Click("backup.all.export.keys");
        s.Disabled("backup.all.export.run");
        s.Type("backup.all.passphrase", "correct horse");
        s.Click("backup.all.export.run");
        var body = s.Body("POST /api/backup/export");
        Assert.Contains("\"includeKeys\":true", body);
        Assert.Contains("correct horse", body);
    }

    [Fact]
    public void An_automatic_backup_is_previewed_and_restored()
    {
        using var s = new Stage("backup", Scenes.Backup(Scenes.Fixtures()));
        s.Click("backup.all.restore.preview"); // nothing chosen yet
        Assert.Equal("error: " + Loc.T("backup.all.restore.choose"), Assert.Single(s.Toasts));
        s.Click("backup.all.auto.restoreFrom");
        Assert.Contains(Loc.T("backup.all.restore.source.auto") + ": astra-20261026-030000-auto.astra-backup", s.Ui.Text());
        s.Click("backup.all.restore.mode.replace");
        s.Shows("backup.all.restore.mode.replaceHint");
        s.Answer = false;
        s.Click("backup.all.restore.run");
        Assert.Empty(s.Sent);
        s.Answer = true;
        s.Click("backup.all.restore.run");
        Assert.Contains("astra-20261026-030000-auto.astra-backup", s.Body("POST /api/backup/restore"));
        Assert.Contains("replace", s.Body("POST /api/backup/restore"));
    }

    [Fact]
    public void The_sync_form_follows_the_target_kind()
    {
        using var s = new Stage("backup", Scenes.Backup(Scenes.Fixtures()));
        s.Shows("sync.bucket");
        s.Pick("sync.kind", "sync.kind.github");
        s.Hides("sync.bucket");
        s.Shows("sync.branch");
        s.Pick("sync.kind", "sync.kind.folder");
        s.Hides("sync.branch");
        s.Type("sync.folder.folder", "/Volumes/share/astra");
        s.Click("common.save");
        var body = s.Body("PUT /api/sync/config");
        Assert.Contains("/Volumes/share/astra", body);
        Assert.Contains("\"kind\":\"folder\"", body);
        s.Click("sync.forget");
        Assert.True(s.Wrote("DELETE /api/sync/config"));
    }

    [Fact]
    public void Checking_for_updates_reports_a_failure_in_the_row()
    {
        using var s = new Stage("about");
        s.Click("settings.checkUpdates");
        Assert.True(s.Wrote("POST /api/update/check"));
        Assert.StartsWith("error: ", Assert.Single(s.Toasts));
        s.Click("settings.previewUpdates");
        Assert.Contains("preview", s.Body("PATCH /api/settings"));
    }

    [Fact]
    public void Warm_up_times_are_checked_before_they_are_saved()
    {
        using var s = new Stage("general");
        s.Type("warmup.times", "25:00");
        s.Click("common.save");
        Assert.Equal("error: " + Loc.T("warmup.timesInvalid"), Assert.Single(s.Toasts));
        s.Type("warmup.times", "06:00, 11:05");
        s.Click("common.save");
        Assert.Contains("11:05", Assert.Single(s.Sent).Body);
    }
}
