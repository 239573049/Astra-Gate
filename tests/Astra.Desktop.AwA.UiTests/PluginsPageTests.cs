using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The Plugins page, the v2 section, plugin pages and the command palette driven in the app's shell: what each control asks the server.</summary>
public class PluginsPageTests
{
    private const string V2 = """
        {"plugins":[{"id":"acme.guard","spec":"/p/guard","version":"2.1.0","name":"Acme Guard","description":"Checks words","permissions":["net:https://api.acme.example"],"optionalPermissions":[],"granted":[],
          "missing":["net:https://api.acme.example"],"sensitive":["net:https://api.acme.example"],"enabled":true,"running":false,"healthy":true,
          "contributes":{"pages":[],"slots":[],"menus":[],"commands":[{"plugin":"acme.guard","id":"scan","title":"Scan now","keybinding":"mod+shift+g"}],"settings":[],"hooks":[],"jobs":[]},
          "configuration":{"properties":[{"name":"mode","title":"Mode","type":"string","enum":["mask","reject"]},{"name":"key","title":"Key","type":"string","secret":true},{"name":"loud","title":"Loud","type":"boolean"}]},
          "settings":{"mode":"mask","loud":false},"secretsSet":["key"],"counters":{},"warnings":[],"dev":true,"replaces":[]}],
         "contributions":{"pages":[{"plugin":"acme.guard","id":"rules","title":"Guard rules","nav":"main","routes":[{"path":"","view":"main"},{"path":"rule/:id","view":"rule"}]}],"slots":[],
          "menus":[{"plugin":"acme.guard","menu":"command.palette","command":"scan","title":"Scan now"}],
          "commands":[{"plugin":"acme.guard","id":"scan","title":"Scan now","keybinding":"mod+shift+g"}],"settings":[],"hooks":[],"jobs":[]},
         "requests":[]}
        """;

    /// <summary>The app at a route, over fixtures plus answers for writes; what was asked of the server is recorded.</summary>
    private sealed class App : IDisposable
    {
        private readonly Recorder _server;

        public App(AppRoute route, string? param = null, FixtureSet? fixtures = null)
        {
            Host = new TestHost();
            var set = fixtures ?? PluginData.Fixtures();
            _server = new Recorder(set.Handler());
            var api = Scenes.FixtureApi(_server);
            var context = PageContext.Create(api, UiThread.Instance, clock: new FixedClock(set.Now));
            var connection = new ConnectionViewModel(null, api, context.Queries);
            connection.AssumeConnected("http://127.0.0.1:17321");
            Shell = new ShellViewModel(DesktopPrefs.InMemory(), connection, context, AppModules.All);
            Shell.Navigator.Navigate(route, param);
            Host.Mount(new ShellView { Shell = Shell });
            Settle();
        }

        public TestHost Host { get; }

        public ShellViewModel Shell { get; }

        public Dictionary<string, string> Answers => _server.Answers;

        public void Settle()
        {
            Host.Await(Shell.Context.Queries.WhenIdleAsync());
            Host.Advance(1000);
        }

        /// <summary>The body of a write once it was sent.</summary>
        public JsonNode? Sent(string request)
        {
            JsonNode? body = null;
            Host.Until(() =>
            {
                lock (_server.Writes) return _server.Writes.TryGetValue(request, out body);
            }, what: request);
            return body;
        }

        public void Dispose()
        {
            Assert.Empty(Host.Diagnostics);
            Shell.Navigator.Current.Deactivate();
            Shell.Context.Queries.Dispose();
            Host.Dispose();
        }
    }

