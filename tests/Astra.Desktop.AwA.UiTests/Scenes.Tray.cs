using Astra.Desktop.Components.Kit;
using Astra.Desktop.Components.Tray;
using Astra.Desktop.Components.Update;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Tray;
using Astra.Desktop.Core.Update;
using Astra.Desktop.Platform;
using Div = AwAUI.UI.Div;

namespace Astra.Desktop.UiTests;

/// <summary>
/// The tray panel (all sections on, overview only, stopped, starting, update available, API version mismatch, quota missing, the quota and clients tabs)
/// over the fixture API with the clock frozen, on the muted surface it sits on in the Settings preview; and the update card's states.
/// </summary>
public static partial class Scenes
{
    static partial void AddTray(Dictionary<string, Func<Scene>> d)
    {
        var running = new TrayPanelState(true, 17321, null, false, null);
        var all = new TrayPrefs(TrayTitleMode.Requests, TrayPrefsJson.Sections.ToDictionary(s => s, _ => true));
        var overviewOnly = new TrayPrefs(TrayTitleMode.Requests, TrayPrefsJson.Sections.ToDictionary(s => s, s => s == TraySection.Overview));

        d["tray__all"] = () => TrayScene(TraySubscription(Fixtures()), all, running);
        d["tray__default"] = () => TrayScene(TraySubscription(Fixtures()), TrayPrefs.Default, running);
        d["tray__overview-only"] = () => TrayScene(Fixtures(), overviewOnly, running);
        d["tray__stopped"] = () => TrayScene(Fixtures(), TrayPrefs.Default, running with { Running = false, Port = null });
        d["tray__starting"] = () => TrayScene(Fixtures(), TrayPrefs.Default, new TrayPanelState(false, null, TrayActivity.Starting, false, null));
        d["tray__update-available"] = () => TrayScene(Fixtures(), TrayPrefs.Default, running with { UpdateAvailable = "yes" });
        d["tray__mismatch"] = () => TrayScene(Fixtures(), TrayPrefs.Default, running with { ApiVersionMismatch = true });
        d["tray__quota-missing"] = () => TrayScene(TrayPendingQuota(Fixtures()), TrayPrefs.Default, running);
        d["tray__quota-tab"] = () => TrayScene(TraySubscription(Fixtures()), all, running, TrayTab.Quota);
        d["tray__clients-tab"] = () => TrayScene(TraySubscription(Fixtures()), all, running, TrayTab.Clients);

        d["update__cards"] = UpdateCardScene;
    }

    /// <summary>A clock that stands still at the fixtures' now (so "updated just now" never depends on when the test runs); timers stay real.</summary>
    private sealed class TrayFrozenTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static Scene TrayScene(FixtureSet fixtures, TrayPrefs prefs, TrayPanelState state, TrayTab tab = TrayTab.Overview)
    {
        var queries = new QueryClient(UiThread.Instance, new TrayFrozenTime(fixtures.Now));
        var clock = new FixedClock(fixtures.Now);
        var data = new TrayDataService(FixtureApi(fixtures.Handler()), queries, clock, attempts: new QuotaAttempts());
        var presenter = TrayPanelPresenter.ForPreview(data, clock, prefs, state);
        presenter.Select(tab);
        var view = new Div
        {
            Class = "flex h-full w-full flex-col items-center bg-background",
            Children = [new Div { Class = "flex h-full w-full flex-col items-center bg-surface-muted py-10", Children = [new Div { Class = "w-[360px]", Children = [new TrayPanel { Presenter = presenter }] }] }],
        };
        return new Scene(view, async () =>
        {
            await queries.WhenIdleAsync();
            // A second pass: provider data brings account queries.
            await Task.Delay(50);
            await queries.WhenIdleAsync();
        }, TearDown: () =>
        {
            presenter.Dispose();
            data.Dispose();
            queries.Dispose();
        });
    }

