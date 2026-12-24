using Astra.Core;
using Astra.Desktop.Components.Tray;
using Astra.Desktop.Components.Update;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Connect;
using Astra.Desktop.Core.Tray;
using Astra.Desktop.Platform;
using Astra.Desktop.Platform.Tray;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.UI;

namespace Astra.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--smoke")) return Smoke();
        // One app per data directory (Electron's requestSingleInstanceLock): a second launch shows the running app's window and exits.
        // Restarting into the tray: the predecessor still holds the lock (and its tray icon) for a moment.
        TrayRelaunch.WaitForPredecessor(args);
        var root = new AstraPaths().Root;
        var instance = SingleInstance.TryClaim(root);
        if (instance is null)
        {
            // A join link (astra://join?…) the operating system opened this launch with goes to the running app, which asks to confirm it.
            SingleInstance.SignalRunning(root, TimeSpan.FromSeconds(3), args.FirstOrDefault(a => JoinLink.TryParse(a) is not null));
            return 0;
        }
        Instance = instance;
        try
        {
            var hidden = LoginItemService.LaunchedAtLogin(args);
            if (hidden && OperatingSystem.IsMacOS()) MacAppHooks.StartQuietly();
            return CreateBuilder().RunApplication(new App(), args);
        }
        catch (Exception e)
        {
            // Electron: main().catch → dialog.showErrorBox + app.exit(1). Without this a start-up failure is a silent exit.
            FatalErrorBox.Show(e);
            return 1;
        }
        finally
        {
            instance.Dispose();
        }
    }

    /// <summary>This process's claim on the data directory; <c>App</c> starts answering later launches once the window exists.</summary>
    public static SingleInstance? Instance { get; private set; }

    /// <summary>
    /// Native AOT smoke test (CI runs it on the published binary): bring up the window system and the Arc theme and lay out the shell with every page, the
    /// tray panel and the update card without showing a window. A publish that trimmed something away throws here instead of on the user's first launch
    /// (plan avalonia-client §11).
    /// </summary>
    private static int Smoke()
    {
        try
        {
            using var builder = CreateBuilder();
            AppServices.Current.Theme.ApplyInitial();
            // The shell never connects here (no manager): a smoke run must not start or stop anybody's server.
            AppServices.Current.InitializeRuntime(null);
            var shell = AppServices.Current.CreateShell();
            var problems = new List<string>();
            void Draw(string what, Node content)
            {
                using var smoke = new SmokeRoot(content, d => problems.Add($"{what}: {d}"));
                if (!smoke.HasContent) problems.Add($"{what}: drew nothing");
            }
            // The tray panel and its window (they are not a route): every state the panel draws builds.
            foreach (var state in new[] { new TrayPanelState(true, 1, null, true, "yes"), new TrayPanelState(false, null, null, false, null), new TrayPanelState(false, null, TrayActivity.Starting, false, null) })
                Draw($"tray {state}", new TrayPanelView { Input = new TrayPanelInput(TrayPrefs.Default, state, TrayData.Empty, DateTimeOffset.UtcNow, TimeSpan.Zero) });
            // The update card with real Markdown, so AOT keeps the renderer.
            Draw("update card", new UpdateCardView { Model = UpdateCards.Available(UpdateDialogLabels.For("en"), new UpdateSummary("", UpdateAction.DesktopDmg, "1.0.0", "### Added\n\n- **Smoke**: `ok`"), reminder: true, currentVersion: "0.9.0") });
            Draw("message box", new MessageCard { Message = "Smoke", Detail = "ok", Buttons = ["OK"] });
            // Every route's page: its title resolves and its view builds.
            foreach (var info in RouteInfo.Routes)
            {
                shell.Navigator.Navigate(info.Route, info.WebPath.Contains(":id") ? "smoke" : null);
                var page = shell.Navigator.Current;
                if (string.IsNullOrEmpty(page.Title) || page.Title == RouteInfo.Of(info.Route).TitleKey)
                    throw new InvalidOperationException($"route {info.Route} has no title");
                Draw($"route {info.Route}", new ShellView { Shell = shell });
            }
            // The window system and the renderer: a window that is never shown.
            using (builder.CreateHost(new Div { Class = "p-4", Children = ["smoke"] }))
            {
            }
            if (problems.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, problems));
            Console.WriteLine("smoke ok");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"smoke failed: {e}");
            return 1;
        }
    }

    private static AwAppBuilder CreateBuilder()
    {
        // Before the first window: it must already have the user's light / dark choice and accent (no flash).
        ArcControls.Register();
        ArcTheme.Register();
        AstraTailwind.Register();
        AppServices.Current.Theme.ApplyInitial();
        return AwAppBuilder.Create().UseAppId("io.astra.desktop").UseShutdownMode(ShutdownMode.OnExplicitShutdown).ConfigureFonts(AppFonts.Register).UseArcTheme();
    }
}
