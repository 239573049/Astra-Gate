using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using Astra.Desktop.Core.Traces;
using AwAUI;
using AwAUI.UI;
using TraceTone = Astra.Desktop.Core.Traces.Tone;

namespace Astra.Desktop.Components.Traces;

/// <summary>
/// What the canvases need of the live request feed: the in-flight rows (cards that read what their call is doing, dots on the topology lines), the clock and how
/// to open a request's trace (live.tsx <c>useLiveRequest</c> / <c>useNow</c> / the dot's <c>navigate</c>).
/// </summary>
/// <param name="Store">The page's live rows.</param>
/// <param name="NowMs">The page clock in Unix ms.</param>
/// <param name="OpenRequest">Opens a request's trace.</param>
public sealed record TraceLiveContext(LiveRequestStore Store, Func<double> NowMs, Action<string> OpenRequest)
{
    /// <summary>A live row by id.</summary>
    public RequestSummaryDto? Get(string id) => Store.Get(id);
}

/// <summary>
/// One node of a trace canvas (nodes.tsx <c>CardNodeView</c> / <c>HubNodeView</c> / <c>ProviderNodeView</c>, styled as flow.css <c>.trace-node</c> / <c>.trace-hub</c> /
/// <c>.trace-provider</c>): brand icon, title and secondary lines, tone borders, the dashed tool pill, the folded-group stack, the failed / retried / slow flag, the
/// live badge. Sizes are the model's (the web's pixels). An in-flight card and the busy hub breathe: the canvas moves the ring (<see cref="Shadow"/>).
/// </summary>
public sealed partial class TraceNodeView : View
{
    // A provider card's geometry is fixed so its lines can end on a row before the card is measured (flow.css .trace-provider / .trace-row): 1 px border, 8 px
    // padding, a 34 px header, 8 px gap, then 30 px rows 4 px apart. The classes below draw the same numbers.
    private const double RowsTop = 1 + 8 + 34 + 8;
    private const double RowHeight = 30;
    private const double RowGap = 4;

    /// <summary>Where row <paramref name="index"/>'s line ends on a provider card: its vertical centre, from the card's top (the left border is the x).</summary>
    public static double RowCenterY(int index) => RowsTop + index * (RowHeight + RowGap) + RowHeight / 2;

    /// <summary>The node drawn.</summary>
    public TraceNode Node { get; set; } = null!;

    /// <summary>Selected: the accent ring.</summary>
    public bool Selected { get; set; }

    /// <summary>The live feed, when the canvas has one.</summary>
    public TraceLiveContext? Live { get; set; }

    /// <summary>A client kind's display name (icon fallbacks).</summary>
    public Func<string?, string> ClientLabel { get; set; } = null!;

    /// <summary>The box that carries the ring and the shadow, for the breathing.</summary>
    public Ref<Element> Box { get; set; } = null!;

    /// <summary>Whether <paramref name="node"/> breathes (an in-flight card, a busy hub).</summary>
    public static bool Breathes(TraceNode node) => node.Kind == NodeKind.Hub ? node.Busy : node.Card?.Pending is not null;

    /// <inheritdoc />
    protected override Node Render()
    {
        var palette = TracePalette.Current;
        return Node.Kind == NodeKind.Hub ? Hub(palette) : Card(palette, Node.Card ?? new CardData { Title = Node.Id });
    }

