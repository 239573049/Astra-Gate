using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core.Clients;
using Astra.Desktop.Components.Clients;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Clients;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>What was said and asked; every question gets <see cref="Answer"/>.</summary>
internal sealed class RecordedFeedback : IFeedback
{
    public List<string> Said { get; } = [];

    public List<ConfirmRequest> Asked { get; } = [];

    public bool Answer { get; set; } = true;

    public void Success(string title, string? description = null) => Said.Add("ok " + title);

    public void Error(string title, string? description = null) => Said.Add("error " + title);

    public void Info(string title, string? description = null) => Said.Add("info " + title);

    public Task<bool> ConfirmAsync(ConfirmRequest request, CancellationToken ct = default)
    {
        Asked.Add(request);
        return Task.FromResult(Answer);
    }
}

/// <summary>The Clients page driven like a user does, over canned answers whose requests are recorded.</summary>
public sealed class ClientsTests
{
    private const string Codex = "/api/clients/codex";

    /// <summary>A page in a window; <see cref="Routes"/> may be changed between steps.</summary>
    private sealed class Session : IDisposable
    {
        private readonly ShellViewModel _shell;
        private readonly Scenes.AccountsRoutesHandler _handler;

        public Session(string kind = "codex", Dictionary<string, (string Body, int Status)>? routes = null, Action<JsonArray>? edit = null)
        {
            Host = new TestHost();
            Routes = routes ?? new(StringComparer.Ordinal);
            var fixtures = Scenes.Rich();
            List = JsonNode.Parse(fixtures.Overrides["/api/clients"].Body)!.AsArray();
            edit?.Invoke(List);
            Serve();
            _handler = new Scenes.AccountsRoutesHandler(new Scenes.ClientsHandler(fixtures.Handler(), fixtures), Routes);
            (_shell, var view) = Scenes.ClientsShell(_handler, fixtures.Now, kind, Feedback);
            Host.Mount(view);
            Settle();
        }

        public TestHost Host { get; }

        public RecordedFeedback Feedback { get; } = new();

        public Dictionary<string, (string Body, int Status)> Routes { get; }

        /// <summary>The client list the server answers; call <see cref="Serve"/> after a change.</summary>
        public JsonArray List { get; }

        public ClientsPageViewModel Page => (ClientsPageViewModel)_shell.Navigator.Current;

        public JsonObject Client(string kind) => List.OfType<JsonObject>().First(c => (string?)c["kind"] == kind);

        public void Serve() => Routes["GET /api/clients"] = Routes["POST /api/clients/check-updates"] = (List.ToJsonString(), 200);

        public void Settle()
        {
            Host.Await(Page.WhenSettledAsync());
            Host.Advance(100);
        }

        public List<string> Sent(string start)
        {
            lock (_handler.Log) return [.. _handler.Log.Where(l => l.StartsWith(start, StringComparison.Ordinal))];
        }

        /// <summary>The body of the one request that starts with <paramref name="start"/>, once it was sent.</summary>
        public string Body(string start)
        {
            Host.Until(() => Sent(start + " ").Count > 0, what: start);
            return Assert.Single(Sent(start + " "))[(start.Length + 1)..];
        }

        /// <summary>Clicks the topmost control of that name (a sheet's before the page's).</summary>
        public void Press(string name)
        {
            var found = Host.All(e => e.IsFocusable && (e.AriaLabel == name || e.GetAttribute("aria-label") == name || TestHost.TextOf(e) == name));
            Assert.True(found.Count > 0, $"No control \"{name}\". On screen: {Host.Text()}");
            Host.Click(found[^1]);
            Host.Advance(300);
        }

        public void Pick(string select, string option)
        {
            Press(select);
            Host.Click(Host.All(e => e.Role == Role.Option && TestHost.TextOf(e) == option)[0]);
            Host.Advance(300);
        }

        public void Said(string text) => Host.Until(() => Feedback.Said.Contains(text), what: $"\"{text}\" among: {string.Join(" | ", Feedback.Said)}");

