using System.Collections.Concurrent;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Theme;
using AwA.Arc;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.Threading;
using AwAUI.UI;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Astra.Desktop.UiTests;

/// <summary>
/// A window without a window system: AwAUI's root, layout and software renderer with the app's own style sheet, theme and system fonts, a clock the
/// test moves, and a UI thread (the test's own) whose posts run while the test pumps.
/// </summary>
public sealed class TestHost : IDisposable
{
    private static readonly DefaultTextEngine Fonts = CreateFonts();
    private readonly Queue _queue = new();
    private readonly SynchronizationContext? _before = SynchronizationContext.Current;
    private readonly RenderPipeline _pipeline;
    private readonly SoftwareRenderBackend _backend = new();
    private readonly ManualUIClock _clock = new();
    private TimeSpan _input;

    static TestHost()
    {
        // The app reads and writes its preferences under the data dir: never the developer's real ~/.astra.
        var home = Path.Combine(Path.GetTempPath(), $"astra-awa-ui-tests-{Environment.ProcessId}");
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("ASTRA_HOME", home);
        ArcControls.Register();
        ArcTheme.Register();
        AstraTailwind.Register();
    }

    public TestHost(int width = 1440, int height = 900, double scale = 1, bool dark = false)
    {
        Loc.Language = "zh";
        UiThread.Dispatcher = _queue;
        SynchronizationContext.SetSynchronizationContext(new UiSynchronizationContext(_queue));
        var prefs = DesktopPrefs.InMemory();
        prefs.Theme = dark ? ThemeSource.Dark : ThemeSource.Light;
        prefs.Accent = "#007aff";
        Theme = new ThemeService(prefs);
        Theme.ApplyInitial();
        _pipeline = new RenderPipeline(Fonts) { IncludeAppStyleSheets = true };
        _pipeline.SetViewport(new Size(width, height), (float)scale);
        _pipeline.SetPrefersReducedMotion(true);
        Root = new UIRoot { Pipeline = _pipeline, Clock = _clock };
        Root.Diagnostic += d => Diagnostics.Add($"{d.Severity} {d.Code}: {d.Message}");
        ArcTheme.Attach(Root);
    }

    private static DefaultTextEngine CreateFonts()
    {
        var fonts = SystemFonts.CreateCollection();
        AppFonts.Register(fonts);
        return new DefaultTextEngine(fonts);
    }

    public UIRoot Root { get; }

    public ThemeService Theme { get; }

    /// <summary>What AwAUI complained about (errors in builds, unknown CSS, ...).</summary>
    public List<string> Diagnostics { get; } = [];

    public void Mount(Node node)
    {
        Root.Mount(node);
        Frame();
    }

    /// <summary>Runs posted work and frames until nothing is left to do (an endless animation is cut off).</summary>
    public void Frame()
    {
        for (var i = 0; i < 40; i++)
        {
            var ran = _queue.Run();
            Root.RunFrame();
            if (!ran && !Root.NeedsFrame && _queue.IsEmpty) return;
        }
    }

