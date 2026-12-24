using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Shell;
using Astra.Desktop.Components.Kit;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>
/// The plugin renderer against a real view session over a fake server: what is drawn, and the events (with their args) that go back, as in the web's
/// renderer. The behaviour both shells share (conditions, patches, axis ticks) runs over the fixtures the web's tests read.
/// </summary>
public class PluginUiRenderTests
{
    private sealed class FakeServer : HttpMessageHandler
    {
        public JsonObject Tree = [];
        public string Svg = "";

        /// <summary>A plugin installed from a folder: its sessions can be inspected.</summary>
        public bool Dev;

        public List<JsonObject> Events { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Post && path == "/api/plugins/v2/ui/sessions")
                return Json(new JsonObject { ["session"] = "s1", ["rev"] = 1, ["tree"] = Tree.DeepClone(), ["warnings"] = new JsonArray() });
            if (path.EndsWith("/stream", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Silent()) { Headers = { { "Content-Type", "text/event-stream" } } } };
            if (path == "/api/plugins/v2/ui/sessions/s1/inspect" && Dev)
                return Json(new JsonObject { ["plugin"] = "acme.x", ["view"] = "main", ["rev"] = 1, ["tree"] = Tree.DeepClone(), ["warnings"] = new JsonArray("Text.foo is unknown"), ["timeline"] = new JsonArray() });
            if (path.EndsWith("/events", StringComparison.Ordinal))
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                lock (Events) Events.Add(body);
                return Json([]);
            }
            if (path.EndsWith("/assets/logo.svg", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Svg, Encoding.UTF8, "image/svg+xml") };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(JsonObject node) => new(HttpStatusCode.OK) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };

        // An event stream that stays open and says nothing.
        private sealed class Silent : MemoryStream
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }
        }
    }

    /// <summary>One view of the fake server in a window of its own.</summary>
    private sealed class Stage : IDisposable
    {
        private readonly IDisposable _shell;

        public Stage(JsonObject tree, string svg = "", bool dev = false)
        {
            Server = new FakeServer { Tree = tree, Svg = svg, Dev = dev };
            Host = new TestHost(900, 700);
            var client = new ApiClient("http://127.0.0.1:1", Server);
            var context = PageContext.Create(client, UiThread.Instance);
            _shell = PluginShell.Attach(() => null, new PluginV2Api(client, context.Queries, () => "en"), context);
            View = new PluginViewHost { Target = new ViewTarget("acme.x", "main") };
            Host.Mount(new Div { Class = "relative h-full w-full bg-background text-foreground", Children = [new Div { Class = "p-4", Children = [View] }, new OverlayHost()] });
            Host.Until(() => View.Session?.Tree is not null, what: "the view");
            Host.Advance(300);
        }

        public TestHost Host { get; }

        public FakeServer Server { get; }

        public PluginViewHost View { get; }

        public string Text => Host.Text();

        /// <summary>The last event of <paramref name="action"/>, once it arrived.</summary>
        public JsonObject Event(string action)
        {
            JsonObject? hit = null;
            Host.Until(() =>
            {
                lock (Server.Events) hit = Server.Events.LastOrDefault(e => e["action"]?.ToString() == action);
                return hit is not null;
            }, what: "event " + action);
            return hit!;
        }

        public JsonNode Args(string action) => Event(action)["args"]!;

        /// <summary>The name column's cells, top to bottom.</summary>
        public List<string> Names() => [.. Host.All(e => e.Children.Count == 0 || e is AwAUI.UI.TextElement).Select(TestHost.TextOf).Where(t => t is "pear" or "apple" or "fig").Aggregate(new List<string>(), (all, t) =>
        {
            if (all.Count == 0 || all[^1] != t) all.Add(t);
            return all;
        })];

        public Element Leaf(string text) => Host.All(e => TestHost.TextOf(e) == text)[^1];

        public void Dispose()
        {
            Assert.Empty(Host.Diagnostics);
            Host.Dispose();
            _shell.Dispose();
        }
    }

    private static JsonObject On(string action) => new() { ["action"] = action };

    private static JsonObject Node(string type, JsonObject props, params JsonNode[] children) => new() { ["type"] = type, ["key"] = type.ToLowerInvariant(), ["props"] = props, ["children"] = new JsonArray(children) };

    private static JsonObject Label(string text) => new() { ["type"] = "Text", ["props"] = new JsonObject { ["value"] = text } };

    private static JsonArray Rows() =>
    [
        new JsonObject { ["id"] = "a", ["name"] = "pear", ["n"] = 10, ["state"] = "ok" },
        new JsonObject { ["id"] = "b", ["name"] = "apple", ["n"] = 9, ["state"] = "bad" },
        new JsonObject { ["id"] = "c", ["name"] = "fig", ["n"] = 100, ["state"] = "ok" },
    ];

    private static JsonArray Columns() =>
    [
        new JsonObject { ["key"] = "name", ["title"] = "Name", ["sortable"] = true },
        new JsonObject { ["key"] = "n", ["title"] = "N", ["sortable"] = true, ["align"] = "end", ["format"] = "number" },
        new JsonObject
        {
            ["key"] = "state", ["title"] = "State",
            ["cell"] = new JsonObject { ["type"] = "badge", ["labelBy"] = new JsonObject { ["ok"] = "Fine", ["bad"] = "Broken" }, ["toneBy"] = new JsonObject { ["bad"] = "danger" } },
        },
    ];

    [Fact]
    public void A_local_table_sorts_on_its_header_and_tells_the_plugin()
    {
        using var stage = new Stage(Node("Table", new JsonObject { ["columns"] = Columns(), ["rows"] = Rows(), ["onSort"] = On("sorted") }));
        Assert.Equal(["pear", "apple", "fig"], stage.Names());
        Assert.Contains("Fine", stage.Text);
        Assert.Contains("Broken", stage.Text); // labelBy by the raw value

        stage.Host.Click("Name");
        Assert.Equal(["apple", "fig", "pear"], stage.Names());
        Assert.Contains("Name ↑", stage.Text);
        Assert.Equal("""{"key":"name","dir":"asc"}""", stage.Args("sorted")["sort"]!.ToJsonString());

        stage.Host.Click("Name ↑");
        Assert.Equal(["pear", "fig", "apple"], stage.Names());

        // Numbers sort as numbers (9 < 10 < 100), not as text.
        stage.Host.Click("N");
        Assert.Equal(["apple", "pear", "fig"], stage.Names());

        // The sort survives a full rebuild (a collection update, a resize).
        stage.View.Redraw();
        stage.Host.Frame();
        Assert.Equal(["apple", "pear", "fig"], stage.Names());
    }

    [Fact]
    public void A_server_side_table_keeps_the_plugins_order_and_pages_and_selects_through_events()
    {
        using var stage = new Stage(Node("Table", new JsonObject
        {
            ["columns"] = Columns(), ["rows"] = Rows(), ["total"] = 45, ["pageSize"] = 20, ["page"] = 1, ["selection"] = "multiple",
            ["onSelect"] = On("selected"), ["onPage"] = On("paged"), ["onSort"] = On("sorted"),
            ["bulkActions"] = new JsonArray(new JsonObject { ["label"] = "Purge", ["action"] = "purge" }),
        }));
        Assert.Contains("1 / 3", stage.Text);

        stage.Host.Click("Name");
        stage.Event("sorted");
        Assert.Equal(["pear", "apple", "fig"], stage.Names()); // the plugin sorts a server-side table

        List<Element> Boxes() => stage.Host.All(e => e.Role == Role.CheckBox);
        Assert.Equal(4, Boxes().Count); // the header's and one per row
        stage.Host.Click(Boxes()[2]); // row "apple"
        Assert.Equal("""["b"]""", stage.Args("selected")["keys"]!.ToJsonString());
        Assert.Contains(Loc.T("pluginUi.selected", ("count", "1")), stage.Text);

        stage.Host.Click("Purge");
        Assert.Equal("""["b"]""", stage.Args("purge")["keys"]!.ToJsonString());

        stage.Host.Click(Boxes()[0]); // the header box selects every row
        Assert.Contains(Loc.T("pluginUi.selected", ("count", "3")), stage.Text);
        stage.Host.Until(() => stage.Args("selected")["keys"]!.AsArray().Count == 3);
        Assert.Equal("""["a","b","c"]""", stage.Args("selected")["keys"]!.ToJsonString());

        stage.Host.Click(Loc.T("common.next"));
        Assert.Equal(2, stage.Args("paged")["page"]!.GetValue<int>());
        Assert.Equal(20, stage.Args("paged")["pageSize"]!.GetValue<double>());
    }

    [Fact]
    public void Pressing_a_row_selects_it_and_reports_the_row()
    {
        using var stage = new Stage(Node("Table", new JsonObject { ["columns"] = Columns(), ["rows"] = Rows(), ["selection"] = "single", ["onSelect"] = On("selected"), ["onRowPress"] = On("opened") }));
        stage.Host.Click(stage.Leaf("fig"));
        Assert.Equal("c", stage.Args("opened")["key"]!.ToString());
        Assert.Equal("fig", stage.Args("opened")["row"]!["name"]!.ToString());
        Assert.Equal("""["c"]""", stage.Args("selected")["keys"]!.ToJsonString());
    }

    [Fact]
    public void An_empty_table_says_so()
    {
        using var stage = new Stage(Node("Stack", [], Node("Table", new JsonObject { ["columns"] = Columns(), ["rows"] = new JsonArray() }), Label("after")));
        Assert.Contains(Loc.T("pluginUi.empty"), stage.Text);
        Assert.Contains("after", stage.Text);
    }

    [Fact]
    public void A_dev_plugin_gets_the_inspector_beside_its_view()
    {
        using var stage = new Stage(Label("hello"), dev: true);
        var title = Loc.T("pluginUi.inspector.title");
        stage.Host.Until(() => stage.Text.Contains(title, StringComparison.Ordinal));
        stage.View.Redraw();
        stage.Host.Frame();
        Assert.Contains("hello", stage.Text);

        stage.Host.Click(title);
        stage.Host.Until(() => stage.Text.Contains("acme.x · main · rev 1", StringComparison.Ordinal));
        Assert.Contains("\"value\": \"hello\"", stage.Text);
        stage.Host.Click(Loc.T("pluginUi.inspector.warnings"));
        Assert.Contains("Text.foo is unknown", stage.Text);
    }

    [Fact]
    public void A_plugin_from_the_market_has_no_inspector()
    {
        using var stage = new Stage(Label("hello"));
        stage.Host.Advance(500);
        Assert.DoesNotContain(Loc.T("pluginUi.inspector.title"), stage.Text);
    }

    [Fact]
    public void Tabs_show_icons_and_badges_switch_lazily_and_keep_the_choice()
    {
        static JsonObject Tab(string value, string text) => new() { ["type"] = "Tab", ["props"] = new JsonObject { ["value"] = value }, ["children"] = new JsonArray(Label(text)) };
        using var stage = new Stage(Node("Tabs", new JsonObject
        {
            ["name"] = "tab", ["onChange"] = On("switched"),
            ["items"] = new JsonArray(
                new JsonObject { ["value"] = "one", ["label"] = "One", ["icon"] = "house" },
                new JsonObject { ["value"] = "two", ["label"] = "Two", ["badge"] = "3" }),
        }, Tab("one", "first pane"), Tab("two", "second pane")));
        Assert.Contains("first pane", stage.Text);
        Assert.DoesNotContain("second pane", stage.Text); // only the open tab is built

        stage.Host.Click(stage.Host.All(e => e.Role == Role.Tab)[1]);
        Assert.Contains("second pane", stage.Text);
        Assert.DoesNotContain("first pane", stage.Text);
        Assert.Contains("3", TestHost.TextOf(stage.Host.All(e => e.Role == Role.Tab)[1]));
        Assert.Equal("two", stage.Args("switched")["value"]!.ToString());
        Assert.Equal("two", stage.View.Session.Local["tab"]!.ToString());

        stage.View.Redraw();
        stage.Host.Frame();
        Assert.Contains("second pane", stage.Text);
    }

    [Theory]
    [InlineData("./logo.svg", """<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="10" fill="currentColor"/><path d="M6 12h12" stroke="#fff" stroke-width="2"/></svg>""", 24, 24)]
    [InlineData("data:", """<svg viewBox="0 0 10 20"><rect width="10" height="20" fill="#0a0"/></svg>""", 10, 20)]
    public void An_svg_image_is_drawn_from_an_asset_or_a_data_uri(string source, string svg, float width, float height)
    {
        if (source == "data:") source = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
        using var stage = new Stage(Node("Stack", new JsonObject { ["align"] = "start" }, Node("Image", new JsonObject { ["src"] = source, ["alt"] = "Logo", ["radius"] = "md" }), Label("below")), svg);
        Element Image() => stage.Host.All(e => e is ImageElement).Single();
        stage.Host.Until(() => Image().GetBoundingClientRect().Width == width, what: "the picture");
        Assert.Equal(height, Image().GetBoundingClientRect().Height);
        Assert.Equal("Logo", Image().AriaLabel ?? Image().GetAttribute("aria-label") ?? Image().GetAttribute("alt") ?? ((ImageElement)Image()).Alt);
    }

    [Fact]
    public void A_text_field_goes_into_the_local_bag_and_reports_when_it_is_left()
    {
        using var stage = new Stage(Node("Stack", [],
            Node("TextField", new JsonObject { ["name"] = "word", ["a11yLabel"] = "word", ["value"] = "old", ["onChange"] = On("typed") }),
            new JsonObject { ["type"] = "Text", ["props"] = new JsonObject { ["value"] = "shown", ["visible"] = JsonNode.Parse("""{"when":["eq",["local","word"],"new"]}""") } }));
        Assert.DoesNotContain("shown", stage.Text);
        stage.Host.Type(stage.Host.Control("word"), "new");
        Assert.Equal("new", stage.View.Session.Local["word"]!.ToString());
        Assert.Contains("shown", stage.Text); // conditions read the bag at once, with no round trip
        stage.Host.Key(PhysicalKey.Tab, "Tab");
        stage.Host.Advance(1000);
        Assert.Equal("new", stage.Args("typed")["value"]!.ToString());
        Assert.Equal("new", stage.Event("typed")["local"]!["word"]!.ToString());
    }

    [Fact]
    public void A_form_does_not_submit_until_its_required_fields_hold_something()
    {
        using var stage = new Stage(Node("Form", new JsonObject { ["onSubmit"] = On("saved") },
            Node("Field", new JsonObject { ["label"] = "Endpoint", ["required"] = true }, Node("TextField", new JsonObject { ["name"] = "endpoint", ["required"] = true }))));
        stage.Host.Click(Loc.T("pluginUi.save"));
        stage.Host.Advance(300);
        Assert.DoesNotContain(stage.Server.Events, e => e["action"]!.ToString() == "saved");
        stage.Host.Type(stage.Host.Control("Endpoint"), "https://a.example");
        stage.Host.Click(Loc.T("pluginUi.save"));
        Assert.Equal("https://a.example", stage.Args("saved")["values"]!["endpoint"]!.ToString());
    }

    [Fact]
    public void A_confirm_button_asks_before_it_fires()
    {
        using var stage = new Stage(Node("ConfirmButton", new JsonObject { ["label"] = "Delete", ["confirmLabel"] = "Really?", ["onPress"] = On("deleted") }));
        stage.Host.Click("Delete");
        stage.Host.Advance(200);
        Assert.Empty(stage.Server.Events);
        stage.Host.Click("Really?");
        stage.Event("deleted");
    }

    [Fact]
    public void A_shortcut_presses_its_button_but_never_takes_an_app_chord()
    {
        using var stage = new Stage(Node("Stack", [],
            Node("TextField", new JsonObject { ["name"] = "here", ["a11yLabel"] = "here" }),
            Node("Button", new JsonObject { ["label"] = "Go", ["shortcut"] = "mod+shift+g", ["onPress"] = On("went") }),
            new JsonObject { ["type"] = "Button", ["key"] = "refresh", ["props"] = new JsonObject { ["label"] = "Mine", ["shortcut"] = "mod+r", ["onPress"] = On("stolen") } }));
        var mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        stage.Host.Control("here").Focus();
        stage.Host.Key(PhysicalKey.KeyR, "r", mod);
        stage.Host.Key(PhysicalKey.KeyG, "G", mod | KeyModifiers.Shift);
        stage.Event("went");
        Assert.DoesNotContain(stage.Server.Events, e => e["action"]!.ToString() == "stolen");
    }

    [Fact]
    public void Addresses_that_are_not_https_or_in_the_app_go_nowhere()
    {
        using var stage = new Stage(Node("Link", new JsonObject { ["label"] = "bad", ["href"] = "file:///etc/passwd" }));
        stage.Host.Click(stage.Leaf("bad"));
        stage.Host.Advance(300);
        Assert.DoesNotContain(Loc.T("pluginUi.openExternal"), stage.Text);
        stage.View.Link("https://astra-gate.si/docs");
        stage.Host.Advance(300);
        Assert.Contains(Loc.T("pluginUi.openExternal"), stage.Text); // https only after asking
    }

    [Fact]
    public void A_broken_node_and_an_unknown_one_leave_the_rest_of_the_view()
    {
        using var stage = new Stage(Node("Stack", [], new JsonObject { ["type"] = "Nope", ["props"] = new JsonObject() }, Node("Chart", new JsonObject { ["data"] = "x", ["series"] = 4 }), Label("still here")));
        Assert.Contains(Loc.T("pluginUi.unsupported", ("type", "Nope")), stage.Text);
        Assert.Contains("still here", stage.Text);
    }

    [Fact]
    public void Every_component_of_the_vocabulary_is_drawn()
    {
        var known = JsonNode.Parse(File.ReadAllText(Path.Combine(Repo(), "src", "Astra.Plugins", "V2", "Ui", "components.json")))!["components"]!.AsObject().Select(c => c.Key);
        Assert.Empty(known.Except(UiRender.Components));
    }

    [Theory]
    [InlineData("M0 0h10v10H0z", 0, 0, 10, 10)]
    [InlineData("m5 5 l10,0 0,10", 5, 5, 15, 15)]
    [InlineData("M0 10A10 10 0 0 1 20 10", 0, 0, 20, 10)]
    public void Path_data_is_read(string data, float left, float top, float right, float bottom)
    {
        var bounds = SvgPath.Parse(data)!.Bounds;
        Assert.Equal((left, top, right, bottom), ((float)Math.Round(bounds.X, 2), (float)Math.Round(bounds.Y, 2), (float)Math.Round(bounds.Right, 2), (float)Math.Round(bounds.Bottom, 2)));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("M 0")]
    [InlineData("10 10")]
    public void What_is_not_path_data_draws_nothing(string data) => Assert.Null(SvgPath.Parse(data));

    // ---- the behaviour both shells share

    [Fact]
    public void Conditions_match_the_shared_cases() => Assert.All(Cases("conditions"), c =>
        Assert.Equal(c["result"]!.GetValue<bool>(), PluginUiProtocol.EvalWhen(c["expr"], c["local"]!.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value))));

    [Fact]
    public void Patches_match_the_shared_cases() => Assert.All(Cases("patch"), c =>
    {
        var after = PluginUiProtocol.ApplyPatch((JsonObject)c["before"]!.DeepClone(), (JsonArray)c["ops"]!.DeepClone());
        Assert.True(JsonNode.DeepEquals(c["after"], after), $"{c["name"]}: {after.ToJsonString()}");
    });

    [Fact]
    public void Axis_ticks_match_the_shared_cases() => Assert.All(Cases("ticks"), c =>
        Assert.Equal(c["ticks"]!.AsArray().Select(t => t!.GetValue<double>()), PluginUiProtocol.NiceTicks(c["min"]!.GetValue<double>(), c["max"]!.GetValue<double>(), c["count"]!.GetValue<int>())));

    private static IEnumerable<JsonObject> Cases(string file)
        => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "plugin-ui-behavior", file + ".json")))!["cases"]!.AsArray().OfType<JsonObject>();

    private static string Repo()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Astra.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("Astra.sln");
    }
}