        public void Shows(string text) => Host.Until(() => Host.Text().Contains(text, StringComparison.Ordinal), what: text);

        public void Hides(string text) => Host.Until(() => !Host.Text().Contains(text, StringComparison.Ordinal), what: "no " + text);

        public void Clean() => Assert.Empty(Host.Diagnostics);

        public void Dispose()
        {
            _shell.Navigator.Current.Deactivate();
            _shell.Context.Queries.Dispose();
            Host.Dispose();
        }
    }

    private static JsonArray Bound(params string[] ids) => new([.. ids.Select(id => (JsonNode)new JsonObject { ["providerId"] = id, ["accountId"] = null })]);

    private static void BindBoth(JsonArray list) => list.OfType<JsonObject>().First(c => (string?)c["kind"] == "codex")["bindings"] = Bound("prov_openai", "prov_anthropic");

    // ---- options (ClientOptionsGroupTests)

    private static TestHost Control(ClientOptionDescriptor descriptor, OptionValue? value, Action<OptionValue?> set)
    {
        var host = new TestHost(600, 500);
        host.Mount(new Div { Style = "width:400px;height:480px", Children = [new OverlayHost(), ClientOptionsGroup.Control(descriptor, "option", value, (_, v) => set(v))] });
        return host;
    }

    private static void Choose(TestHost host, string option)
    {
        host.Click("option");
        host.Advance(300);
        host.Click(host.All(e => e.Role == Role.Option && TestHost.TextOf(e) == option)[0]);
        host.Advance(300);
    }

    [Fact]
    public void A_preset_select_keeps_a_custom_value_and_clears_the_option()
    {
        var descriptor = new ClientOptionDescriptor("contextWindow", "int", "", "config", ["128000", "400000", "1000000"]);
        OptionValue? edited = new OptionValue.Int(300000);
        using var host = Control(descriptor, edited, v => edited = v);
        var labels = ClientExtras.IntOptionChoices(descriptor, 300000, Loc.T("clients.options.unset"));
        Assert.Contains(labels.Single(l => l.Item1 == "300000").Item2, host.Text());
        Choose(host, labels.Single(l => l.Item1 == "1000000").Item2);
        Assert.Equal(new OptionValue.Int(1000000), edited);
        Choose(host, Loc.T("clients.options.unset"));
        Assert.Null(edited);
        Assert.Empty(host.Diagnostics);
    }

    [Fact]
    public void Enum_switch_and_number_edits_use_the_option_value_types()
    {
        OptionValue? edited = null;
        using (var host = Control(new("reasoningEffort", "enum", "default", "config", ["default", "high", "xhigh"]), null, v => edited = v))
            Choose(host, Loc.T("clients.optionChoice.xhigh"));
        Assert.Equal(new OptionValue.Choice("xhigh"), edited);
        using (var host = Control(new("supportsWebsockets", "bool", "false", "config"), null, v => edited = v)) host.Click("option");
        Assert.Equal(new OptionValue.Bool(true), edited);
        using (var host = Control(new("contextWindow", "int", "", "config"), new OptionValue.Int(5), v => edited = v))
        {
            host.Type(host.Control("option"), "4096");
            Assert.Equal(new OptionValue.Int(4096), edited);
            host.Type(host.Control("option"), "abc");
            Assert.Null(edited);
        }
    }

    // ---- polling (ClientsPollingTests, issue #16)

