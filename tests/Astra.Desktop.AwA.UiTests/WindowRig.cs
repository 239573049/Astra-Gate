using System.Runtime.ExceptionServices;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Theme;
using AwA.Arc;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using RunningApp = AwAUI.UI.Application;

namespace Astra.Desktop.UiTests;

/// <summary>
/// The app's windows as the desktop runs them (lifetime, render hosts, theme, fonts), on a platform without a window system: a test body runs inside the
/// started application and pumps its frames itself.
/// </summary>
internal sealed class WindowRig
{
    private TimeSpan _input;

    private WindowRig(HeadlessPlatform platform, DesktopApplicationLifetime lifetime)
    {
        Platform = platform;
        Lifetime = lifetime;
    }

    public HeadlessPlatform Platform { get; }

    public DesktopApplicationLifetime Lifetime { get; }

    public DesktopPrefs Prefs { get; } = DesktopPrefs.InMemory();

    /// <summary>Runs <paramref name="body"/> in a started application and ends the application after it.</summary>
    public static void Run(Action<WindowRig> body)
    {
        // Its type initializer sends the data directory to a temporary one and registers the styles.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(TestHost).TypeHandle);
        Loc.Language = "zh";
        var platform = new HeadlessPlatform();
        var (dispatcher, context) = (UiThread.Dispatcher, SynchronizationContext.Current);
        var app = new Host(platform, body);
        try
        {
            AwAppBuilder.Create().UsePlatform(platform).UseSoftwareRenderer().UseShutdownMode(ShutdownMode.OnExplicitShutdown)
                .ConfigureFonts(AppFonts.Register).UseArcTheme().RunApplication(app);
        }
        finally
        {
            UiThread.Dispatcher = dispatcher;
            SynchronizationContext.SetSynchronizationContext(context);
        }
        app.Failure?.Throw();
        Assert.True(app.Ran, "the application never started");
    }

    /// <summary>The platform's side of <paramref name="window"/>.</summary>
    public HeadlessWindow Native(Window window) => (HeadlessWindow)window.Host!.Window;

    /// <summary>Draws frames for about <paramref name="milliseconds"/> (the windows run on the real clock).</summary>
    public void Pump(int milliseconds = 60)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            Platform.RunFrame();
            Thread.Sleep(2);
        }
        while (watch.ElapsedMilliseconds < milliseconds);
    }

    /// <summary>Draws frames until <paramref name="condition"/> holds.</summary>
    public void Until(Func<bool> condition, string what, int seconds = 10)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"Still waiting after {seconds} s: {what}");
            Pump(5);
        }
    }

    /// <summary>Every element of <paramref name="window"/> that satisfies <paramref name="match"/>.</summary>
    public static List<Element> All(Window window, Func<Element, bool> match) => All([window.Host!.Root.RootElement], match);

    /// <summary>Every element under <paramref name="roots"/> (themselves included) that satisfies <paramref name="match"/>.</summary>
    public static List<Element> All(IEnumerable<Element> roots, Func<Element, bool> match)
    {
        var found = new List<Element>();
        void Visit(Element element)
        {
            if (match(element)) found.Add(element);
            foreach (var child in element.Children) Visit(child);
        }
        foreach (var root in roots) Visit(root);
        return found;
    }

    /// <summary>The element named <paramref name="name"/> (accessible name or text).</summary>
    public static Element Named(Window window, string name)
        => All(window, e => e.AriaLabel == name || e.GetAttribute("aria-label") == name || (e.IsFocusable && TestHost.TextOf(e) == name)) is [var first, ..]
            ? first
            : throw new InvalidOperationException($"No \"{name}\". On screen: {TestHost.TextOf(window.Host!.Root.RootElement)}");

    public void Click(Window window, Element element)
    {
        var at = element.GetBoundingClientRect().Center;
        Send(window, RawPointerEventType.Move, at, PointerButtons.None, PointerButtons.None);
        Send(window, RawPointerEventType.Down, at, PointerButtons.Left, PointerButtons.Left);
        Send(window, RawPointerEventType.Up, at, PointerButtons.Left, PointerButtons.None);
        Pump(30);
    }

    public void Key(Window window, PhysicalKey key, string logical, KeyModifiers modifiers = KeyModifiers.None)
    {
        _input += TimeSpan.FromMilliseconds(16);
        foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
            window.Host!.Root.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, _input, logical));
        Pump(30);
    }

    private void Send(Window window, RawPointerEventType type, Point at, PointerButtons changed, PointerButtons buttons)
    {
        _input += TimeSpan.FromMilliseconds(16);
        window.Host!.Root.Input.DispatchPointer(new RawPointerEvent(type, PointerType.Mouse, 1, at, changed, buttons, KeyModifiers.None, _input));
    }

    private sealed class Host(HeadlessPlatform platform, Action<WindowRig> body) : RunningApp
    {
        public ExceptionDispatchInfo? Failure { get; private set; }

        public bool Ran { get; private set; }

        public override void OnFrameworkInitializationCompleted()
        {
            App.UseUiThread(platform);
            var lifetime = (DesktopApplicationLifetime)Lifetime!;
            UiThread.Post(() =>
            {
                Ran = true;
                try
                {
                    body(new WindowRig(platform, lifetime));
                }
                catch (Exception e)
                {
                    Failure = ExceptionDispatchInfo.Capture(e);
                }
                foreach (var window in lifetime.Windows.ToList()) window.Close();
                lifetime.Shutdown();
            });
        }
    }
}