    /// <summary>Every state of the update card, side by side.</summary>
    private static Scene UpdateCardScene()
    {
        const string notes = """
            ### 新增

            - **Antigravity 桌面端客户端**：在 `settings.json` 中指向网关并导出 `GEMINI_API_KEY`。

            ### 修复

            - **Docker 镜像**：修复健康检查超时问题。
            """;
        var t = UpdateDialogLabels.For("zh");
        UpdateCardModel[] cards =
        [
            UpdateCards.Available(t, new UpdateSummary("", UpdateAction.DesktopDmg, "0.14.3116", notes), reminder: true, currentVersion: "0.14.3115"),
            UpdateCards.Available(t, new UpdateSummary("", UpdateAction.Server, "0.14.3116", null), reminder: false),
            UpdateCards.Checking(t),
            UpdateCards.Progress(t, new UpdateProgress(UpdateStage.Downloading, "0.14.3116", 13_000_000, 42_000_000)),
            UpdateCards.Progress(t, new UpdateProgress(UpdateStage.Failed, "0.14.3116", Error: "下载失败：连接被重置")),
            UpdateCards.Progress(t, new UpdateProgress(UpdateStage.Done, "0.14.3116")),
        ];
        return new Scene(new Div
        {
            Class = "flex h-full w-full flex-row flex-wrap content-start items-start gap-4 bg-background p-4",
            Children = [.. cards.Select(c => new UpdateCardView { Key = c.Title + c.Message, Model = c })],
        });
    }

    private const string TraySubProvider = """{"id":"prov_claude_max","templateId":"claude-subscription","name":"Claude Max","icon":"claude","category":"subscription","endpoints":[],"preferredUpstreamProtocols":[],"authScheme":"oauth-subscription","hasApiKey":false,"extraHeaders":{},"priceMultiplier":1,"settings":{},"enabled":true,"sortOrder":2,"modelCount":3,"boundClients":[],"createdAt":"2026-10-01T00:00:00Z","updatedAt":"2026-10-01T00:00:00Z","templateUpdateAvailable":false,"quotaConfig":{"enabled":false,"effectiveIntervalMinutes":30,"timeoutSec":15,"params":{},"secrets":[]}}""";

    /// <summary>The default providers plus a Claude subscription whose account has a 5-hour and a weekly window.</summary>
    private static FixtureSet TraySubscription(FixtureSet f) => TrayWithProvider(f)
        .Override("/api/providers/prov_claude_max/accounts", """[{"id":"acc_max","providerId":"prov_claude_max","displayName":"dev@example.com","status":"active","createdAt":"2026-10-01T00:00:00Z","enabled":true,"isCurrent":true,"sortOrder":0,"kind":"oauth","quota":{"fetchedAtUtc":"2026-10-26T11:58:00Z","session":{"usedPercent":78,"windowMinutes":300,"resetsAtUtc":"2026-10-26T14:00:00Z"},"weekly":{"usedPercent":36,"windowMinutes":10080,"resetsAtUtc":"2026-10-30T00:00:00Z"}}}]""");

    /// <summary>Only a subscription whose account has no snapshot yet: the "fetching quota" line.</summary>
    private static FixtureSet TrayPendingQuota(FixtureSet f) => f
        .Override("/api/providers", "[" + TraySubProvider + "]")
        .Override("/api/providers/prov_claude_max/accounts", """[{"id":"acc_max","providerId":"prov_claude_max","displayName":"dev@example.com","status":"active","createdAt":"2026-10-01T00:00:00Z","enabled":true,"isCurrent":true,"sortOrder":0,"kind":"oauth","quota":null}]""")
        .Override("/api/provider-accounts/acc_max/quota", """{"error":"pending"}""", 502);

    private static FixtureSet TrayWithProvider(FixtureSet f)
    {
        var providers = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "providers.json")).TrimEnd();
        return f.Override("/api/providers", providers[..providers.LastIndexOf(']')].TrimEnd() + "," + TraySubProvider + "]");
    }
}