    /// <summary>The node's ring and shadow; <paramref name="breathe"/> (0–1) is how far the breathing ring is out (flow.css <c>trace-pending</c> / <c>trace-breathe</c>).</summary>
    public static string Shadow(TraceNode node, bool selected, TracePalette p, double breathe)
    {
        static string Ring(double spread, Color color) => $"0 0 0 {KitStyle.Px(spread)} {TracePalette.Css(color)}";
        if (node.Kind == NodeKind.Hub)
            return string.Join(',', new[]
            {
                selected ? Ring(2, p.Accent) : Ring(0.5, p.Separator),
                node.Busy && breathe > 0 ? Ring(6 * breathe, TracePalette.WithAlpha(p.Accent, 0.3)) : null,
                selected ? "0 8px 24px #00000038" : "0 8px 24px #0000002e",
            }.Where(s => s is not null));
        var d = node.Card;
        if (d?.Group == true)
        {
            // a folded run of steps: a little stack (flow.css .trace-node.is-group)
            var (solid, line) = (TracePalette.Css(p.SurfaceSolid), TracePalette.Css(p.Separator));
            return $"4px 4px 0 -1px {solid},4px 4px 0 0 {line},8px 8px 0 -2px {solid},8px 8px 0 -1px {line}";
        }
        if (selected) return $"{Ring(2, p.Accent)},0 8px 22px #00000038";
        var pending = d?.Pending is not null && breathe > 0 ? Ring(4 * breathe, TracePalette.WithAlpha(p.Accent, 0.22)) : null;
        var resting = d?.Pill == true ? null : "0 1px 2px #00000014";
        return pending is null ? resting ?? "none" : resting is null ? pending : $"{pending},{resting}";
    }

    private Node Hub(TracePalette p) => new Div
    {
        Class = "relative size-24",
        Children =
        [
            // the shadow sits on an unclipped frame; the picture is clipped to the corners inside it
            new Div
            {
                Ref = Box,
                Class = "size-24 rounded-[24px] bg-white",
                Style = $"box-shadow:{Shadow(Node, Selected, p, 0)}",
                Children = [new Image { Source = AppAssets.LogoMark, Class = "pointer-events-none size-24 rounded-[24px] object-cover" }],
            },
            Node.Note is { } note ? HubNote(note, p) : null,
        ],
    };

    // The switch a request just made, or where one was just sent (nodes.tsx .trace-hub-note), above the logo and wider than it.
    private static Div HubNote(HubNote note, TracePalette p)
    {
        var warn = note.Tone == "warn";
        var color = warn ? p.Orange : p.Accent;
        return new Div
        {
            Class = "pointer-events-none absolute -top-[30px] left-1/2 flex h-[22px] w-max -translate-x-1/2 flex-row items-center rounded-full border px-2.5 text-[11.5px] font-medium whitespace-nowrap",
            Style = $"color:{TracePalette.Css(color)};background:{TracePalette.Css(warn ? TracePalette.Mix(p.Orange, 0.1, p.SurfaceSolid) : p.SurfaceSolid)};"
                + $"border-color:{TracePalette.Css(TracePalette.WithAlpha(color, warn ? 0.65 : 0.55))};box-shadow:0 4px 14px #00000029",
            Children = [note.Text],
        };
    }

