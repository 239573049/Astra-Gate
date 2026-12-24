using Astra.Desktop.Components.Traces;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.Pages.Traces;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;
using AwA.Arc;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The Traces page driven as a user would: the three views, the canvas (select, drag, pan, zoom, fit), the inspector, the activity feed, a session, a request.</summary>
public class TracesPageTests
{
    private sealed record Stage(TestHost Host, ShellViewModel Shell, RecordingHandler Handler) : IDisposable
    {
        public TracesPageViewModel Page => (TracesPageViewModel)Shell.Navigator.Current;

        public T View<T>() where T : TraceViewModel => (T)Page.View;

        public Element Node(string id) => Host.All(e => e.GetAttribute("data-node") == id).Single();

        public Element Pane => Host.All(e => e.GetAttribute("data-slot") == "trace-pane").Single();

        // the first "fit" button is the zoom itself
        public string Zoom => TestHost.TextOf(Host.Control(Loc.T("traces.canvas.fit")));

        public void Dispose()
        {
            Shell.Navigator.Current.Deactivate();
            Shell.Context.Queries.Dispose();
            Host.Dispose();
            TraceInspectorSwitch.Set(false);
            TraceLayouts.Write("topology", new Dictionary<string, Pt>());
            TracePrefs.ActivityRail = true;
            ArcTheme.Apply(t => t.Motion(ArcMotionLevel.Full));
        }
    }

    private static Stage Open(string? param = null, bool motion = false, FixtureSet? fixtures = null, int height = 900)
    {
        TraceInspectorSwitch.Set(false);
        var host = new TestHost(1440, height);
        ArcTheme.Apply(t => t.Motion(motion ? ArcMotionLevel.Full : ArcMotionLevel.Off));
        fixtures ??= Scenes.TracesData();
        var handler = new RecordingHandler(fixtures.Handler());
        var shell = Scenes.BuildRequestsShell(fixtures, null, handler);
        shell.Navigator.Navigate(AppRoute.Traces, param);
        host.Mount(new ShellView { Shell = shell });
        var stage = new Stage(host, shell, handler);
        stage.Page.Services.TimeZone = TimeZoneInfo.Utc;
        Settle(stage);
        return stage;
    }

    private static void Settle(Stage stage)
    {
        stage.Host.Await(stage.Shell.Context.Queries.WhenIdleAsync());
        stage.Host.Advance(300);
    }

    [Fact]
    public void The_header_switches_between_the_three_views()
    {
        using var s = Open();
        Assert.IsType<TopologyViewModel>(s.Page.View);
        s.Host.Click(Loc.T("traces.tab.sessions"));
        Settle(s);
        Assert.IsType<SessionsListViewModel>(s.Page.View);
        Assert.Contains("codex:7f3e2a91", s.Host.Text());
        s.Host.Click(Loc.T("traces.tab.requests"));
        Settle(s);
        Assert.IsType<RecentRequestsViewModel>(s.Page.View);
        Assert.Contains(Loc.T("traces.request.pick"), s.Host.Text());
        Assert.Empty(s.Host.Diagnostics);
    }

    [Fact]
    public void Clicking_a_node_selects_it_and_the_details_switch_shows_and_hides_its_inspector()
    {
        using var s = Open();
        s.Host.Click(s.Node("provider:prov_anthropic"));
        Assert.Equal("provider:prov_anthropic", s.View<TopologyViewModel>().Selected);
        Assert.DoesNotContain(Loc.T("traces.account.title"), s.Host.Text());
        s.Host.Click(Loc.T("traces.canvas.details"));
        Assert.Contains(Loc.T("traces.account.title"), s.Host.Text());
        s.Host.Click(Loc.T("traces.canvas.close"));
        Assert.False(TraceInspectorSwitch.On);
        Assert.DoesNotContain(Loc.T("traces.account.title"), s.Host.Text());
        Assert.Empty(s.Host.Diagnostics);
    }

    [Fact]
    public void A_node_under_the_pointer_gets_an_accent_border()
    {
        using var s = Open();
        string? Border() => s.Host.All(e => e.Parent is { } g && g.GetAttribute("class")?.StartsWith("group relative", StringComparison.Ordinal) == true && g.Parent?.GetAttribute("data-node") == "provider:prov_openai")[0]
            .ComputedStyle?.BorderTopColor.ToString();
        var before = Border();
        s.Host.Hover(s.Node("provider:prov_openai"));
        s.Host.Advance(300);
        Assert.NotEqual(before, Border());
    }