    [Fact]
    public void Polls_during_an_update_leave_the_panel_alone_until_the_run_ends()
    {
        static string Job(int lines, bool done) => new JsonObject
        {
            ["kind"] = "claude-code", ["action"] = "update", ["state"] = done ? "succeeded" : "running", ["command"] = "claude update", ["startedAt"] = "2026-10-30T00:26:00Z",
            ["finishedAt"] = done ? "2026-10-30T00:27:00Z" : null, ["exitCode"] = done ? 0 : null, ["log"] = new JsonArray([.. Enumerable.Range(0, lines).Select(i => (JsonNode)$"line {i}")]),
            ["hint"] = null, ["elevated"] = false,
        }.ToJsonString();
        static JsonObject Install(bool done) => new()
        {
            ["method"] = "script", ["package"] = null, ["homepageUrl"] = "https://example.com", ["installed"] = true, ["executable"] = "/bin/claude", ["version"] = done ? "2.1.314" : "2.1.312",
            ["latestVersion"] = "2.1.314", ["latestCheckedAt"] = "2026-10-30T00:00:00Z", ["updateAvailable"] = !done, ["updateCommand"] = done ? null : "claude update", ["updateVia"] = "self", ["busy"] = !done,
        };
        const string job = "GET /api/clients/claude-code/install";
        var routes = ClientsData.GatewayMode();
        routes[job] = (Job(1, false), 200);
        using var s = new Session("claude-code", routes, list => list.OfType<JsonObject>().First(c => (string?)c["kind"] == "claude-code")["install"] = Install(false));
        s.Page.Tab = ClientTab.Maintenance;
        s.Settle();
        s.Shows(Loc.T("clients.installLog"));
        var panel = Assert.Single(s.Host.All(e => e.Role == Role.TabList));
        var draws = ClientPanelView.Drawn;

        var polls = s.Sent(job).Count;
        for (var i = 2; i < 6; i++)
        {
            s.Routes[job] = (Job(i, false), 200);
            var before = s.Sent(job).Count;
            s.Host.Until(() => s.Sent(job).Count > before);
        }
        Assert.True(s.Sent(job).Count - polls >= 4);
        s.Host.Advance(100);
        Assert.Equal(draws, ClientPanelView.Drawn);
        Assert.Same(panel, Assert.Single(s.Host.All(e => e.Role == Role.TabList)));

        s.Client("claude-code")["install"] = Install(true);
        s.Serve();
        s.Routes[job] = (Job(6, true), 200);
        s.Said("ok " + Loc.T("clients.updatedToast", ("name", "Claude Code")));
        s.Shows(Loc.T("clients.job.succeeded"));
        s.Shows("2.1.314");
        Assert.True(ClientPanelView.Drawn > draws);
        s.Clean();
    }

    // ---- profiles (ProfileSheetTests)

    [Fact]
    public void The_profiles_sheet_keeps_the_typed_name_when_the_list_arrives()
    {
        using var s = new Session(routes: ClientsData.Connected());
        s.Page.RequestProfiles();
        s.Host.Advance(500);
        s.Host.Type(s.Host.Control(Loc.T("profiles.name")), "Travel");
        s.Routes["GET /api/profiles"] = ("[]", 200);
        s.Host.Await(s.Page.Profiles.RefetchAsync());
        s.Shows(Loc.T("profiles.none"));
        s.Press(Loc.T("profiles.save"));
        Assert.Contains("\"Travel\"", s.Body("POST /api/profiles"));
        s.Said("ok " + Loc.T("profiles.saved", ("name", "Travel")));
        s.Clean();
    }

    [Fact]
    public void Profiles_are_renamed_overwritten_deleted_and_applied()
    {
        using var s = new Session(routes: ClientsData.Connected());
        s.Press(Loc.T("profiles.title"));
        s.Host.Advance(500);
        s.Host.Click(Loc.T("profiles.rename"));
        s.Host.Advance(100);
        s.Host.Type(s.Host.Control(Loc.T("profiles.name")), "Office");
        s.Host.Key(PhysicalKey.Enter, "Enter");
        s.Said("ok " + Loc.T("profiles.saved", ("name", "Office")));
        Assert.Contains("\"Office\"", s.Body("PUT /api/profiles/p1"));

        s.Host.Click(Loc.T("profiles.overwrite"));
        s.Said("ok " + Loc.T("profiles.saved", ("name", "Work")));
        Assert.Equal(2, s.Sent("PUT /api/profiles/p1").Count);

        s.Host.Click(Loc.T("profiles.delete"));
        s.Body("DELETE /api/profiles/p1");
        Assert.Equal(2, s.Feedback.Asked.Count);
        Assert.True(s.Feedback.Asked[1].Destructive);
        s.Settle();

        s.Host.Click(Loc.T("profiles.apply"));
        s.Host.Advance(500);
        s.Shows("mcp_servers");
        Assert.DoesNotContain("OpenCode " + Loc.T("profiles.action.unchanged"), s.Host.Text());
        s.Press(Loc.T("profiles.apply"));
        s.Body("POST /api/profiles/p1/apply");
        s.Said("ok " + Loc.T("profiles.appliedPartial", ("name", "Work"), ("count", 1)));
        s.Hides("mcp_servers");
        s.Clean();
    }

