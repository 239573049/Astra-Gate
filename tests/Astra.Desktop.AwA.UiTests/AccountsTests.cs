using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core;
using Astra.Desktop.Components.Accounts;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The provider account views (subscription, plugin, the claude program) driven like a user does, over canned answers whose requests are recorded.</summary>
public sealed class AccountsTests
{
    private const string Provider = "/api/providers/prov_claude";

    private sealed class Session : IDisposable
    {
        private readonly Scenes.AccountsRoutesHandler _handler;
        private readonly PageContext _context;

        public Session(string providerJson, Dictionary<string, (string Body, int Status)> routes, bool plugin = false)
        {
            Host = new TestHost(1200, 2000);
            Routes = routes;
            AccountRules.DisplayZone = TimeZoneInfo.Utc;
            var fixtures = Scenes.Fixtures();
            _handler = new Scenes.AccountsRoutesHandler(fixtures.Handler(), routes);
            _context = PageContext.Create(Scenes.FixtureApi(_handler), UiThread.Instance, feedback: Feedback, clock: new FixedClock(fixtures.Now));
            var provider = Json.DeserializeApi<ProviderDto>(JsonNode.Parse(providerJson))!;
            Node view;
            if (plugin)
            {
                var accounts = new PluginAccountsView { Context = _context, Provider = provider };
                accounts.Model.OpenUrl = Open;
                view = accounts;
            }
            else
            {
                var accounts = new SubscriptionAccountsView { Context = _context, Provider = provider };
                accounts.Model.OpenUrl = Open;
                view = accounts;
            }
            Host.Mount(new Div { Style = "display:flex;width:1200px;height:2000px", Children = [new Div { Style = "flex:1;min-width:0;overflow-y:auto", Children = [view] }, new OverlayHost()] });
            Settle();
        }

        public TestHost Host { get; }

        public RecordedFeedback Feedback { get; } = new();

        public List<string> Opened { get; } = [];

        public Dictionary<string, (string Body, int Status)> Routes { get; }

        private Task Open(string url)
        {
            Opened.Add(url);
            return Task.CompletedTask;
        }

        public void Settle()
        {
            Host.Await(_context.Queries.WhenIdleAsync());
            Host.Advance(100);
        }

        public List<string> Sent(string start)
        {
            lock (_handler.Log) return [.. _handler.Log.Where(l => l.StartsWith(start + " ", StringComparison.Ordinal))];
        }

        public string Body(string start)
        {
            Host.Until(() => Sent(start).Count > 0, what: start);
            return Sent(start)[^1][(start.Length + 1)..];
        }

        public List<Element> Named(string name) => Host.All(e => e.IsFocusable && (e.AriaLabel == name || e.GetAttribute("aria-label") == name || TestHost.TextOf(e) == name));

        /// <summary>Clicks the topmost control of that name.</summary>
        public void Press(string name)
        {
            var found = Named(name);
            Assert.True(found.Count > 0, $"No control \"{name}\". On screen: {Host.Text()}");
            Click(found[^1]);
        }

        public void Click(Element element)
        {
            Host.Click(element);
            Host.Advance(400);
        }

        public void Menu(string item)
        {
            Host.Click(Host.All(e => e.Role == Role.MenuItem && TestHost.TextOf(e) == item)[0]);
            Host.Advance(400);
        }

        public void Said(string text) => Host.Until(() => Feedback.Said.Contains(text), what: $"\"{text}\" among: {string.Join(" | ", Feedback.Said)}");

        public void Shows(string text) => Host.Until(() => Host.Text().Contains(text, StringComparison.Ordinal), what: text);

        public void Hides(string text) => Host.Until(() => !Host.Text().Contains(text, StringComparison.Ordinal), what: "no " + text);

        public void Clean() => Assert.Empty(Host.Diagnostics);

        public void Dispose()
        {
            _context.Queries.Dispose();
            Host.Dispose();
        }
    }

    private static Session Claude(string? login = null, (string, int)? poll = null) => new(AccountsData.Claude, AccountsData.Routes(AccountsData.Claude, login: login, poll: poll));

    private static readonly string DetailTitle = "providers.accounts.detail.credentials";

