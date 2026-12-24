using System.Globalization;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.Platform;
using AwAUI;
using AwAUI.UI;
using Timeline = Astra.Desktop.Core.Traces.Timeline;

namespace Astra.Desktop.Components.Traces;

/// <summary>
/// The turn on one time axis (session.tsx <c>Timeline</c>): a header with time ticks, then a row per call (split into the model's phases), retried attempt, tool gap and
/// call in flight; click a row to select it. The selected row's inspector sits beside the card, wrapping under it when there is no room.
/// </summary>
public sealed partial class TraceTimelineView : View
{
    private readonly Dictionary<string, Ref<Element>> _rows = new(StringComparer.Ordinal);
    private readonly Ref<Element> _view = new();
    private readonly ScrollController _scroll = new();
    private bool _started;
    private (string Id, int Seq)? _focused;

    /// <summary>The rows (built with the live calls at the current second).</summary>
    public Timeline Timeline { get; set; } = Timeline.Empty;

    /// <summary>The selected row's <c>selectId</c>.</summary>
    public string? Selected { get; set; }

    /// <summary>A row was clicked.</summary>
    public Action<string>? SelectRequested { get; set; }

    /// <summary>The selected row's details, or null.</summary>
    public InspectorModel? Inspector { get; set; }

    /// <summary>Follows an inspector's link.</summary>
    public Action<TraceRoute>? OpenRoute { get; set; }

    /// <summary>A client kind's display name (icon fallbacks).</summary>
    public Func<string?, string> ClientLabel { get; set; } = null!;

    /// <summary>A row to scroll into view (the "next anomaly" button), with a counter so that the same one moves again.</summary>
    public (string Id, int Seq)? Focus { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (!_started)
        {
            _started = true;
            _focused = Focus;
        }
        if (Focus is { } focus && focus != _focused)
        {
            _focused = focus;
            // the row may be new: look for it after this build is laid out
            UiThread.Post(() => Reveal(focus.Id));
        }
        var p = TracePalette.Current;
        foreach (var gone in _rows.Keys.Except(Timeline.Rows.Select(r => r.Id)).ToList()) _rows.Remove(gone);
        var rows = new Div { Class = "flex min-w-[720px] flex-col gap-0.5", Children = [Header()] };
        foreach (var row in Timeline.Rows) rows.Children.Add(Row(row, p));
        return new Div
        {
            Ref = _view,
            ScrollController = _scroll,
            Class = "min-h-0 flex-1 overflow-x-hidden overflow-y-auto",
            Children =
            [
                new Div
                {
                    Class = "flex min-w-0 flex-row flex-wrap items-start gap-3",
                    Children =
                    [
                        new Div { Class = Ui.Join(Ui.CardClass, "flex-[999_1_640px] p-3"), Children = [new Div { Class = "min-w-0 overflow-x-auto", Children = [rows] }] },
                        Inspector is not { } model ? null : new Div
                        {
                            Class = Ui.Join(Ui.CardClass, "flex-[1_1_300px] p-3.5"),
                            Children = [new TraceInspectorView { Model = model, Open = OpenRoute, ClientLabel = ClientLabel }],
                        },
                    ],
                },
            ],
        };
    }

    // session.tsx scrollIntoView({ block: 'nearest', behavior: 'smooth' }): only as far as needed, over 300 ms; at once when motion is off
    private void Reveal(string id)
    {
        if (_view.Current is not { IsAttached: true } view || _rows.GetValueOrDefault(id)?.Current is not { IsAttached: true } row) return;
        var at = row.GetBoundingClientRect();
        var from = _scroll.OffsetY;
        var target = TimelineScroll.Nearest(from, _scroll.ViewportSize.Height, at.Top - view.GetBoundingClientRect().Top + from, at.Height, _scroll.ContentSize.Height);
        if (Math.Abs(target - from) < 0.5) return;
        _ = _scroll.ScrollTo(_scroll.OffsetX, target, TraceUi.Animates(Root) ? new ScrollAnimation { Duration = TimeSpan.FromMilliseconds(TimelineScroll.SmoothMs) } : ScrollAnimation.Instant);
    }

    private Div Header()
    {
        var ticks = new Div { Class = "relative h-4 self-end" };
        foreach (var ms in TimelineBuilder.Ticks(Timeline.TotalMs))
            ticks.Children.Add(new Div
            {
                Key = "tick:" + ms.ToString(CultureInfo.InvariantCulture),
                Class = "absolute top-0 -translate-x-1/2 text-[11px] leading-4 whitespace-nowrap text-muted",
                Style = $"left:{Percent(ms)}",
                Children = [TraceFormat.Ms(ms)],
            });
        return new Div
        {
            Class = "mx-2 grid h-6 grid-cols-[240px_minmax(0,1fr)_64px] gap-3",
            Children =
            [
                Ui.Text(Loc.T("traces.timeline.node"), 11, Ink.Muted, cls: "self-end leading-4"), ticks,
                Ui.Text(Loc.T("traces.timeline.duration"), 11, Ink.Muted, cls: "self-end text-right leading-4"),
            ],
        };
    }