    // ---- the list

    [Fact]
    public void The_list_filters_searches_folds_and_selects()
    {
        using var s = new Session();
        Assert.Empty(s.Host.All(e => e.IsFocusable && e.AriaLabel == "Gemini CLI"));
        var title = Loc.T("clients.group.notInstalled") + " · 1";
        s.Press(Loc.T("clients.group.expand", ("group", title)));
        s.Press("Gemini CLI");
        Assert.Equal("gemini-cli", s.Page.SelectedKind);
        s.Shows(Loc.T("clients.notDetected"));

        s.Press(Loc.T("clients.filter.attention", ("count", 3)));
        Assert.Empty(s.Host.All(e => e.IsFocusable && e.AriaLabel == "Zed"));
        s.Press("Crush");
        Assert.Equal("crush", s.Page.SelectedKind);
        s.Press(Loc.T("clients.filter.all", ("count", 7)));
        s.Host.Type(s.Host.Control(Loc.T("clients.search")), "zed");
        Assert.Empty(s.Host.All(e => e.IsFocusable && e.AriaLabel == "Codex"));
        s.Press("Zed");
        Assert.Equal("zed", s.Page.SelectedKind);
        s.Host.Type(s.Host.Control(Loc.T("clients.search")), "nothing");
        Assert.Contains(Loc.T("clients.filter.empty"), s.Host.Text());
        s.Clean();
    }

    [Fact]
    public void Checking_for_updates_says_what_was_found()
    {
        using var s = new Session();
        s.Press(Loc.T("clients.checkUpdates"));
        s.Said("info " + Loc.T("clients.updatesFound", ("count", 1)));
        Assert.Contains("true", s.Sent("POST /api/clients/check-updates")[^1]);
    }

    // ---- routing

    [Fact]
    public void A_provider_is_added_from_the_picker_and_removed()
    {
        using var s = new Session();
        s.Routes[$"PUT {Codex}/bindings"] = ("", 204);
        s.Press(Loc.T("clients.addProvider"));
        s.Host.Type(s.Host.Control(Loc.T("clients.searchProviders")), "anthr");
        s.Host.Key(PhysicalKey.Enter, "Enter");
        var body = s.Body($"PUT {Codex}/bindings");
        Assert.True(body.IndexOf("prov_openai", StringComparison.Ordinal) < body.IndexOf("prov_anthropic", StringComparison.Ordinal), body);
        s.Settle();
        Assert.Single(s.Feedback.Said);
        s.Press(Loc.T("clients.removeProvider", ("provider", "OpenAI")));
        s.Host.Until(() => s.Sent($"PUT {Codex}/bindings").Count == 2);
        Assert.DoesNotContain("prov_openai", s.Sent($"PUT {Codex}/bindings")[1]);
        s.Clean();
    }