    [Fact]
    public void A_cards_menu_acts_without_opening_the_card()
    {
        using var s = Claude();
        s.Routes["POST /api/provider-accounts/acc_pro/activate"] = (AccountsData.Accounts(), 200);
        s.Click(s.Named(Loc.T("common.more"))[1]);
        s.Menu(Loc.T("providers.subscription.activate"));
        s.Said("ok " + Loc.T("providers.subscription.activated", ("name", "bob@example.com")));
        Assert.DoesNotContain(Loc.T(DetailTitle), s.Host.Text());
        s.Press("bob@example.com");
        s.Shows(Loc.T(DetailTitle));
        s.Clean();
    }

    [Fact]
    public void The_detail_renames_and_sets_a_proxy()
    {
        using var s = Claude();
        s.Routes["PATCH /api/provider-accounts/acc_max"] = (AccountsData.Accounts(), 200);
        s.Press("alice@example.com");
        s.Shows(Loc.T(DetailTitle));
        s.Host.Type(s.Host.Control(Loc.T("providers.accounts.detail.name")), "Alice");
        s.Click(s.Named(Loc.T("common.save"))[0]);
        Assert.Contains("\"Alice\"", s.Body("PATCH /api/provider-accounts/acc_max"));
        s.Said("ok " + Loc.T("providers.accounts.renamed"));
        s.Host.Type(s.Host.Control(Loc.T("providers.accounts.detail.proxy")), "http://127.0.0.1:7890");
        s.Click(s.Named(Loc.T("common.save"))[1]);
        s.Said("ok " + Loc.T("providers.accounts.proxySaved"));
        Assert.Contains("http://127.0.0.1:7890", s.Body("PATCH /api/provider-accounts/acc_max"));
        s.Host.Key(AwAUI.Platform.PhysicalKey.Escape, "Escape");
        s.Host.Advance(1000);
        s.Hides(Loc.T(DetailTitle));
        // Open again: the sheet's end has told the model.
        s.Press("alice@example.com");
        s.Shows(Loc.T(DetailTitle));
        s.Clean();
    }

    [Fact]
    public void Selected_cards_are_switched_off_together()
    {
        using var s = Claude();
        s.Routes["PATCH /api/provider-accounts/acc_max"] = s.Routes["PATCH /api/provider-accounts/acc_pro"] = (AccountsData.Accounts(), 200);
        s.Host.Hover(s.Named("alice@example.com")[0]);
        s.Press(Loc.T("providers.accounts.select", ("name", "alice@example.com")));
        s.Shows(Loc.T("providers.accounts.selected", ("n", 1)));
        // While selecting, a click on a card selects it.
        s.Press("bob@example.com");
        s.Shows(Loc.T("providers.accounts.selected", ("n", 2)));
        Assert.DoesNotContain(Loc.T(DetailTitle), s.Host.Text());
        s.Press(Loc.T("providers.subscription.disable"));
        s.Said("ok " + Loc.T("providers.accounts.bulkDone", ("n", 2)));
        Assert.Contains("\"enabled\":false", s.Body("PATCH /api/provider-accounts/acc_pro"));
        s.Hides(Loc.T("providers.accounts.clearSelection"));
        s.Clean();
    }

    [Fact]
    public void Search_and_the_status_chips_narrow_the_cards()
    {
        using var s = Claude();
        s.Host.Type(s.Host.Control(Loc.T("providers.accounts.search")), "carol");
        Assert.Single(s.Named(Loc.T("common.more")));
        s.Host.Type(s.Host.Control(Loc.T("providers.accounts.search")), "");
        s.Host.Key(AwAUI.Platform.PhysicalKey.Backspace, "Backspace");
        s.Press(Loc.T("providers.accounts.filter.disabled"));
        Assert.Single(s.Named("dave@example.com"));
        Assert.Empty(s.Named("alice@example.com"));
        s.Clean();
    }

