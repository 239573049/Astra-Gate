using System.Net;
using System.Text;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Overview;
using Astra.Desktop.Pages.Tokens;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

public static partial class Scenes
{
    static partial void AddOverview(Dictionary<string, Func<Scene>> d) => OverviewAndTokens.AddOverview(d);

    static partial void AddTokens(Dictionary<string, Func<Scene>> d) => OverviewAndTokens.AddTokens(d);
}

/// <summary>
/// The overview in its states and ranges, the token list with its sheets and dialogs, and a token's detail. The names are the Avalonia client's scenes.
/// </summary>
internal static class OverviewAndTokens
{
    private const string ZeroSummary = """{"range":"today","costUsd":0,"requests":0,"successRate":0,"inputTokens":0,"outputTokens":0,"cacheReadTokens":0,"cacheWriteTokens":0,"reasoningTokens":0,"avgTtftMs":null}""";

    public static void AddOverview(Dictionary<string, Func<Scene>> d)
    {
        static Scene Overview(Action<TestHost, OverviewPage>? after = null, double? scroll = null, FixtureSet? fixtures = null)
            => Run(AppRoute.Overview, fixtures ?? Scenes.Fixtures(), (host, page) =>
            {
                after?.Invoke(host, (OverviewPage)page);
                if (scroll is { } to) Scroll(host, to);
            });
        d["overview__data"] = () => Overview();
        d["overview__data-7d"] = () => Overview((_, p) => p.Range = "7d");
        d["overview__data-30d"] = () => Overview((_, p) => p.Range = "30d");
        d["overview__data-scrolled"] = () => Overview(scroll: double.MaxValue);
        d["overview__data-mid"] = () => Overview(scroll: 470);
        d["overview__providers-tab"] = () => Overview((_, p) => p.Section = "providers", 470);
        d["overview__models-tab"] = () => Overview((_, p) => p.Section = "models", 470);
        d["overview__empty"] = () => Overview(fixtures: Scenes.Fixtures().Override("/api/stats/summary", ZeroSummary));
        d["overview__client-empty"] = () => Overview((_, p) => p.ClientKind = "claude-code", fixtures: Scenes.Fixtures().Override("/api/stats/summary", ZeroSummary));
        d["overview__error"] = () => Overview(fixtures: Scenes.Fixtures().Override("/api/stats/summary", """{"error":"boom"}""", 500));
        d["overview__loading"] = () => Loading(AppRoute.Overview, "/api/stats/");
        d["overview__request-detail"] = () => Overview((_, p) => p.OpenRequest("req_0050"));
        d["overview__bill-receipt"] = () => Overview((_, p) => p.OpenBill(BillStyles.Receipt));
        d["overview__bill-manga"] = () => Overview((_, p) => p.OpenBill(BillStyles.Manga));
    }

    public static void AddTokens(Dictionary<string, Func<Scene>> d)
    {
        static Scene Tokens(Action<TokensPage>? after = null, FixtureSet? fixtures = null, Action<TokensPage>? before = null, Func<HttpMessageHandler, HttpMessageHandler>? wrap = null)
            => Run(AppRoute.Tokens, fixtures ?? Scenes.Fixtures(), (_, page) => after?.Invoke((TokensPage)page), before: page => before?.Invoke((TokensPage)page), wrap: wrap);
        static Core.Tokens.TokenActions Actions(TokensPage p) => p.Actions;
        static Astra.Api.Contracts.TokenDto Token(TokensPage p, string id) => p.Tokens.Data!.First(t => t.Id == id);
        d["tokens__data"] = () => Tokens();
        d["tokens__empty"] = () => Tokens(fixtures: Scenes.Fixtures().Override("/api/tokens", "[]"));
        d["tokens__loading"] = () => Loading(AppRoute.Tokens, "/api/tokens");
        d["tokens__error"] = () => Tokens(fixtures: Scenes.Fixtures().Override("/api/tokens", """{"error":"数据库不可用"}""", 500));
        d["tokens__data-open"] = () => Tokens(before: p =>
        {
            p.SetOpen("tok_ci", true);
            p.SetOpen("tok_pool", true);
        });
        d["tokens__create-sheet"] = () => Tokens(p => p.BeginCreate());
        d["tokens__edit-sheet"] = () => Tokens(p => p.BeginEdit(Token(p, "tok_ci")));
        d["tokens__pool-editor"] = () => Tokens(p => p.BeginEdit(Token(p, "tok_pool")));
        d["tokens__delete-confirm"] = () => Tokens(p => _ = Actions(p).DeleteAsync(Token(p, "tok_ci")));
        d["tokens__reset-confirm"] = () => Tokens(p => _ = Actions(p).ResetAsync(Token(p, "tok_default")));
        d["tokens__copied"] = () => Tokens(p => _ = Actions(p).CopyKeyAsync("tok_default", _ => Task.FromResult(true)), wrap: inner => new RevealHandler(inner));

        static Scene Detail(string id, FixtureSet? fixtures = null, double? scroll = null)
            => Run(AppRoute.TokenDetail, fixtures ?? Scenes.Fixtures(), (host, _) => { if (scroll is { } to) Scroll(host, to); }, id);
        d["token-detail__data"] = () => Detail("tok_default");
        d["token-detail__data-scrolled"] = () => Detail("tok_default", scroll: double.MaxValue);
        d["token-detail__pool"] = () => Detail("tok_pool");
        d["token-detail__empty"] = () => Detail("tok_ci", Scenes.Fixtures().Override("/api/stats/summary", ZeroSummary));
        d["token-detail__404"] = () => Detail("tok_gone", Scenes.Fixtures().Override("/api/tokens/tok_gone", """{"error":"令牌不存在"}""", 404));
        // Opened from the list: the shell draws the back button, so the page adds none of its own.
        d["token-detail__pushed"] = () => Tokens(p => p.OpenDetail("tok_default"));
    }