    private Node Card(TracePalette p, CardData d)
    {
        var border = d.Tone switch
        {
            TraceTone.Warn => TracePalette.Mix(p.Orange, 0.6, p.Separator),
            TraceTone.Error => TracePalette.Mix(p.Red, 0.6, p.Separator),
            TraceTone.Ok => TracePalette.Mix(p.Green, 0.45, p.Separator),
            _ => p.Separator,
        };
        if (d.Pending is not null) border = TracePalette.Mix(p.Accent, 0.6, p.Separator);
        var fill = d.Pill ? p.SurfaceMuted : d.Tone == TraceTone.Sub ? TracePalette.Mix(p.Accent2, 0.12, p.SurfaceSolid) : p.SurfaceSolid;
        var size = $"{(Node.Width is { } w ? $"width:{KitStyle.Px(w)};" : "")}{(Node.Height is { } h ? $"height:{KitStyle.Px(h)};" : "")}";
        return new Div
        {
            Class = Ui.Join("group relative", d.Dim ? "opacity-[0.32]" : null),
            Children =
            [
                new Div
                {
                    Ref = Box,
                    Class = Ui.Join("flex min-w-0 flex-col justify-center border group-hover:border-accent/50!",
                        d.Pill ? "rounded-full border-dashed px-[13px] py-[5px]" : "rounded-[12px] px-2.5 py-2",
                        d.Tone == TraceTone.Idle ? "opacity-75" : null),
                    Style = $"{size}background:{TracePalette.Css(fill)};border-color:{TracePalette.Css(border)};box-shadow:{Shadow(Node, Selected, p, 0)}",
                    Children = [Node.Kind == NodeKind.Provider ? Provider(d, Node.Rows ?? [], p) : Content(d, p)],
                },
                d.Flag is { } flag
                    ? new Div
                    {
                        Class = "pointer-events-none absolute -top-[9px] left-2.5 flex h-[18px] flex-row items-center rounded-full px-[7px] text-[10.5px] font-semibold whitespace-nowrap text-white",
                        Style = $"background:{TracePalette.Css(flag.Tone == TraceTone.Error ? p.Red : TracePalette.Mix(p.Orange, 0.85, Color.Black))}",
                        Children = [flag.Text],
                    }
                    : null,
                d.Live is > 0 and var count
                    ? new Div
                    {
                        Class = "pointer-events-none absolute -top-[9px] right-2.5 flex h-[18px] flex-row items-center gap-[5px] rounded-full border px-[7px] text-[10.5px] font-semibold whitespace-nowrap",
                        Style = $"color:{TracePalette.Css(p.Accent)};background:{TracePalette.Css(p.SurfaceSolid)};border-color:{TracePalette.Css(TracePalette.Mix(p.Accent, 0.45, p.Separator))}",
                        Children = [TraceUi.LivePulse(), new Span { Children = [Loc.T("traces.live.badge", ("count", count))] }],
                    }
                    : null,
            ],
        };
    }

    private Node Content(CardData d, TracePalette p)
    {
        var size = d.Stacked ? 28 : 26;
        Node? icon = d.Client is { Length: > 0 } client ? BrandIcon.Client(client, size, fallbackName: ClientLabel(client))
            : d.Provider is { } provider ? BrandIcon.Provider(provider.Name, provider.Icon, size) : null;
        var text = new Div { Class = "flex min-w-0 flex-col", Children = [Title(d.Title)] };
        foreach (var line in d.Lines) text.Children.Add(Line(line));
        if (d.Status is { } status)
        {
            // what the client's agent is doing right now (.trace-status): thinking accent-2, writing accent, tools green, retrying orange
            var color = status.Tone switch
            {
                "think" => p.Accent2,
                "write" => p.Accent,
                "tool" or "run" => p.Green,
                "warn" => p.Orange,
                _ => p.Label2,
            };
            text.Children.Add(TraceUi.Text(status.Text, 11.5, color, Weight.Medium, "leading-[16px]"));
        }
        if (d.Pending is { } id && Live is not null) text.Children.Add(new PendingLineView { Key = id, Live = Live, Id = id });
        if (icon is null) return text;
        return new Div
        {
            Class = d.Stacked ? "flex min-w-0 flex-col items-start gap-2" : "flex min-w-0 flex-row items-center gap-2.5",
            Children = [icon, text],
        };
    }

    private static Node Title(string text) => Ui.Text(text, 12.5, weight: Weight.SemiBold, cls: "leading-[17px]");

    private static Node Line(string text) => Ui.Text(text, 11.5, Ink.Secondary, cls: "leading-[16px]");

