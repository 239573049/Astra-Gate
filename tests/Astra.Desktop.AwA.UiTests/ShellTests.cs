using System.Text.Json.Nodes;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Tools;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using Node = AwAUI.UI.Node;

namespace Astra.Desktop.UiTests;

/// <summary>The shell: routes and their modules, the navigator, menu commands, the page host, the toolbar and the sidebar.</summary>
public partial class ShellTests
{
    private sealed class ProbePage(PageContext ctx, AppRoute route, string? param) : PageViewModel(route, param, ctx)
    {
        private string _title = route.ToString();
        public int Activations, Deactivations;
        public List<string> Commands { get; } = [];
        public override string Title => _title;
        public override string? Subtitle => "sub";
        public override bool HostScrolls => Route != AppRoute.Providers;
        protected override void OnActivated() => Activations++;
        protected override void OnDeactivated() => Deactivations++;
        public override bool OnMenuCommand(string command) { Commands.Add(command); return true; }
        public void Rename(string title) { _title = title; OnPropertyChanged(nameof(Title)); }
    }

    private sealed partial class ProbeView : PageView<ProbePage>
    {
        protected override Node Body() => Ui.Text($"body of {Page.Route}");
        protected override Node HeaderActions() => Ui.Button($"act on {Page.Route}", () => { });
    }

    private sealed class ProbeModule(Dictionary<string, ProbePage> made) : IPageModule
    {
        public void Register(IPageRegistrar pages)
        {
            pages.Add(AppRoute.Providers, (c, p) => Make(c, AppRoute.Providers, p), page => new ProbeView { Page = page });
            pages.Add(AppRoute.ProviderDetail, (c, p) => Make(c, AppRoute.ProviderDetail, p), page => new ProbeView { Page = page });
        }

        private ProbePage Make(PageContext c, AppRoute r, string? p) => made[$"{r}:{p}"] = new ProbePage(c, r, p);
    }

    private static ShellViewModel Shell(IReadOnlyList<IPageModule> modules, IDesktopHost? host = null)
    {
        var fx = Scenes.Fixtures();
        var ctx = PageContext.Create(new ApiClient("http://fixture", fx.Handler()), clock: new FixedClock(fx.Now), host: host);
        return new ShellViewModel(DesktopPrefs.InMemory(), new ConnectionViewModel(null, ctx.Api, ctx.Queries), ctx, modules);
    }

    private static TestHost Show(ShellViewModel shell)
    {
        var host = new TestHost(1200, 800);
        host.Mount(new ShellView { Shell = shell });
        return host;
    }

    [Fact]
    public void A_route_registered_twice_names_both_modules()
    {
        var made = new Dictionary<string, ProbePage>();
        var e = Assert.Throws<InvalidOperationException>(() => new PageRegistry([new ProbeModule(made), new ProbeModule(made)]));
        Assert.Contains("Providers", e.Message);
        Assert.Contains(nameof(ProbeModule), e.Message);
    }

    [Fact]
    public void Every_route_has_its_page_module_and_a_shell_without_modules_shows_placeholders()
    {
        var registry = new PageRegistry(AppModules.All);
        Assert.Equal([], RouteInfo.Routes.Where(info => !registry.IsRegistered(info.Route)).Select(info => info.Route));
        Assert.IsType<PlaceholderPageViewModel>(Shell([]).Navigator.Current);
    }