    private sealed class Recorder(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public Dictionary<string, JsonNode?> Writes { get; } = [];

        public Dictionary<string, string> Answers { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get) return await base.SendAsync(request, cancellationToken);
            var name = $"{request.Method} {request.RequestUri!.AbsolutePath}";
            var text = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Writes) Writes[name] = text.Length > 0 ? JsonNode.Parse(text) : null;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answers.GetValueOrDefault(name, "{}"), Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public void Adding_a_plugin_posts_its_spec_and_shows_the_job()
    {
        using var app = new App(AppRoute.Plugins, fixtures: PluginData.Fixtures().Override("/api/plugins/jobs/j1", PluginData.JobRunning));
        app.Answers["POST /api/plugins"] = PluginData.JobRunning;
        app.Host.Click(Loc.T("plugins.add"));
        app.Host.Advance(500);
        app.Host.Type(app.Host.Control(Loc.T("plugins.spec")), "github:someone/plugin");
        app.Host.Click(Loc.T("plugins.install"));
        Assert.Equal("github:someone/plugin", app.Sent("POST /api/plugins")!["spec"]!.ToString());
        app.Host.Until(() => app.Host.Text().Contains(Loc.T("plugins.job.title"), StringComparison.Ordinal));
        app.Host.Until(() => app.Host.Text().Contains("verifying sha256", StringComparison.Ordinal));
        Assert.DoesNotContain(Loc.T("plugins.addTitle"), app.Host.All(e => e.Role == Role.Dialog).Select(TestHost.TextOf).LastOrDefault() ?? "");
    }

    [Fact]
    public void Broken_options_are_refused_and_good_ones_saved()
    {
        using var app = new App(AppRoute.Plugins);
        app.Answers.Add("PATCH /api/plugins", PluginData.List(PluginData.Installed, PluginData.BunReady));
        app.Host.Click(Loc.T("common.more"));
        app.Host.Advance(300);
        app.Host.Click(Loc.T("plugins.options"));
        app.Host.Advance(500);
        app.Host.Type(app.Host.Control(Loc.T("plugins.options")), "{ nope");
        app.Host.Click(Loc.T("common.save"));
        app.Host.Advance(300);
        Assert.Contains(Loc.T("plugins.optionsTitle", ("name", "word-guard")), app.Host.Text());
        app.Host.Type(app.Host.Control(Loc.T("plugins.options")), """{"words":["x"]}""");
        app.Host.Click(Loc.T("common.save"));
        Assert.Equal("""{"words":["x"]}""", app.Sent("PATCH /api/plugins")!["options"]!.ToJsonString());
    }

    [Fact]
    public void Importing_from_magpie_takes_the_sign_ins_only_when_asked()
    {
        using var app = new App(AppRoute.Plugins);
        app.Answers["POST /api/plugins/import-magpie"] = PluginData.JobRunning;
        app.Host.Click(Loc.T("plugins.magpie.import"));
        app.Host.Advance(500);
        app.Host.Click(app.Host.All(e => e.Role == Role.Switch)[^1]);
        app.Host.Click(Loc.T("plugins.magpie.import"), 1);
        Assert.True(app.Sent("POST /api/plugins/import-magpie")!["signIns"]!.GetValue<bool>());
    }

    [Fact]
    public void The_market_filters_by_kind_searches_and_installs_a_result()
    {
        using var app = new App(AppRoute.Plugins, "market");
        app.Answers["POST /api/plugins"] = PluginData.JobRunning;
        Assert.Contains("Aider", app.Host.Text());
        app.Host.Click(app.Host.All(e => e.Role == Role.TextBox || e is AwAUI.UI.InputElement)[0]);
        app.Host.Type(app.Host.All(e => e.Role == Role.TextBox || e is AwAUI.UI.InputElement)[0], "word");
        app.Host.Until(() => app.Host.Text().Contains("magpie-wordlist", StringComparison.Ordinal));
        app.Host.Click(Loc.T("plugins.install"), 1);
        Assert.Equal("github:someone/magpie-wordlist", app.Sent("POST /api/plugins")!["spec"]!.ToString());
    }

    [Fact]
    public void A_v2_plugin_is_granted_and_configured_from_its_row()
    {
        using var app = new App(AppRoute.Plugins, fixtures: PluginData.Fixtures().Override("/api/plugins/v2", V2));
        app.Answers["POST /api/plugins/v2/acme.guard/grant"] = V2;
        app.Host.Click(Loc.T("pluginUi.grant"));
        app.Host.Advance(500);
        Assert.Contains("net:https://api.acme.example", app.Host.Text());
        app.Host.Click(Loc.T("pluginUi.allow"));
        Assert.Equal("""["net:https://api.acme.example"]""", app.Sent("POST /api/plugins/v2/acme.guard/grant")!["permissions"]!.ToJsonString());
        app.Settle();

        app.Host.Click(Loc.T("pluginUi.settings"), 1); // the first is the sidebar's
        app.Host.Advance(500);
        app.Host.Type(app.Host.Control("Key"), "s3cret");
        app.Host.Click("Loud");
        app.Host.Click(Loc.T("pluginUi.save"));
        var saved = app.Sent("PUT /api/plugins/v2/acme.guard/settings")!;
        Assert.Equal("s3cret", saved["secrets"]!["key"]!.ToString());
        Assert.True(saved["values"]!["loud"]!.GetValue<bool>());
        Assert.Equal("mask", saved["values"]!["mode"]!.ToString());
    }