    [Fact]
    public void Providers_reorder_by_dragging_and_by_the_arrow_keys_and_a_failed_save_reverts()
    {
        using var s = new Session(edit: BindBoth);
        s.Routes[$"PUT {Codex}/bindings"] = ("", 204);
        Element Grip(string provider) => s.Host.All(e => e.IsFocusable && e.AriaLabel == Loc.T("clients.dragToReorder", ("provider", provider)))[0];
        bool First(string provider, string other) => Grip(provider).GetBoundingClientRect().Y < Grip(other).GetBoundingClientRect().Y;
        Assert.True(First("OpenAI", "Anthropic"));

        var from = Grip("OpenAI").GetBoundingClientRect().Center;
        var to = Grip("Anthropic").GetBoundingClientRect().Center;
        var time = TimeSpan.FromSeconds(30);
        void Pointer(RawPointerEventType type, Point at, PointerButtons changed, PointerButtons held)
        {
            time += TimeSpan.FromMilliseconds(16);
            s.Host.Root.Input.DispatchPointer(new RawPointerEvent(type, PointerType.Mouse, 1, at, changed, held, KeyModifiers.None, time));
            s.Host.Frame();
        }
        Pointer(RawPointerEventType.Move, from, PointerButtons.None, PointerButtons.None);
        Pointer(RawPointerEventType.Down, from, PointerButtons.Left, PointerButtons.Left);
        Pointer(RawPointerEventType.Move, new Point(from.X, from.Y + 2), PointerButtons.None, PointerButtons.Left);
        Pointer(RawPointerEventType.Move, new Point(from.X, to.Y + 6), PointerButtons.None, PointerButtons.Left);
        Assert.Empty(s.Sent($"PUT {Codex}/bindings"));
        Pointer(RawPointerEventType.Up, new Point(from.X, to.Y + 6), PointerButtons.Left, PointerButtons.None);
        var body = s.Body($"PUT {Codex}/bindings");
        Assert.True(body.IndexOf("prov_anthropic", StringComparison.Ordinal) < body.IndexOf("prov_openai", StringComparison.Ordinal), body);
        s.Settle();
        Assert.True(First("Anthropic", "OpenAI"));

        s.Routes[$"PUT {Codex}/bindings"] = ("""{"error":"nope"}""", 400);
        Grip("OpenAI").Focus();
        s.Host.Key(PhysicalKey.ArrowUp, "ArrowUp");
        s.Said("error nope");
        s.Settle();
        Assert.Equal(2, s.Sent($"PUT {Codex}/bindings").Count);
        Assert.True(First("Anthropic", "OpenAI"));
        s.Clean();
    }

    [Fact]
    public void Direct_mode_is_a_pending_change_that_can_be_discarded_or_previewed_and_applied()
    {
        using var s = new Session();
        s.Routes[$"POST {Codex}/enable"] = (s.Client("codex").ToJsonString(), 200);
        s.Press(Loc.T("clients.connectionMode.direct"));
        s.Shows(Loc.T("clients.direct.bannerTitle"));
        s.Shows(Loc.T("clients.pending", ("count", 1)));
        s.Press(Loc.T("clients.pending.discard"));
        s.Hides(Loc.T("clients.direct.bannerTitle"));
        s.Hides(Loc.T("clients.pending", ("count", 1)));

        s.Press(Loc.T("clients.connectionMode.direct"));
        s.Press(Loc.T("clients.pending.apply"));
        s.Shows("qwen3-coder");
        Assert.Contains("\"direct\"", s.Body($"POST {Codex}/preview-enable"));
        Assert.Empty(s.Sent($"POST {Codex}/enable"));
        s.Press(Loc.T("common.apply"));
        Assert.Contains("prov_openai", s.Body($"POST {Codex}/enable"));
        s.Said("ok " + Loc.T("clients.enabledToast", ("name", "Codex")));
        s.Hides("qwen3-coder");
        s.Clean();
    }

    [Fact]
    public void Claude_codes_direct_panel_switches_the_mode()
    {
        using var s = new Session("claude-code");
        s.Routes["PUT /api/clients/claude-code/direct"] = ("""{"mode":"gateway","accountId":null,"accounts":[]}""", 200);
        s.Shows(ClaudeDirectLogic.LaunchCommand);
        s.Press(Loc.T("clients.claudeDirect.gateway"));
        Assert.Contains("\"gateway\"", s.Body("PUT /api/clients/claude-code/direct"));
        s.Shows(Loc.T("clients.tab.models"));
        s.Clean();
    }

