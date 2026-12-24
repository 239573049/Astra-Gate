using System.Runtime.CompilerServices;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.UiTests;

/// <summary>
/// A page the navigator dropped must be collectable: handlers left on the shared queries (which live as long as the query client) keep a page's view model and
/// view alive on every visit, and keep running on every refetch.
/// </summary>
public class PageLifetimeTests
{
    private static readonly (AppRoute Route, string? Param)[] Tour =
    [
        (AppRoute.Overview, null), (AppRoute.Requests, null), (AppRoute.Traces, null), (AppRoute.Tokens, null),
        (AppRoute.TokenDetail, "tok_default"), (AppRoute.Clients, null), (AppRoute.Providers, null),
        (AppRoute.ProviderDetail, "prov_openai"), (AppRoute.Models, null), (AppRoute.ModelDetail, "gpt-4.1"),
        (AppRoute.Plugins, null), (AppRoute.Privacy, null), (AppRoute.SmartRouting, null), (AppRoute.RoutingGroups, null), (AppRoute.Mcp, null),
        (AppRoute.Tools, null), (AppRoute.Skills, null), (AppRoute.Library, null), (AppRoute.Settings, null),
        (AppRoute.Settings, "notifications"), (AppRoute.Settings, "remote"), (AppRoute.Settings, "tray"),
    ];

    [Fact]
    public void Pages_left_behind_are_collected()
    {
        using var host = new TestHost(1280, 800);
        var shell = Scenes.BuildShell(Scenes.Fixtures());
        host.Mount(new ShellView { Shell = shell });
        var dropped = new List<(string Name, WeakReference Page)>();
        for (var tour = 0; tour < 3; tour++) Visit(host, shell, dropped);
        foreach (var route in new[] { AppRoute.Overview, AppRoute.Tools, AppRoute.Overview })
        {
            shell.Navigator.Navigate(route);
            host.Await(shell.Context.Queries.WhenIdleAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
        }
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        // One dropped page may outlive its visit (the last one a cache saw); a leak grows with every visit.
        Assert.Equal([], dropped.Where(p => p.Page.IsAlive).GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => $"{g.Key} ×{g.Count()}"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Visit(TestHost host, ShellViewModel shell, List<(string Name, WeakReference Page)> pages)
    {
        foreach (var (route, param) in Tour)
        {
            shell.Navigator.Navigate(route, param);
            host.Await(shell.Context.Queries.WhenIdleAsync(TimeSpan.FromSeconds(3)));
            pages.Add((param is null ? route.ToString() : $"{route}/{param}", new WeakReference(shell.Navigator.Current)));
        }
    }
}