    [Fact]
    public void A_pasted_code_finishes_the_login()
    {
        using var s = Claude(AccountsData.Login("paste"));
        s.Routes[$"POST {Provider}/accounts/login/st1/complete"] = ($$"""{"status":"done","account":{{JsonNode.Parse(AccountsData.FewAccounts())![0]!.ToJsonString()}}}""", 200);
        s.Press(Loc.T("providers.accounts.add"));
        s.Menu(Loc.T("providers.accounts.addLogin"));
        s.Shows(Loc.T("providers.subscription.pasteTitle"));
        s.Host.Advance(500);
        s.Host.Type(s.Host.Control(Loc.T("providers.subscription.pasteCode")), "code#state");
        s.Press(Loc.T("providers.subscription.pasteSubmit"));
        Assert.Contains("code#state", s.Body($"POST {Provider}/accounts/login/st1/complete"));
        s.Host.Advance(1000);
        s.Hides(Loc.T("providers.subscription.pasteTitle"));
        s.Clean();
    }

    [Fact]
    public void A_login_through_a_proxy_replaces_the_proxy_sheet()
    {
        using var s = Claude(AccountsData.Login("device"));
        s.Press(Loc.T("providers.accounts.add"));
        s.Menu(Loc.T("providers.accounts.addLoginProxy"));
        s.Shows(Loc.T("providers.accounts.loginProxyTitle"));
        s.Host.Advance(500);
        s.Host.Type(s.Host.Control(Loc.T("providers.accounts.detail.proxy")), "socks5://127.0.0.1:1080");
        s.Press(Loc.T("providers.accounts.loginProxyStart"));
        Assert.Contains("socks5://127.0.0.1:1080", s.Body($"POST {Provider}/accounts/login"));
        s.Shows("WDJB-MJHT");
        s.Host.Advance(1000);
        s.Hides(Loc.T("providers.accounts.loginProxyTitle"));
        s.Clean();
    }

    [Fact]
    public void Import_previews_then_writes_and_an_api_key_closes_its_sheet()
    {
        using var s = Claude();
        s.Press(Loc.T("providers.accounts.batchImport"));
        s.Host.Advance(500);
        s.Host.Type(s.Host.Control(AccountImport.Label(ImportMode.Batch)), "sk-ant-ort01-A\nsk-ant-ort01-B");
        s.Shows(Loc.T("providers.accounts.import.count", ("n", 2)));
        s.Press(Loc.T("providers.accounts.import.preview"));
        Assert.Contains("\"dryRun\":true", s.Body($"POST {Provider}/accounts/import"));
        s.Shows("bad-…oken");
        s.Press(Loc.T("providers.accounts.import.run"));
        s.Host.Until(() => s.Sent($"POST {Provider}/accounts/import").Count == 2);
        Assert.DoesNotContain("\"dryRun\":true", s.Body($"POST {Provider}/accounts/import"));
        s.Host.Key(AwAUI.Platform.PhysicalKey.Escape, "Escape");
        s.Host.Advance(1000);

        s.Routes[$"POST {Provider}/accounts/import"] = ("""{"items":[],"imported":1,"duplicates":0,"failed":0}""", 200);
        s.Press(Loc.T("providers.accounts.add"));
        s.Menu(Loc.T("providers.accounts.addApiKey"));
        s.Host.Advance(500);
        s.Host.Type(s.Host.Control(AccountImport.Label(ImportMode.ApiKey)), "sk-ant-api-1");
        s.Press(Loc.T("providers.accounts.import.run"));
        s.Host.Until(() => s.Sent($"POST {Provider}/accounts/import").Count == 3);
        s.Host.Advance(1000);
        s.Hides(Loc.T("providers.accounts.import.desc"));
        s.Clean();
    }

    [Fact]
    public void A_reset_card_is_used_after_a_confirmation()
    {
        using var s = new Session(AccountsData.Codex, AccountsData.Routes(AccountsData.Codex));
        s.Routes["POST /api/provider-accounts/acc_max/reset-credits/rc1/consume"] = ("{}", 200);
        s.Press("alice@example.com");
        s.Shows(Loc.T("providers.subscription.credits.title"));
        s.Settle();
        s.Click(s.Named(Loc.T("providers.subscription.credits.consume"))[0]);
        s.Said("ok " + Loc.T("providers.subscription.credits.consumed"));
        Assert.True(Assert.Single(s.Feedback.Asked).Destructive);
        s.Clean();
    }