    // A provider's card: brand, name and status line, then one row per account (or its API key) — status dot, name, requests on it now, its cooldown / remaining
    // quota — lit accent while a request is served there and red right after one was refused there.
    private static Div Provider(CardData d, IReadOnlyList<AccountRow> rows, TracePalette p)
    {
        var text = new Div { Class = "flex min-w-0 flex-col", Children = [Title(d.Title)] };
        foreach (var line in d.Lines) text.Children.Add(Line(line));
        var list = new Div { Class = "flex min-w-0 flex-col gap-1" };
        foreach (var row in rows)
        {
            var ok = row.Status == "ok";
            var (fill, edge) = row.Hit switch
            {
                "on" => (TracePalette.Mix(p.Accent, 0.14, p.SurfaceMuted), TracePalette.WithAlpha(p.Accent, 0.6)),
                "fail" => (TracePalette.Mix(p.Red, 0.14, p.SurfaceMuted), TracePalette.WithAlpha(p.Red, 0.65)),
                _ => (p.SurfaceMuted, Color.Transparent),
            };
            list.Children.Add(new Div
            {
                Key = row.Id,
                // a column: it stretches the tooltip's box, which is otherwise as wide as its content
                Class = "flex min-w-0 flex-col",
                Children =
                [
                    Ui.Tip($"{row.Name} · {row.Detail}", new Div
                    {
                        Class = Ui.Join("flex h-[30px] w-full min-w-0 flex-row items-center gap-[7px] rounded-[8px] border px-2", row.Dim && !d.Dim ? "opacity-[0.32]" : null),
                        Style = $"background:{TracePalette.Css(fill)};border-color:{TracePalette.Css(edge)}",
                        Children =
                        [
                            TraceUi.Dot(ok ? p.Green : row.Status == "cooldown" ? p.Orange : p.Label3),
                            Ui.Text(row.Name, 12, cls: "flex-1"),
                            row.Live > 0
                                ? new Div
                                {
                                    Class = "flex h-4 min-w-4 shrink-0 items-center justify-center rounded-full px-1 text-[10px] font-bold text-white",
                                    Style = $"background:{TracePalette.Css(p.Accent)}",
                                    Children = [row.Live.ToString(CultureInfo.InvariantCulture)],
                                }
                                : null,
                            TraceUi.Text(row.Detail, 11, ok ? p.Label2 : p.Orange, cls: "shrink-0"),
                        ],
                    }),
                ],
            });
        }
        return new Div
        {
            Class = "flex min-w-0 flex-col gap-2",
            Children =
            [
                new Div
                {
                    Class = "flex h-[34px] min-w-0 flex-row items-center gap-2.5",
                    Children = [d.Provider is { } provider ? BrandIcon.Provider(provider.Name, provider.Icon, 26) : null, text],
                },
                list,
            ],
        };
    }
}

/// <summary>
/// A session card's live line (live.tsx <c>PendingLine</c>): what its call is doing and for how long, with the stage dot (thinking = accent-2, writing = accent,
/// tool = green, done green, failed red, else muted; pulsing while in progress).
/// </summary>
public sealed partial class PendingLineView : View
{
    /// <summary>The live feed.</summary>
    public TraceLiveContext Live { get; set; } = null!;

    /// <summary>The request.</summary>
    public string Id { get; set; } = "";

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var store = Live.Store;
        void Changed(string id)
        {
            if (id == Id) Refresh();
        }
        store.RowChanged += Changed;
        OnDetach(() => store.RowChanged -= Changed);
        if (Root is { } root) OnDetach(TraceUi.Every(root, TimeSpan.FromSeconds(1), Refresh).Dispose);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (Live.Get(Id) is not { } r) return new Fragment();
        var p = TracePalette.Current;
        var phase = TraceAnalysis.LivePhaseOf(r);
        var color = phase == LivePhase.Failed ? p.Red
            : phase == LivePhase.Done ? p.Green
            : r.Stage?.Split(':')[0] switch
            {
                "thinking" => p.Accent2,
                "writing" => p.Accent,
                "tool" => p.Green,
                _ => TracePalette.WithAlpha(p.Label3, 0.8),
            };
        return new Div
        {
            Class = "flex min-w-0 flex-row items-center gap-1.5 text-[11.5px] leading-[16px] whitespace-nowrap text-secondary",
            Children =
            [
                TraceUi.Dot(color, pulse: phase is not (LivePhase.Done or LivePhase.Failed)),
                new Span { Children = [TraceAnalysis.StageText(r, TraceTexts.FromLoc)] },
                new Span { Class = "tabular-nums", Children = [TraceFormat.Ms(TraceAnalysis.Elapsed(r, Live.NowMs()))] },
            ],
        };
    }
}
