using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using AwAUI;

namespace Astra.Desktop.Components.Traces;

/// <summary>How a <see cref="TraceUi.Legend"/> entry is marked.</summary>
public enum LegendMark
{
    /// <summary>A solid line.</summary>
    Line,

    /// <summary>A dashed line.</summary>
    DashedLine,

    /// <summary>A rounded square.</summary>
    Swatch,

    /// <summary>A dot.</summary>
    Dot,

    /// <summary>A ring (the tool-result capsule's outline).</summary>
    Ring,

    /// <summary>The dashed pill of a tool.</summary>
    Pill,
}

/// <summary>
/// Small building blocks of the trace views, each the desktop form of a web class or component: <c>TraceChip</c> (topology.tsx <c>Chip</c>), <c>Legend</c> /
/// <c>LiveLegend</c>, text in a drawn color, and <c>TraceError</c> (error.tsx).
/// </summary>
public static class TraceUi
{
    /// <summary>One line of text in one of the palette's colors, trimmed.</summary>
    public static Node Text(string? text, double size, Color color, Weight weight = Weight.Normal, string? cls = null) => new Div
    {
        Class = Ui.Join("min-w-0 truncate", KitStyle.SizeClass(size), weight.Class(), cls),
        Style = $"color:{TracePalette.Css(color)};{KitStyle.SizeStyle(size)}",
        Children = [text ?? ""],
    };

    /// <summary>
    /// The chips of the views' top lines (<c>TraceChip</c>): a 24 px pill on <c>--surface-muted</c> with 12 px secondary text; <see cref="Bold"/> parts are in the
    /// foreground.
    /// </summary>
    public static Node Chip(params Node?[] parts) => new Div
    {
        Class = "flex h-6 shrink-0 flex-row items-center gap-1.5 rounded-full bg-surface-muted px-2.5 whitespace-nowrap text-[12px] text-secondary",
        Children = [.. parts],
    };

    /// <summary>A bold run inside a <see cref="Chip"/> (web <c>&lt;b&gt;</c>).</summary>
    public static Node Bold(string text) => new Span { Class = "font-semibold text-foreground", Children = [text] };

    /// <summary>A plain run inside a <see cref="Chip"/>.</summary>
    public static Node Plain(string text) => new Span { Children = [text] };

    /// <summary>A colored dot (web <c>size-[7px] rounded-full bg-…</c>).</summary>
    public static Node Dot(Color color, double size = 7, bool pulse = false) => new Div
    {
        Class = Ui.Join("shrink-0 rounded-full", pulse ? "kit-pulse" : null),
        Style = $"width:{KitStyle.Px(size)};height:{KitStyle.Px(size)};background:{TracePalette.Css(color)}",
    };

    /// <summary>The pulsing accent dot of live things (flow.css <c>.trace-live-pulse</c>).</summary>
    public static Node LivePulse(double size = 6) => Dot(TracePalette.Current.Accent, size, pulse: true);

    /// <summary>A legend entry: its mark, then the text (session.tsx <c>Legend</c>).</summary>
    public static Node Legend(string text, LegendMark mark, Color color)
    {
        var css = TracePalette.Css(color);
        Node swatch = mark switch
        {
            LegendMark.Swatch => new Div { Class = "size-2.5 shrink-0 rounded-[3px]", Style = $"background:{css}" },
            LegendMark.Dot => new Div { Class = "size-2 shrink-0 rounded-full", Style = $"background:{css}" },
            LegendMark.Ring => new Div { Class = "size-2 shrink-0 rounded-full border-[1.5px]", Style = $"border-color:{css}" },
            LegendMark.Pill => new Div { Class = "h-2.5 w-4 shrink-0 rounded-full border border-dashed bg-surface-muted", Style = $"border-color:{css}" },
            LegendMark.Line => new Div { Class = "h-0.5 w-[18px] shrink-0", Style = $"background:{css}" },
            LegendMark.DashedLine => new Div { Class = "h-0.5 w-[18px] shrink-0", Style = $"background:repeating-linear-gradient(90deg,{css} 0 5px,transparent 5px 9px)" },
            _ => throw new ArgumentOutOfRangeException(nameof(mark)),
        };
        return new Div { Class = "flex shrink-0 flex-row items-center gap-1.5 whitespace-nowrap text-[11.5px] text-secondary", Children = [swatch, new Span { Children = [text] }] };
    }

    /// <summary>
    /// Why a trace view has nothing to show (error.tsx <c>TraceError</c>): a warning alert; a 404 on <c>/api/traces</c> means the connected server predates tracing.
    /// </summary>
    public static Node Error(Exception? error)
    {
        var unsupported = TraceQueries.IsUnsupported(error);
        return Ui.Alert(AlertTone.Warning, Loc.T(unsupported ? "traces.error.unsupportedTitle" : "traces.error.title"),
            content: Ui.Text(unsupported ? Loc.T("traces.error.unsupported") : error?.Message ?? "", 13, wrap: true), cls: "shrink-0");
    }

    /// <summary>Whether things may move by themselves (Arc's motion level, the system's "reduce motion").</summary>
    public static bool Animates(UIRoot? root)
        => root is not null && ArcThemeManager.Peek().MotionLevel == ArcMotionLevel.Full;

    /// <summary>Runs <paramref name="tick"/> every <paramref name="interval"/> on the window's clock until disposed.</summary>
    public static IDisposable Every(UIRoot root, TimeSpan interval, Action tick) => new Ticker(root, interval, tick);

    private sealed class Ticker : IDisposable
    {
        private readonly UIRoot _root;
        private readonly TimeSpan _interval;
        private readonly Action _tick;
        private IDisposable? _next;
        private bool _done;

        public Ticker(UIRoot root, TimeSpan interval, Action tick)
        {
            (_root, _interval, _tick) = (root, interval, tick);
            Next();
        }

        private void Next() => _next = _root.Clock?.Schedule(_interval, () =>
        {
            if (_done) return;
            _tick();
            if (!_done) Next();
        });

        public void Dispose()
        {
            _done = true;
            _next?.Dispose();
        }
    }
}