    // ---- models and options

    [Fact]
    public void The_default_model_waits_in_the_bar_and_the_shortlist_saves_on_its_own()
    {
        using var s = new Session();
        s.Routes[$"PUT {Codex}/shortlist"] = ("", 204);
        s.Press(Loc.T("clients.tab.models"));
        s.Settle();
        s.Pick(Loc.T("clients.defaultModel"), "gpt-4.1");
        s.Shows(Loc.T("clients.pending", ("count", 1)));
        s.Press(Loc.T("clients.pending.discard"));

        s.Press("o4-mini");
        s.Shows(Loc.T("clients.shortlist.summary", ("count", 1), ("total", 5)));
        s.Press(Loc.T("common.apply"));
        Assert.Contains("o4-mini", s.Body($"PUT {Codex}/shortlist"));
        s.Said("ok " + Loc.T("common.saved"));
        s.Press(Loc.T("clients.shortlist.clear"));
        s.Shows(Loc.T("clients.shortlist.empty"));
        s.Clean();
    }

    [Fact]
    public void Options_and_protocols_are_sent_with_the_preview()
    {
        using var s = new Session("zed");
        s.Press(Loc.T("clients.tab.options"));
        s.Press(Loc.T("clients.option.disablePromptCaching"));
        s.Host.Type(s.Host.Control(Loc.T("clients.option.contextWindow")), "64000");
        s.Press(Loc.T("clients.pending.apply"));
        var body = s.Body("POST /api/clients/zed/preview-enable");
        Assert.Contains("64000", body);
        Assert.Contains("\"disablePromptCaching\":true", body);
        s.Clean();
    }

    // ---- enable, disable, repair, backups, install

    [Fact]
    public void Disabling_offers_to_force_what_drifted()
    {
        using var s = new Session();
        var client = s.Client("codex").ToJsonString();
        s.Routes[$"POST {Codex}/disable"] = ($$"""{"restored":[],"drifted":["model"],"client":{{client}}}""", 200);
        s.Routes[$"POST {Codex}/force-restore"] = ($$"""{"restored":["model"],"drifted":[],"client":{{client}}}""", 200);
        s.Press(Loc.T("clients.disableRestore"));
        s.Said("ok " + Loc.T("clients.disabledToast", ("name", "Codex")));
        s.Body($"POST {Codex}/disable");
        s.Body($"POST {Codex}/force-restore");
        Assert.Equal([Loc.T("clients.disableConfirm", ("name", "Codex")), Loc.T("clients.driftTitle")], s.Feedback.Asked.Select(a => a.Title));

        s.Feedback.Answer = false;
        s.Press(Loc.T("clients.disableRestore"));
        s.Settle();
        s.Body($"POST {Codex}/disable");
    }

    [Fact]
    public void An_unreadable_config_is_repaired()
    {
        using var s = new Session("crush");
        s.Routes["POST /api/clients/crush/repair"] = ("", 204);
        s.Press(Loc.T("clients.repair.action"));
        s.Said("ok " + Loc.T("clients.repair.done", ("name", "Crush")));
        s.Clean();
    }

    [Fact]
    public void A_backup_is_restored_after_a_confirmation()
    {
        using var s = new Session();
        s.Routes[$"POST {Codex}/backups/b3/restore"] = ("", 204);
        s.Press(Loc.T("clients.tab.maintenance"));
        s.Press(Loc.T("clients.backups"));
        s.Shows(Loc.T("clients.firstWrite"));
        s.Host.Click(Loc.T("clients.restore"));
        s.Said("ok " + Loc.T("clients.restored"));
        Assert.True(Assert.Single(s.Feedback.Asked).Destructive);
        s.Clean();
    }