    [Fact]
    public void The_policy_and_the_switch_mode_are_saved()
    {
        using var s = Claude();
        s.Routes[$"PUT {Provider}/subscription-policy"] = (AccountsData.PolicyAny, 200);
        s.Press(Loc.T("providers.subscription.policy.claudeCodeOnly"));
        Assert.Contains("\"clientPolicy\":\"any\"", s.Body($"PUT {Provider}/subscription-policy"));
        s.Settle();
        s.Press(Loc.T("providers.subscription.policy.switchMode"));
        var smart = SubscriptionAccountsModel.SwitchModeOptions().First(o => o.Item1 == "smart").Item2;
        s.Host.Click(s.Host.All(e => e.Role == Role.Option && TestHost.TextOf(e) == smart)[0]);
        s.Host.Until(() => s.Sent($"PUT {Provider}/subscription-policy").Count == 2);
        Assert.Contains("\"smart\"", s.Body($"PUT {Provider}/subscription-policy"));
        s.Clean();
    }

    // ---- plugin accounts

    [Fact]
    public void A_plugins_key_is_revealed_and_signs_in()
    {
        using var s = new Session(AccountsData.Plugin, AccountsData.PluginRoutes(prompt: """{"prompt":null}"""), plugin: true);
        s.Routes["POST /api/plugin-providers/plugin-kimi/api-key"] = ("{}", 200);
        s.Press(PluginAccountsModel.MethodLabel(AccountsData.KeyMethod));
        var key = Loc.T("pluginAccounts.key");
        s.Host.Until(() => s.Named(key).Count == 1, what: "the key box");
        s.Host.Advance(500);
        s.Host.Type(s.Named(key)[0], "sk-kimi");
        Assert.DoesNotContain("sk-kimi", s.Host.Text());
        Assert.Equal("password", s.Named(key)[0].GetAttribute("type"));
        s.Click(s.Named(Loc.T("common.showSecret"))[0]);
        s.Host.Until(() => s.Named(Loc.T("common.hideSecret")).Count == 1, what: "the shown key");
        Assert.Equal("text", s.Named(key)[0].GetAttribute("type"));
        s.Press(Loc.T("pluginAccounts.signIn"));
        Assert.Contains("sk-kimi", s.Body("POST /api/plugin-providers/plugin-kimi/api-key"));
        s.Host.Advance(1000);
        s.Hides(Loc.T("pluginAccounts.signInTitle", ("name", "Kimi (plugin)")));
        s.Clean();
    }

    [Fact]
    public void A_plugins_question_then_its_page_and_code_sign_in()
    {
        const string p = "/api/plugin-providers/plugin-kimi";
        using var s = new Session(AccountsData.Plugin, AccountsData.PluginRoutes(), plugin: true);
        s.Routes[$"POST {p}/sign-in/flow1/code"] = ("""{"id":"flow1","state":"done"}""", 200);
        s.Press(AccountsData.BrowserMethod.Label!);
        s.Shows("选择账号所在区域");
        s.Host.Advance(500);
        s.Routes[$"POST {p}/prompt"] = ("""{"prompt":null}""", 200);
        s.Press(Loc.T("pluginAccounts.continue"));
        s.Shows(Loc.T("pluginAccounts.openPage"));
        Assert.Contains("\"cn\"", s.Body($"POST {p}/prompt"));
        s.Press(Loc.T("pluginAccounts.openPage"));
        s.Shows("KIMI-4821");
        s.Press(Loc.T("pluginAccounts.openAgain"));
        Assert.Equal(["https://kimi.moonshot.cn/device"], s.Opened);
        s.Host.Type(s.Host.Control(Loc.T("pluginAccounts.code")), "4821");
        s.Routes[$"GET {p}/sign-in/flow1"] = ("""{"id":"flow1","state":"done"}""", 200);
        s.Press(Loc.T("pluginAccounts.signIn"));
        s.Hides("KIMI-4821");
        s.Clean();
    }

