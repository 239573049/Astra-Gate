using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>What fills the window, when it is ready, what to do to it before the picture, and what to stop afterwards.</summary>
/// <param name="View">The window's content.</param>
/// <param name="Settled">Awaited before the frame is captured: every request the page started was answered. Null = nothing to wait for.</param>
/// <param name="Prepare">Input before the picture (open a menu, a sheet, a tab).</param>
/// <param name="TearDown">Stops polling.</param>
public sealed record Scene(Node View, Func<Task>? Settled = null, Action<TestHost>? Prepare = null, Action? TearDown = null);

/// <summary>
/// Every scene the visual regression renders, by name. A name is <c>&lt;page&gt;__&lt;state&gt;</c>, the same as the web side's
/// (<c>scripts/visual/capture-web.mjs</c>) and the Avalonia client's (tests/Astra.Desktop.UiTests). Areas add theirs in <c>Scenes.&lt;Area&gt;.cs</c>.
/// </summary>
public static partial class Scenes
{
    public static readonly IReadOnlyDictionary<string, Func<Scene>> All = Build();

    private static Dictionary<string, Func<Scene>> Build()
    {
        var d = new Dictionary<string, Func<Scene>>(StringComparer.Ordinal)
        {
            ["shell__expanded"] = () => Page(AppRoute.Tokens, Fixtures(), collapsed: false),
            ["shell__collapsed"] = () => Page(AppRoute.Tokens, Fixtures(), collapsed: true),
        };
        AddKit(d);
        AddOverview(d);
        AddTokens(d);
        AddProviders(d);
        AddProviderDetail(d);
        AddAccounts(d);
        AddModels(d);
        AddClients(d);
        AddRequests(d);
        AddTraces(d);
        AddPlugins(d);
        AddSettings(d);
        AddRouting(d);
        AddResources(d);
        AddTray(d);
        AddShell(d);
        AddPluginUi(d);
        return d;
    }

    static partial void AddKit(Dictionary<string, Func<Scene>> d);
    static partial void AddOverview(Dictionary<string, Func<Scene>> d);
    static partial void AddTokens(Dictionary<string, Func<Scene>> d);
    static partial void AddProviders(Dictionary<string, Func<Scene>> d);
    static partial void AddProviderDetail(Dictionary<string, Func<Scene>> d);
    static partial void AddAccounts(Dictionary<string, Func<Scene>> d);
    static partial void AddModels(Dictionary<string, Func<Scene>> d);
    static partial void AddClients(Dictionary<string, Func<Scene>> d);
    static partial void AddRequests(Dictionary<string, Func<Scene>> d);
    static partial void AddTraces(Dictionary<string, Func<Scene>> d);
    static partial void AddPlugins(Dictionary<string, Func<Scene>> d);
    static partial void AddSettings(Dictionary<string, Func<Scene>> d);
    static partial void AddRouting(Dictionary<string, Func<Scene>> d);
    static partial void AddResources(Dictionary<string, Func<Scene>> d);
    static partial void AddTray(Dictionary<string, Func<Scene>> d);
    static partial void AddShell(Dictionary<string, Func<Scene>> d);
    static partial void AddPluginUi(Dictionary<string, Func<Scene>> d);

    /// <summary>The scene's admin API client over <paramref name="handler"/> (the fixture handler, possibly wrapped by the scene's own).</summary>
    public static ApiClient FixtureApi(HttpMessageHandler handler) => new("http://fixture", handler);

    /// <summary>The default fixture set, fresh per scene (overrides and the unmatched list are per scene).</summary>
    public static FixtureSet Fixtures() => FixtureSet.Load();

    /// <summary>
    /// The app's shell showing <paramref name="route"/> over <paramref name="fixtures"/>: the clock is the fixtures' now, the sidebar is connected, and
    /// nothing touches a real server or the user's preferences. <paramref name="prepare"/> runs once the page has settled.
    /// </summary>
    public static Scene Page(AppRoute route, FixtureSet fixtures, bool collapsed = false, string? param = null, Action<TestHost>? prepare = null)
    {
        var shell = BuildShell(fixtures, collapsed);
        shell.Navigator.Navigate(route, param);
        return new Scene(new ShellView { Shell = shell }, async () =>
        {
            await shell.Context.Queries.WhenIdleAsync();
            await shell.Navigator.Current.WhenSettledAsync();
        }, prepare, () =>
        {
            shell.Navigator.Current.Deactivate();
            shell.Context.Queries.Dispose();
        });
    }

    /// <summary>The shell view model alone (for tests that drive it).</summary>
    public static ShellViewModel BuildShell(FixtureSet fixtures, bool collapsed = false)
    {
        var api = FixtureApi(fixtures.Handler());
        var context = PageContext.Create(api, UiThread.Instance, clock: new FixedClock(fixtures.Now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        var prefs = DesktopPrefs.InMemory();
        prefs.SidebarCollapsed = collapsed;
        return new ShellViewModel(prefs, connection, context, AppModules.All);
    }
}
