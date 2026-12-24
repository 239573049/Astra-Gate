using Astra.Desktop.Core.Connect;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Platform.Tray;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop;

/// <summary>The application: the tray, the main window and the server connection, wired together once the window system runs.</summary>
public sealed class App : Application
{
    private readonly CancellationTokenSource _stop = new();
    private Action? _cleanup;

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (Lifetime is not DesktopApplicationLifetime desktop) return;
        UseUiThread(desktop.PlatformBackend!);
        var services = AppServices.Current;
        var args = desktop.Args;
        // Launched by the login item: start in the tray / menu bar with no window (Electron: no window and no Dock icon).
        var hidden = LoginItemService.LaunchedAtLogin(args);
        if (OperatingSystem.IsMacOS() && hidden)
        {
            MacAppHooks.AllowDock();
            // The run loop activates the app when it starts; this runs right after.
            UiThread.Post(() => { if (OperatingSystem.IsMacOS()) MacAppHooks.AllowActivation(); });
        }
        Pages.Overview.OverviewModule.UsePrefs(services.Prefs);
        Pages.Traces.TracesModule.UsePrefs(services.Prefs);
        ProvidersPrefs.Use(new Pages.Providers.DesktopProvidersPrefs(services.Prefs));
        // The first window opens in its final colors; the OS accent and its changes are read from the platform.
        services.Theme.Attach(Platform.Settings, Platform.Get<IAppearancePreference>());

        var manager = ServiceHost.Create(services.Paths);
        // Restarted into the tray by the previous run (TrayRelaunch): its server is ours, and it showed this page.
        manager.InheritedServerPid = TrayRelaunch.OwnedServer(args);
        services.InitializeRuntime(manager);
        var shell = services.CreateShell();
        if (TrayRelaunch.Route(args) is { } page) shell.Navigator.Navigate(page.Route, page.Param);
        // Built when it is first shown, not at start: a tray-only process that never shows it stays smaller.
        Window CreateWindow(UpdateNotice notice)
        {
            var window = MainWindow.Create(shell, services.Prefs, services.Theme, notice, Platform.Screens);
            services.MainWindow = window;
            AppMenu.Install(Platform.MenuBar, window, () => desktop.ActiveWindow, services.Host);
            if (OperatingSystem.IsMacOS()) MacApp.SetDockIcon(() => DockIcon.Render(AppAssets.Bytes("logo.png")));
            return window;
        }
        var tray = new TrayRuntime(this, desktop, services, shell, CreateWindow);
        // A staged app update finishes once this process is gone (IDesktopUpdater): quit like the tray's Quit does.
        services.Host.QuitForUpdate = tray.Quit;
        if (!hidden)
        {
            desktop.MainWindow = tray.MainWindow;
            // Info.plist sets LSUIElement so hidden / relaunch / second-instance processes never flash the Dock (issue #47);
            // a normal launch promotes itself to regular and activates once the main window opens.
            if (OperatingSystem.IsMacOS())
            {
                MacApp.SetDockVisible(true);
                tray.MainWindow.Opened += _ => { if (OperatingSystem.IsMacOS()) MacApp.Activate(); };
            }
        }
        _cleanup = () =>
        {
            if (services.MainWindow is { } main) WindowChrome.SaveBounds(main, services.Prefs);
            tray.Dispose();
            _stop.Cancel();
            // Restarting into the tray: the successor adopts the server, so it keeps running.
            // Off the UI thread: the manager awaits without ConfigureAwait(false), which would deadlock while the exit blocks it.
            if (!services.HandingOver) Task.Run(manager.StopIfOursAsync).GetAwaiter().GetResult();
        };
        if (OperatingSystem.IsMacOS())
            MacAppHooks.Install(
                () =>
                {
                    tray.Quitting();
                    CleanUp();
                    Program.Instance?.Dispose();
                },
                () => tray.ShowMainWindow(null));
        tray.Start();
        if (hidden) tray.StartHidden();
        // An astra://join link from the system opens the Clients page, which asks the person to confirm it (nothing is exchanged before).
        void OpenJoinLink(JoinLink link)
        {
            JoinLinkInbox.Post(link);
            shell.Navigator.Navigate(AppRoute.Clients, null);
            tray.ShowMainWindow(null);
        }
        // A second launch (Dock, Start menu, launcher) brings this window forward (Electron's 'second-instance').
        Program.Instance?.Listen(
            () => UiThread.Post(() => tray.ShowMainWindow(null)),
            text => { if (JoinLink.TryParse(text) is { } link) UiThread.Post(() => OpenJoinLink(link)); });
        // The app was started by the link (Windows / Linux pass it as an argument).
        if (JoinLink.FromArgs(args) is { } startLink) UiThread.Post(() => OpenJoinLink(startLink));
        // macOS hands a link to the running app as an open-URL event instead of an argument.
        if (OperatingSystem.IsMacOS())
            DesktopServices.Activation.Activated += e =>
            {
                if (e is { Kind: AppActivationKind.Uri, Uri: { } uri } && JoinLink.TryParse(uri.ToString()) is { } link) UiThread.Post(() => OpenJoinLink(link));
            };
        // The remote-access acknowledgement survives restarts, like the web's localStorage flag.
        RemoteAckStore.Shared.Bind(
            () => services.Prefs.GetExtra(DesktopPrefs.RemoteAckKey) is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<bool>(out var ack) && ack,
            () => services.Prefs.SetExtra(DesktopPrefs.RemoteAckKey, true));

        // Connect once the window is up: a slow or failing server start shows in the banner instead of delaying the window.
        // Without a window (hidden start) at once: the tray needs the server. Once, however often the window is shown.
        if (hidden) _ = shell.Connection.RunAsync(_stop.Token);
        else tray.MainWindow.Opened += window => { _ = shell.Connection.RunAsync(_stop.Token); };
    }

    /// <inheritdoc />
    public override void OnExit(int exitCode) => CleanUp();

    /// <summary>Makes <paramref name="platform"/>'s thread the one the app's posts and continuations run on.</summary>
    internal static void UseUiThread(PlatformBackend platform)
    {
        UiThread.Dispatcher = platform.Dispatcher;
        SynchronizationContext.SetSynchronizationContext(new UiSynchronizationContext(platform.Dispatcher));
    }

    // Once: either the run loop ended or the system is ending the process.
    private void CleanUp() => Interlocked.Exchange(ref _cleanup, null)?.Invoke();
}