    /// <summary>Moves the clock in 50 ms steps (transitions and animations run to their end).</summary>
    public void Advance(double milliseconds)
    {
        for (var left = milliseconds; left > 0; left -= 50)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(Math.Min(50, left)));
            Frame();
        }
    }

    /// <summary>Waits for <paramref name="task"/> while the UI thread runs.</summary>
    public void Await(Task task, int seconds = 20)
    {
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (limit.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"Not settled within {seconds} s.");
            Frame();
            Thread.Sleep(2);
        }
        task.GetAwaiter().GetResult();
        Frame();
    }

    /// <summary>Waits until <paramref name="condition"/> holds.</summary>
    public void Until(Func<bool> condition, int seconds = 10, string? what = null)
    {
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (limit.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"Still waiting after {seconds} s: {what ?? "condition"}. On screen: {Text()}");
            Advance(16);
            Thread.Sleep(2);
        }
        Frame();
    }

    public void SavePng(string path)
    {
        Frame();
        var pixels = PixelSize.FromSize(_pipeline.Viewport, _pipeline.Scale);
        using var target = (BitmapRenderTarget)_backend.CreateOffscreenTarget(pixels, _pipeline.Scale);
        target.Render(_pipeline.Frame, new RenderOptions(Color.White, visualSlots: _pipeline.VisualSlots));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, AwAUI.Imaging.PngCodec.Encode(target.Bitmap));
    }

    // ---- finding and input

    /// <summary>Every element that satisfies <paramref name="match"/>, in tree order.</summary>
    public List<Element> All(Func<Element, bool> match)
    {
        var found = new List<Element>();
        void Visit(Element element)
        {
            if (match(element)) found.Add(element);
            foreach (var child in element.Children) Visit(child);
        }
        Visit(Root.RootElement);
        return found;
    }

    /// <summary>The first control (button, link, switch, tab, menu item...) named <paramref name="name"/>: by its text or its accessible name.</summary>
    public Element Control(string name, int index = 0)
    {
        var found = All(e => e.IsFocusable && (e.GetAttribute("aria-label") == name || e.AriaLabel == name || TextOf(e) == name));
        return found.Count > index ? found[index] : throw new InvalidOperationException($"No control \"{name}\" #{index}. On screen: {Text()}");
    }

    /// <summary>The element a pointer at <paramref name="point"/> would hit.</summary>
    public Element? At(Point point) => _pipeline.HitTest(point);

    /// <summary>All text on screen, joined by spaces.</summary>
    public string Text() => TextOf(Root.RootElement);

    public static string TextOf(Element element)
    {
        var text = new System.Text.StringBuilder();
        void Visit(Element e)
        {
            // An element with only text in it holds the text itself, without a text node.
            var own = e is TextElement paragraph ? paragraph.Content : e.Children.Count == 0 ? e.TextContent : null;
            if (own is { Length: > 0 }) text.Append(text.Length > 0 ? " " : "").Append(own);
            foreach (var child in e.Children) Visit(child);
        }
        Visit(element);
        return text.ToString();
    }

    public void Click(string name, int index = 0) => Click(Control(name, index));

    public void Click(Element element)
    {
        var point = element.GetBoundingClientRect().Center;
        Pointer(RawPointerEventType.Move, point, PointerButtons.None, PointerButtons.None);
        Pointer(RawPointerEventType.Down, point, PointerButtons.Left, PointerButtons.Left);
        Pointer(RawPointerEventType.Up, point, PointerButtons.Left, PointerButtons.None);
        Frame();
    }

    public void Hover(Element element)
    {
        Pointer(RawPointerEventType.Move, element.GetBoundingClientRect().Center, PointerButtons.None, PointerButtons.None);
        Frame();
    }

    /// <summary>Focuses <paramref name="element"/> and types over what it holds.</summary>
    public void Type(Element element, string text)
    {
        element.Focus();
        Frame();
        Key(PhysicalKey.KeyA, "a", OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
        Root.Input.DispatchTextInput(text);
        Frame();
    }

    public void Key(PhysicalKey key, string logical, KeyModifiers modifiers = KeyModifiers.None)
    {
        _input += TimeSpan.FromMilliseconds(16);
        Root.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Down, key, modifiers, false, 0, _input, logical));
        Root.Input.DispatchKey(new RawKeyEvent(RawKeyEventType.Up, key, modifiers, false, 0, _input, logical));
        Frame();
    }

    /// <summary>One notch of the wheel over <paramref name="element"/>.</summary>
    public void Wheel(Element element, bool down)
    {
        _input += TimeSpan.FromMilliseconds(16);
        // The platform's sign is the opposite of the event's DeltaY.
        Root.Input.DispatchPointer(RawPointerEvent.CreateWheel(element.GetBoundingClientRect().Center, 0, down ? -120 : 120, WheelDeltaMode.Pixel, precise: false,
            ScrollPhase.None, ScrollPhase.None, PointerButtons.None, KeyModifiers.None, _input));
        Frame();
    }

    private void Pointer(RawPointerEventType type, Point at, PointerButtons changed, PointerButtons buttons)
    {
        _input += TimeSpan.FromMilliseconds(16);
        Root.Input.DispatchPointer(new RawPointerEvent(type, PointerType.Mouse, 1, at, changed, buttons, KeyModifiers.None, _input));
    }

    public void Dispose()
    {
        Root.Unmount();
        _queue.Run();
        _backend.Dispose();
        UiThread.Dispatcher = null;
        SynchronizationContext.SetSynchronizationContext(_before);
    }

    private sealed class Queue : IDispatcher
    {
        private readonly ConcurrentQueue<Action> _posted = new();
        private readonly int _thread = Environment.CurrentManagedThreadId;

        public bool IsEmpty => _posted.IsEmpty;

        public bool CheckAccess() => Environment.CurrentManagedThreadId == _thread;

        public void Post(Action action) => _posted.Enqueue(action);

        public bool Run()
        {
            var ran = false;
            for (var n = _posted.Count; n > 0 && _posted.TryDequeue(out var action); n--)
            {
                action();
                ran = true;
            }
            return ran;
        }
    }
}