    private Node Row(TimelineRow row, TracePalette p)
    {
        if (!_rows.TryGetValue(row.Id, out var element)) _rows[row.Id] = element = new Ref<Element>();
        var on = Selected == row.SelectId;
        var id = row.SelectId;
        void Choose() => SelectRequested?.Invoke(id);
        var cell = new Div
        {
            Key = row.Id,
            Ref = element,
            Class = Ui.Join("grid h-[30px] w-full shrink-0 cursor-pointer grid-cols-[240px_minmax(0,1fr)_64px] items-center gap-3 rounded-[8px] px-2 outline-none focus-visible:ring-2 focus-visible:ring-focus-ring",
                on ? null : "hover:bg-surface-muted"),
            Style = on ? $"background:{TracePalette.Css(TracePalette.WithAlpha(p.Accent, 0.14))}" : null,
            TabIndex = 0,
            Role = Role.Button,
            AriaLabel = row.Label,
            OnClick = _ => Choose(),
            OnKeyDown = e =>
            {
                if (e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                Choose();
            },
            Children =
            [
                new Div
                {
                    Class = "flex min-w-0 flex-row items-center gap-1.5",
                    Style = $"padding-left:{KitStyle.Px(row.Depth * 18)}",
                    Children =
                    [
                        Ui.Text(row.Label, 12, weight: row.Depth == 0 ? Weight.SemiBold : Weight.Normal),
                        row.Flag is not { } flag ? null : new Span
                        {
                            Class = "shrink-0 rounded-[8px] px-1.5 text-[10px] font-semibold text-white",
                            Style = $"background:{TracePalette.Css(flag == Anomaly.Error ? p.Red : p.Orange)}",
                            Children = [Loc.T("traces.flag." + flag.ToString().ToLowerInvariant())],
                        },
                    ],
                },
                Bar(row, p),
                Ui.Text(TraceFormat.Ms(row.DurationMs), 12, Ink.Secondary, cls: "text-right"),
            ],
        };
        return row.Detail is null ? cell : new Tooltip { Key = row.Id, Content = row.Detail, DelayMs = 400, Children = [cell] };
    }

    // The track with either the call drawn faint under its phase segments, or a single bar in the row kind's color.
    private Div Bar(TimelineRow row, TracePalette p)
    {
        var track = new Div { Class = "relative h-3.5 overflow-hidden rounded-[4px] bg-surface-muted" };
        var color = p.Bar(row.Kind);
        var live = row.Kind == TimelineRowKind.Live;
        if (row.Segments is { Count: > 0 } segments)
        {
            // the call, faint, under the phases the model went through
            track.Children.Add(Part("call", "min-w-[3px] rounded-[4px]", row.StartMs, row.EndMs, TracePalette.Css(TracePalette.WithAlpha(color, 0.22)), pulse: false));
            for (var i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                // a call in flight: its current phase pulses
                track.Children.Add(Part("phase" + i.ToString(CultureInfo.InvariantCulture), "min-w-[2px] rounded-[3px]", s.From, Math.Max(s.From, s.To), TracePalette.Css(p.Phase(s.Kind)),
                    live && i == segments.Count - 1));
            }
            return track;
        }
        var red = TracePalette.Css(p.Red);
        var fill = row.Flag == Anomaly.Error ? red
            : row.Kind == TimelineRowKind.AttemptFail ? $"repeating-linear-gradient(135deg,{red} 0 4px,{TracePalette.Css(TracePalette.WithAlpha(p.Red, 0.45))} 4px 8px)"
            : TracePalette.Css(color);
        track.Children.Add(Part("bar", "min-w-[3px] rounded-[4px]", row.StartMs, row.EndMs, fill, live));
        return track;
    }

    private Div Part(string key, string cls, double from, double to, string fill, bool pulse) => new()
    {
        Key = key,
        Class = Ui.Join("absolute inset-y-0", cls, pulse && TraceUi.Animates(Root) ? "animate-pulse motion-reduce:animate-none" : null),
        Style = $"left:{Percent(from)};width:{Percent(to - from)};background:{fill}",
    };

    private string Percent(double ms) => TimelineBuilder.Percent(ms, Timeline.TotalMs).ToString("0.####", CultureInfo.InvariantCulture) + "%";
}