    [Fact]
    public void A_plugin_account_signs_out_and_checks_in()
    {
        const string p = "/api/plugin-providers/plugin-kimi";
        using var s = new Session(AccountsData.Plugin, AccountsData.PluginRoutes(), plugin: true);
        s.Routes[$"POST {p}/accounts/pacc_1/sign-out"] = ("{}", 200);
        s.Routes[$"PUT {p}/checkin"] = ("""{"supported":true,"on":false,"accounts":[]}""", 200);
        s.Click(s.Named(Loc.T("pluginAccounts.signOut"))[0]);
        s.Body($"POST {p}/accounts/pacc_1/sign-out");
        Assert.Single(s.Feedback.Asked);
        s.Press(Loc.T("pluginAccounts.checkinOn"));
        Assert.Contains("false", s.Body($"PUT {p}/checkin"));
        s.Clean();
    }

    // ---- the claude program

    [Fact]
    public void The_claude_program_is_set_up_checked_and_given_an_account()
    {
        const string status = """
            {"found":true,"path":"/usr/local/bin/claude","version":"2.1.0","source":"path","settings":{"binaryPath":null,"maxRuns":4,"idleMinutes":10},
             "runs":[{"id":"r1","pid":42,"model":"claude-opus-4-5","state":"parked","since":"2026-10-26T11:00:00Z","configDir":""}],"claudeProviderId":"prov_claude","clientPolicy":"claude-code-only"}
            """;
        var provider = JsonNode.Parse(AccountsData.Claude)!.AsObject();
        provider["templateId"] = "claude-subscription";
        var accounts = JsonNode.Parse(AccountsData.FewAccounts())!.AsArray();
        var bridge = accounts[0]!.DeepClone().AsObject();
        (bridge["id"], bridge["kind"], bridge["displayName"], bridge["isCurrent"], bridge["claudeConfigDir"]) = ("acc_bridge", "claude_bridge", "Work", false, "~/.claude-work");
        accounts.Add(bridge);
        var routes = AccountsData.Routes(AccountsData.Claude, accounts.ToJsonString());
        routes["GET /api/claude-bridge"] = (status, 200);
        routes["PUT /api/claude-bridge/settings"] = ("""{"binaryPath":null,"maxRuns":8,"idleMinutes":10}""", 200);
        routes["POST /api/claude-bridge/accounts"] = (bridge.ToJsonString(), 200);
        routes["GET /api/claude-bridge/accounts/acc_bridge/signin"] = ("""{"known":true,"loggedIn":true,"email":"me@example.com","plan":"max","method":null,"organization":null,"error":null}""", 200);
        routes["POST /api/claude-bridge/accounts/acc_bridge/login"] = ("""{"url":"https://claude.ai/login","state":"waiting","message":null}""", 200);
        routes["GET /api/claude-bridge/accounts/acc_bridge/login"] = ("""{"url":null,"state":"done","message":null}""", 200);
        using var s = new Session(provider.ToJsonString(), routes);
        s.Shows(Loc.T("claudeBridge.title"));
        Assert.Contains(Loc.T("claudeBridge.run.parked"), s.Host.Text());
        Assert.Contains(Loc.T("claudeBridge.dir", ("dir", "~/.claude-work")), s.Host.Text());

        s.Host.Type(s.Host.Control(Loc.T("claudeBridge.maxRuns")), "8");
        s.Press(Loc.T("common.save"));
        s.Said("ok " + Loc.T("claudeBridge.saved"));
        Assert.Contains("\"maxRuns\":8", s.Body("PUT /api/claude-bridge/settings"));

        s.Press(Loc.T("claudeBridge.signin.check"));
        s.Shows("me@example.com");
        s.Press(Loc.T("claudeBridge.login"));
        s.Shows("https://claude.ai/login");
        s.Said("ok " + Loc.T("claudeBridge.login.done"));
        s.Hides("https://claude.ai/login");

        s.Host.Type(s.Host.Control(Loc.T("claudeBridge.add.name")), "Home");
        s.Host.Type(s.Host.Control(Loc.T("claudeBridge.add.configDir")), "~/.claude-home");
        s.Press(Loc.T("claudeBridge.add"));
        s.Said("ok " + Loc.T("claudeBridge.added"));
        var body = s.Body("POST /api/claude-bridge/accounts");
        Assert.Contains("\"Home\"", body);
        Assert.Contains("~/.claude-home", body);
        s.Clean();
    }
}