    [Fact]
    public void A_dragged_node_stays_where_it_was_dropped_until_the_layout_is_reset()
    {
        using var s = Open();
        var before = s.Node("provider:prov_openai").GetBoundingClientRect();
        s.Host.Drag(before.Center, new Point(before.Center.X - 30, before.Center.Y + 20), new Point(before.Center.X - 60, before.Center.Y + 45));
        var after = s.Node("provider:prov_openai").GetBoundingClientRect();
        Assert.InRange(after.Left, before.Left - 61.5, before.Left - 58.5);
        Assert.InRange(after.Top, before.Top + 43.5, before.Top + 46.5);
        Assert.Null(s.View<TopologyViewModel>().Selected);
        // remembered: leaving and coming back finds it there
        var kept = TraceLayouts.Read("topology")["provider:prov_openai"];
        s.Host.Click(Loc.T("traces.tab.sessions"));
        Settle(s);
        s.Host.Click(Loc.T("traces.tab.topology"));
        Settle(s);
        Assert.Equal(kept, TraceLayouts.Read("topology")["provider:prov_openai"]);
        s.Host.Click(Loc.T("traces.canvas.resetLayout"));
        s.Host.Advance(300);
        Assert.Empty(TraceLayouts.Read("topology"));
        Assert.InRange(s.Node("provider:prov_openai").GetBoundingClientRect().Left, before.Left - 1, before.Left + 1);
        Assert.Empty(s.Host.Diagnostics);
    }