    [Fact]
    public void Navigator_goes_by_route_name_and_activates_pages_as_they_are_shown_and_covered()
    {
        var made = new Dictionary<string, ProbePage>();
        var shell = Shell([new ProbeModule(made)]);
        INavigator nav = shell.Navigator;

        nav.Navigate("Providers");
        var list = made["Providers:"];
        Assert.Equal((1, 0), (list.Activations, list.Deactivations));

        nav.Push("ProviderDetail", "p1");
        var detail = made["ProviderDetail:p1"];
        Assert.Equal((1, 1), (list.Activations, list.Deactivations));   // covered, kept below
        Assert.Equal((1, 0), (detail.Activations, detail.Deactivations));
        Assert.True(nav.CanGoBack);

        nav.GoBack();
        Assert.Equal((2, 1), (list.Activations, list.Deactivations));   // shown again
        Assert.Equal(1, detail.Deactivations);
        Assert.Same(list, shell.Navigator.Current);

        nav.Navigate("Settings");
        Assert.Equal(2, list.Deactivations);
        Assert.Throws<ArgumentException>(() => nav.Navigate("Nowhere"));
    }

    [Fact]
    public void Menu_commands_from_the_host_reach_the_shell_and_the_current_page()
    {
        var made = new Dictionary<string, ProbePage>();
        var host = new NullDesktopHost();
        var shell = Shell([new ProbeModule(made)], host);

        host.RaiseMenuCommand("nav:providers");
        Assert.Equal(AppRoute.Providers, shell.Navigator.Current.Route);

        host.RaiseMenuCommand(MenuCommands.ToggleSidebar);
        Assert.True(shell.IsSidebarCollapsed);
        host.RaiseMenuCommand(MenuCommands.ToggleSidebar);
        Assert.False(shell.IsSidebarCollapsed);

        host.RaiseMenuCommand(MenuCommands.Find);
        Assert.Equal([MenuCommands.Find], made["Providers:"].Commands);

        host.RaiseMenuCommand(MenuCommands.NewProvider);   // already on Providers: the page gets it
        Assert.Contains(MenuCommands.NewProvider, made["Providers:"].Commands);
    }

    /// <summary>The window in the tray: the shown page stops observing its queries (no polling while nobody looks) until the window comes back.</summary>
    [Fact]
    public void A_suspended_navigator_keeps_its_page_inactive_until_resumed()
    {
        var made = new Dictionary<string, ProbePage>();
        var shell = Shell([new ProbeModule(made)]);
        shell.Navigator.Navigate(AppRoute.Providers);
        var list = made["Providers:"];

        shell.Navigator.SetSuspended(true);
        Assert.Equal((1, 1), (list.Activations, list.Deactivations));

        // Navigated to meanwhile (a tray menu command): it waits for the window as well.
        shell.Navigator.Navigate(AppRoute.ProviderDetail, "p1");
        var detail = made["ProviderDetail:p1"];
        Assert.Equal(0, detail.Activations);

        shell.Navigator.SetSuspended(false);
        Assert.Equal(1, detail.Activations);
        Assert.Equal(1, list.Activations);
        Assert.Same(detail, shell.Navigator.Current);
    }

    [Fact]
    public void The_page_host_follows_every_navigation_with_the_title_subtitle_and_actions_of_the_page()
    {
        var made = new Dictionary<string, ProbePage>();
        var shell = Shell([new ProbeModule(made)]);
        shell.Navigator.Navigate(AppRoute.Providers);
        using var host = Show(shell);
        Assert.Contains("body of Providers", host.Text());
        Assert.Contains("sub", host.Text());
        host.Control("act on Providers");

        made["Providers:"].Rename("Second");
        host.Frame();
        Assert.Contains("Second", host.Text());

        shell.Navigator.Push(AppRoute.ProviderDetail, "p1");
        host.Frame();
        Assert.Contains("body of ProviderDetail", host.Text());
        Assert.DoesNotContain("body of Providers", host.Text());
        host.Control("act on ProviderDetail");

        // Another parameter of the same route is another page.
        shell.Navigator.Navigate(AppRoute.ProviderDetail, "p2");
        host.Frame();
        Assert.Same(made["ProviderDetail:p2"], shell.Navigator.Current);

        shell.Navigator.Navigate(AppRoute.Providers);
        host.Frame();
        Assert.Contains("body of Providers", host.Text());
        Assert.Empty(host.Diagnostics);
    }