    [Fact]
    public void The_palette_filters_moves_and_opens_a_plugin_page()
    {
        using var app = new App(AppRoute.Tokens, fixtures: PluginData.Fixtures().Override("/api/plugins/v2", V2));
        var mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        app.Host.Click(app.Host.Control(Loc.T("nav.tokens")));
        app.Host.Key(PhysicalKey.KeyK, "k", mod);
        app.Host.Advance(500);
        var input = app.Host.Control(Loc.T("palette.placeholder"));
        app.Host.Type(input, "zzz");
        Assert.Contains(Loc.T("palette.empty"), app.Host.Text());
        app.Host.Type(input, "acme.guard");
        Assert.Equal(["Guard rules", "Scan now"], app.Host.All(e => e.Role == Role.Option).Select(e => e.AriaLabel!));
        app.Host.Key(PhysicalKey.ArrowDown, "ArrowDown");
        app.Host.Key(PhysicalKey.ArrowUp, "ArrowUp");
        app.Host.Key(PhysicalKey.Enter, "Enter");
        app.Host.Advance(500);
        Assert.Equal(AppRoute.PluginPage, app.Shell.Navigator.Current.Route);
        Assert.Equal("acme.guard/rules", app.Shell.Navigator.Current.Param);
        Assert.Equal("Guard rules", app.Shell.Navigator.Current.Title);
    }

    [Fact]
    public void A_plugin_commands_keybinding_runs_it()
    {
        using var app = new App(AppRoute.Tokens, fixtures: PluginData.Fixtures().Override("/api/plugins/v2", V2));
        app.Answers["POST /api/plugins/v2/acme.guard/commands/scan"] = """{"result":"3 hits"}""";
        app.Host.Click(app.Host.Control(Loc.T("nav.tokens")));
        app.Host.Key(PhysicalKey.KeyG, "G", (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control) | KeyModifiers.Shift);
        app.Sent("POST /api/plugins/v2/acme.guard/commands/scan");
        app.Host.Until(() => app.Host.Text().Contains("3 hits", StringComparison.Ordinal));
    }

    [Fact]
    public void A_plugin_page_opens_the_view_its_path_names()
    {
        using var app = new App(AppRoute.PluginPage, "acme.guard/rules/rule/a%20b?tab=x", PluginData.Fixtures().Override("/api/plugins/v2", V2));
        var opened = app.Sent("POST /api/plugins/v2/ui/sessions")!;
        Assert.Equal("rule", opened["view"]!.ToString());
        Assert.Equal("a b", opened["params"]!["id"]!.ToString());
        Assert.Equal("x", opened["query"]!["tab"]!.ToString());
    }

    [Fact]
    public void A_plugin_page_that_went_away_says_so()
    {
        using var app = new App(AppRoute.PluginPage, "acme.guard/none", PluginData.Fixtures().Override("/api/plugins/v2", V2));
        Assert.Contains(Loc.T("pluginUi.notFound"), app.Host.Text());
    }

    [Fact]
    public void The_gallery_lists_components_and_reports_what_they_fire()
    {
        var scenes = Astra.Plugins.V2.Ui.UiGallery.Scenes().ToJsonString();
        using var app = new App(AppRoute.PluginGallery, "Button", Scenes.Fixtures().Override("/api/plugins/v2/ui/scenes", scenes));
        Assert.Contains("Button/default", app.Host.Text());
        app.Host.Click("Save");
        app.Host.Advance(300);
        Assert.Contains("Button/default: ", app.Host.Text());
        app.Host.Click("dark");
        app.Host.Click("tray");
        app.Host.Advance(300);
        Assert.Contains("Button/default", app.Host.Text());
    }
}