    [Fact]
    public void Dragging_the_background_and_the_wheel_pan_and_a_modified_wheel_zooms()
    {
        using var s = Open();
        var pane = s.Pane.GetBoundingClientRect();
        var from = new Point(pane.Left + 60, pane.Top + 120);
        var node = s.Node("astra").GetBoundingClientRect();
        s.Host.Drag(from, new Point(from.X + 40, from.Y + 30));
        var panned = s.Node("astra").GetBoundingClientRect();
        Assert.InRange(panned.Left - node.Left, 39, 41);
        Assert.InRange(panned.Top - node.Top, 29, 31);
        var zoom = s.Zoom;
        Wheel(s.Host, from, -100, KeyModifiers.None);
        Assert.InRange(s.Node("astra").GetBoundingClientRect().Top - panned.Top, -51, -49);
        Assert.Equal(zoom, s.Zoom);
        Wheel(s.Host, from, 100, KeyModifiers.Control);
        Assert.NotEqual(zoom, s.Zoom);
        Assert.True(s.Node("astra").GetBoundingClientRect().Width > node.Width);
        Assert.Empty(s.Host.Diagnostics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_toolbar_zooms_and_fits_again(bool motion)
    {
        using var s = Open(motion: motion);
        var fitted = s.Zoom;
        s.Host.Click(Loc.T("traces.canvas.zoomIn"));
        s.Host.Advance(400);
        Assert.NotEqual(fitted, s.Zoom);
        s.Host.Click(Loc.T("traces.canvas.fit"));
        s.Host.Advance(400);
        Assert.Equal(fitted, s.Zoom);
        s.Host.Click(Loc.T("traces.canvas.zoomOut"));
        s.Host.Advance(400);
        Assert.NotEqual(fitted, s.Zoom);
        Assert.Empty(s.Host.Diagnostics);
    }

    [Fact]
    public void Requests_in_flight_move_on_the_canvas_and_stand_still_without_motion()
    {
        using var host = new TestHost();
        var scene = Scenes.All["traces__topology"]();
        try
        {
            host.Mount(scene.View);
            host.Await(scene.Settled!());
            Assert.False(Moves(), "motion is off");
            ArcTheme.Apply(t => t.Motion(ArcMotionLevel.Full));
            host.Advance(300);
            Assert.True(Moves(), "motion is on");
            Assert.Empty(host.Diagnostics);
        }
        finally
        {
            scene.TearDown!();
        }

        bool Moves()
        {
            string[] frames = [Frame(), Frame()];
            return frames[0] != frames[1];
        }

        string Frame()
        {
            host.Advance(400);
            var path = Path.Combine(Path.GetTempPath(), $"astra-awa-motion-{Environment.ProcessId}.png");
            host.SavePng(path);
            var bytes = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            File.Delete(path);
            return bytes;
        }
    }

    [Fact]
    public void The_feed_hides_highlights_folds_arguments_and_opens_a_trace()
    {
        using var s = Open();
        var view = s.View<TopologyViewModel>();
        Element Card() => s.Host.All(e => e.GetAttribute("data-activity") == "act_1").Single();
        s.Host.Hover(Card());
        Assert.Equal("act_1", view.Hovered?.Id);
        s.Host.Hover(s.Pane);
        Assert.Null(view.Hovered);
        Assert.Contains("old_string", s.Host.Text());
        s.Host.Click("Edit");
        Assert.DoesNotContain("old_string", s.Host.Text());
        s.Host.Click("Edit");
        Assert.Contains("old_string", s.Host.Text());
        s.Host.Click(Loc.T("traces.activity.toggle"));
        Assert.False(TracePrefs.ActivityRail);
        Assert.Empty(s.Host.All(e => e.GetAttribute("data-activity") is not null));
        s.Host.Click(Loc.T("traces.activity.toggle"));
        s.Host.Click(Loc.T("traces.activity.open"));
        Assert.Equal("act_1", s.View<RequestTraceViewModel>().Id);
    }

    [Fact]
    public void The_content_switch_saves_the_setting()
    {
        using var s = Open();
        s.Host.Click(Loc.T("traces.activity.content"));
        s.Host.Until(() => s.Handler.Seen.Contains("PATCH /api/settings"), what: "the setting's save");
    }

    [Fact]
    public void A_range_is_asked_for()
    {
        using var s = Open();
        s.Host.Click(Loc.T("traces.range.1h"));
        Assert.Equal("1h", s.View<TopologyViewModel>().Range);
        s.Host.Until(() => s.Handler.Seen.Any(r => r.StartsWith("GET /api/traces/topology", StringComparison.Ordinal) && r.Contains("1h", StringComparison.Ordinal)), what: "the hour");
    }

    [Fact]
    public void A_session_opens_from_the_list_and_back_returns()
    {
        using var s = Open("/traces/sessions");
        s.Host.Click("cc:abc");
        Settle(s);
        Assert.Equal("cc:abc", s.View<SessionViewModel>().Key);
        Assert.Contains("LLM #5", s.Host.Text());
        s.Shell.Navigator.GoBack();
        Settle(s);
        Assert.IsType<SessionsListViewModel>(s.Page.View);
        Assert.Empty(s.Host.Diagnostics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_anomaly_button_selects_the_next_one_and_centres_on_it(bool motion)
    {
        using var s = Open("/traces/sessions/cc%3Aabc", motion);
        var view = s.View<SessionViewModel>();
        s.Host.Click(Loc.T("traces.session.nextAnomaly", ("count", 2)));
        s.Host.Advance(500);
        Assert.Equal("m3", view.Selected);
        var pane = s.Pane.GetBoundingClientRect();
        var node = s.Node("m3").GetBoundingClientRect();
        Assert.InRange(node.Center.X - pane.Center.X, -2, 2);
        Assert.InRange(node.Center.Y - pane.Center.Y, -2, 2);
        s.Host.Click(Loc.T("traces.session.nextAnomaly", ("count", 2)));
        s.Host.Advance(500);
        Assert.Equal("m5", view.Selected);
        Assert.Empty(s.Host.Diagnostics);
    }

    [Fact]
    public void The_timeline_selects_a_row_and_shows_its_details_whose_link_opens_the_request()
    {
        using var s = Open("/traces/sessions/cc%3Aabc");
        s.Host.Click(Loc.T("traces.session.view.timeline"));
        s.Host.Advance(300);
        var view = s.View<SessionViewModel>();
        Assert.Equal(SessionView.Timeline, view.State.View);
        s.Host.Click(s.Host.All(e => e.Role == Role.Button && e.AriaLabel?.StartsWith("LLM #4", StringComparison.Ordinal) == true).Single());
        Assert.Equal("m4", view.Selected);
        var link = view.Inspector!.Actions[0];
        s.Host.Click(link.Label);
        Assert.Equal("m4", s.View<RequestTraceViewModel>().Id);
    }

    [Fact]
    public void The_timeline_scrolls_to_the_next_anomaly()
    {
        // a low window: the failed last call is below the fold
        using var s = Open("/traces/sessions/cc%3Aabc?view=timeline", height: 520);
        Element Last() => s.Host.All(e => e.Role == Role.Button && e.AriaLabel?.StartsWith("LLM #5", StringComparison.Ordinal) == true).Single();
        var before = Last().GetBoundingClientRect().Top;
        for (var i = 0; i < 2; i++)
        {
            s.Host.Click(Loc.T("traces.session.nextAnomaly", ("count", 2)));
            s.Host.Advance(500);
        }
        Assert.Equal("m5", s.View<SessionViewModel>().Selected);
        Assert.True(Last().GetBoundingClientRect().Top < before);
    }

    [Fact]
    public void The_turn_picker_loads_the_turn()
    {
        using var s = Open("/traces/sessions/cc%3Aabc");
        s.Host.Click(Loc.T("traces.session.turnPicker"));
        s.Host.Advance(300);
        var first = s.View<SessionViewModel>().TurnOptions.Single(o => o.Value == "t1").Label;
        s.Host.Click(s.Host.All(e => e.Role == Role.Option && TestHost.TextOf(e).Contains(first, StringComparison.Ordinal)).Single());
        s.Host.Until(() => s.Handler.Seen.Any(r => r.Contains("turn=t1", StringComparison.Ordinal)), what: "the first turn");
    }

    [Fact]
    public void A_request_opens_in_the_log_sheet_and_its_session_link_opens_the_session()
    {
        using var s = Open("/traces/requests/req_trace");
        var view = s.View<RequestTraceViewModel>();
        s.Host.Click(s.Node("attempt:0"));
        Assert.Equal("attempt:0", view.Selected);
        s.Host.Click(Loc.T("traces.openInLog"));
        s.Host.Advance(500);
        Assert.True(view.LogOpen);
        Assert.NotEmpty(s.Host.All(e => e.Role == Role.Dialog));
        s.Host.Key(PhysicalKey.Escape, "Escape");
        s.Host.Advance(600);
        Assert.False(view.LogOpen);
        Assert.Empty(s.Host.All(e => e.Role == Role.Dialog));
        s.Host.Click($"{Loc.T("traces.request.openSession")} →");
        Assert.Equal("cc:abc", s.View<SessionViewModel>().Key);
    }

    [Fact]
    public void A_missing_request_links_back_to_the_list()
    {
        using var s = Open("/traces/requests/req_gone", fixtures: Scenes.Fixtures().Override("/api/traces/requests/req_gone", """{"error":"not found"}""", 404));
        s.Host.Until(() => s.View<RequestTraceViewModel>().IsNotFound);
        s.Host.Click(Loc.T("traces.request.pick"));
        Settle(s);
        Assert.IsType<RecentRequestsViewModel>(s.Page.View);
    }

    [Fact]
    public void Pages_left_behind_are_collected()
    {
        using var s = Open();
        var dropped = Visit(s);
        s.Shell.Navigator.Navigate(AppRoute.Tools);
        Settle(s);
        // Work a page left unfinished holds it until it ends, later on a busy machine: a leak is what stays after that.
        for (var i = 0; i < 20 && (i < 3 || dropped.GroupBy(d => d.Name).Any(g => g.Count(d => d.Page.IsAlive) > 2)); i++)
        {
            Settle(s);
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        // the first and the last of a kind may still be held (caches of the framework, what was shown last); a leak grows with every visit
        Assert.All(dropped.GroupBy(d => d.Name), g => Assert.True(g.Count(d => d.Page.IsAlive) <= 2, $"{g.Key} kept alive ×{g.Count(d => d.Page.IsAlive)}"));
    }

    private static List<(string Name, WeakReference Page)> Visit(Stage s)
    {
        var pages = new List<(string, WeakReference)>();
        for (var tour = 0; tour < 6; tour++)
            foreach (var (route, param) in new[] { (AppRoute.Requests, null), (AppRoute.Traces, null), (AppRoute.Traces, "/traces/sessions/cc%3Aabc") })
            {
                s.Shell.Navigator.Navigate(route, param);
                Settle(s);
                pages.Add(($"{route} {param}", new WeakReference(s.Shell.Navigator.Current)));
            }
        return pages;
    }

    // The platform's sign: a positive delta is the wheel turned away from the user.
    private static void Wheel(TestHost host, Point at, float delta, KeyModifiers modifiers)
    {
        host.Root.Input.DispatchPointer(RawPointerEvent.CreateWheel(at, 0, delta, WheelDeltaMode.Pixel, precise: false, ScrollPhase.None, ScrollPhase.None, PointerButtons.None, modifiers, TimeSpan.FromHours(2)));
        host.Frame();
        host.Advance(50);
    }
}