    [Fact]
    public void Only_a_page_that_does_not_scroll_itself_gets_the_shells_scroller()
    {
        var made = new Dictionary<string, ProbePage>();
        var shell = Shell([new ProbeModule(made)]);
        shell.Navigator.Navigate(AppRoute.Providers);
        using var host = Show(shell);
        Assert.Empty(host.All(e => e.HasClass("scroll-edge")));
        shell.Navigator.Navigate(AppRoute.ProviderDetail, "p1");
        host.Frame();
        Assert.Single(host.All(e => e.HasClass("scroll-edge")));
    }

    [Fact]
    public void Collapsing_hides_the_sidebar_completely_and_nothing_else_collapses_it()
    {
        var made = new Dictionary<string, ProbePage>();
        var shell = Shell([new ProbeModule(made)]);
        shell.Navigator.Navigate(AppRoute.Providers);
        foreach (var (width, height) in new[] { (1440, 900), (1100, 700), (960, 640) })
        {
            using var host = new TestHost(width, height);
            host.Mount(new ShellView { Shell = shell });
            host.Advance(300);
            Assert.False(shell.IsSidebarCollapsed);
            var nav = host.All(e => e.HasClass("w-56"))[0];
            Assert.Equal(224, nav.GetBoundingClientRect().Width, 0.5);

            shell.IsSidebarCollapsed = true;
            host.Advance(400);
            var hidden = host.All(e => e.HasClass("w-0"))[0];
            Assert.True(hidden.GetBoundingClientRect().Width <= 0.5);
            Assert.True(hidden.HasClass("pointer-events-none"));
            shell.IsSidebarCollapsed = false;
            host.Advance(400);
            Assert.Equal(224, host.All(e => e.HasClass("w-56"))[0].GetBoundingClientRect().Width, 0.5);
        }
    }

    [Fact]
    public void Building_a_collapsed_shell_never_leaks_into_the_next_one()
    {
        Assert.True(Scenes.BuildShell(Scenes.Fixtures(), collapsed: true).IsSidebarCollapsed);
        Assert.False(Scenes.BuildShell(Scenes.Fixtures()).IsSidebarCollapsed);
    }

    [Fact]
    public void Sidebar_address_line_shows_the_gateway_base_url_from_the_settings()
    {
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "settings.json")))!.AsObject();
        settings["gatewayBaseUrl"] = "https://gate.example.com/";
        using var host = new TestHost();
        var shell = Scenes.BuildShell(Scenes.Fixtures().Override("/api/settings", settings.ToJsonString()));
        host.Mount(new ShellView { Shell = shell });
        host.Await(shell.Context.Queries.WhenIdleAsync(ct: TestContext.Current.CancellationToken));
        Assert.Equal("gate.example.com", shell.Connection.Address);
        Assert.Contains("gate.example.com", host.Text());
    }

    [Fact]
    public void Sidebar_address_line_falls_back_to_the_api_address_when_the_settings_fail()
    {
        using var host = new TestHost();
        var shell = Scenes.BuildShell(Scenes.Fixtures().Override("/api/settings", "{\"error\":\"boom\"}", 500));
        host.Mount(new ShellView { Shell = shell });
        host.Await(shell.Context.Queries.WhenIdleAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken));
        Assert.Equal("127.0.0.1:17321", shell.Connection.Address);
    }

    [Fact]
    public void A_page_of_the_app_is_drawn_by_its_own_view()
    {
        using var host = new TestHost();
        var shell = Scenes.BuildShell(Scenes.Fixtures());
        shell.Navigator.Navigate(AppRoute.Tools);
        host.Mount(new ShellView { Shell = shell });
        host.Await(shell.Context.Queries.WhenIdleAsync(ct: TestContext.Current.CancellationToken));
        Assert.IsType<ToolsPage>(shell.Navigator.Current);
        Assert.Contains(shell.Navigator.Current.Title, host.Text());
    }
}