    /// <summary>
    /// A page with real toasts and sheets. <paramref name="before"/> runs right after the page is created (before any data arrived), <paramref name="after"/>
    /// once it settled; then what that opened settles too.
    /// </summary>
    public static Scene Run(AppRoute route, FixtureSet fixtures, Action<TestHost, PageViewModel>? after = null, string? param = null,
        Action<PageViewModel>? before = null, Func<HttpMessageHandler, HttpMessageHandler>? wrap = null)
    {
        TestHost? shown = null;
        var shell = BuildShell(wrap is null ? fixtures.Handler() : wrap(fixtures.Handler()), fixtures.Now, () => shown?.Root);
        shell.Navigator.Navigate(route, param);
        before?.Invoke(shell.Navigator.Current);
        return new Scene(new ShellView { Shell = shell }, () => Settled(shell), host =>
        {
            shown = host;
            after?.Invoke(host, shell.Navigator.Current);
            host.Frame();
            host.Await(Settled(shell));
            host.Advance(600);
        }, () => TearDown(shell));
    }

    public static ShellViewModel BuildShell(HttpMessageHandler handler, DateTimeOffset now, Func<UIRoot?> root)
    {
        var api = Scenes.FixtureApi(handler);
        var context = PageContext.Create(api, UiThread.Instance, feedback: new Components.Kit.WindowFeedback(root), clock: new FixedClock(now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        return new ShellViewModel(DesktopPrefs.InMemory(), connection, context, AppModules.All);
    }

    public static async Task Settled(ShellViewModel shell)
    {
        await shell.Context.Queries.WhenIdleAsync();
        await shell.Navigator.Current.WhenSettledAsync();
    }

    public static void TearDown(ShellViewModel shell)
    {
        shell.Navigator.Current.Deactivate();
        shell.Context.Queries.Dispose();
    }

    /// <summary>Scrolls the page's content: a long page would otherwise never be captured below the fold.</summary>
    private static void Scroll(TestHost host, double offset)
    {
        host.Frame();
        host.Await(Task.Delay(50));
        var body = host.All(e => e.GetAttribute("class")?.Contains("scroll-edge", StringComparison.Ordinal) == true)[0];
        body.ScrollController.JumpTo(0, Math.Min(offset, 100_000));
        host.Frame();
    }

    /// <summary>A page whose requests below <paramref name="hangPrefix"/> never answer: the loading state, captured after a short wait.</summary>
    private static Scene Loading(AppRoute route, string hangPrefix)
    {
        var fixtures = Scenes.Fixtures();
        var shell = BuildShell(new HangingHandler(fixtures.Handler(), hangPrefix), fixtures.Now, () => null);
        shell.Navigator.Navigate(route);
        return new Scene(new ShellView { Shell = shell }, () => Task.Delay(400), TearDown: () => TearDown(shell));
    }

    /// <summary>Forwards everything, except that paths starting with the prefix wait forever (until cancelled).</summary>
    private sealed class HangingHandler(HttpMessageHandler inner, string prefix) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)) await Task.Delay(Timeout.Infinite, cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>The fixtures plus an answer for the reveal endpoint (POST /api/tokens/{id}/reveal).</summary>
    public sealed class RevealHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/reveal", StringComparison.Ordinal)
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"token":"sk-astra-demo-secret"}""", Encoding.UTF8, "application/json") })
                : base.SendAsync(request, cancellationToken);
    }
}