    [Fact]
    public void An_update_shows_its_command_first_then_its_output_and_can_be_stopped()
    {
        static string Job(string state) => $$"""
            {"kind":"codex","action":"update","state":"{{state}}","command":"npm install -g @openai/codex@latest","startedAt":"2026-10-26T11:59:30Z","finishedAt":null,"exitCode":null,"log":["fetching"],"hint":null,"elevated":false}
            """;
        using var s = new Session();
        s.Routes[$"POST {Codex}/install"] = (Job("running"), 200);
        s.Routes[$"POST {Codex}/install/cancel"] = (Job("cancelled"), 200);
        s.Press(Loc.T("clients.updateTo", ("version", "1.5.0")));
        s.Host.Advance(300);
        s.Shows("npm install -g @openai/codex@latest");
        Assert.Empty(s.Sent($"POST {Codex}/install"));
        s.Routes[$"GET {Codex}/install"] = (Job("running"), 200);
        s.Press(Loc.T("clients.installStart"));
        s.Shows("fetching");
        Assert.Contains("\"update\"", s.Body($"POST {Codex}/install"));
        s.Routes[$"GET {Codex}/install"] = (Job("cancelled"), 200);
        s.Press(Loc.T("clients.installStop"));
        s.Body($"POST {Codex}/install/cancel");
        s.Shows(Loc.T("common.done"));
        s.Press(Loc.T("common.done"));
        s.Host.Advance(1000);
        s.Hides("fetching");
        s.Clean();
    }

    // ---- the unified gateway

    [Fact]
    public void A_join_link_is_confirmed_then_clients_are_picked_and_reported()
    {
        using var s = new Session(routes: ClientsData.Connected());
        s.Page.RequestConnect(ClientsData.Link);
        s.Host.Advance(500);
        Assert.Empty(s.Sent("POST /api/connect/join"));
        s.Press(Loc.T("connect.link.continue"));
        s.Shows(Loc.T("connect.pick.title"));
        Assert.Contains("code-1", s.Body("POST /api/connect/join"));
        s.Press("Zed");
        s.Press(Loc.T("connect.pick.apply", ("n", 6)));
        s.Shows(Loc.T("connect.done.failed", ("name", "Crush"), ("error", "boom")));
        var body = s.Body("POST /api/connect/apply");
        Assert.Contains("codex", body);
        Assert.DoesNotContain("zed", body);
        s.Press(Loc.T("common.done"));
        s.Host.Advance(1000);
        s.Hides(Loc.T("connect.done.title"));
        s.Clean();
    }

    [Fact]
    public void A_dead_link_says_so_and_a_key_works_instead()
    {
        using var s = new Session(routes: ClientsData.Connected());
        var joined = s.Routes["POST /api/connect/join"];
        s.Routes["POST /api/connect/join"] = ("""{"error":"dead"}""", 410);
        s.Page.RequestConnect(ClientsData.Link);
        s.Host.Advance(500);
        s.Press(Loc.T("connect.link.continue"));
        s.Shows(Loc.T("common.error"));
        s.Press(Loc.T("connect.useKey"));
        s.Routes["POST /api/connect/join"] = joined;
        s.Host.Type(s.Host.Control(Loc.T("connect.key")), "sk-mine");
        s.Press(Loc.T("connect.verify"));
        s.Shows(Loc.T("connect.pick.title"));
        var body = s.Sent("POST /api/connect/join")[^1];
        Assert.Contains("sk-mine", body);
        Assert.Contains("https://astra.example.com", body);
        s.Clean();
    }

    [Fact]
    public void Leaving_the_gateway_asks_first()
    {
        using var s = new Session(routes: ClientsData.Connected());
        s.Feedback.Answer = false;
        s.Press(Loc.T("connect.leave"));
        Assert.Empty(s.Sent("POST /api/connect/leave"));
        s.Feedback.Answer = true;
        s.Press(Loc.T("connect.leave"));
        s.Said("ok " + Loc.T("connect.leave.done"));
        s.Body("POST /api/connect/leave");
        s.Clean();
    }
}
