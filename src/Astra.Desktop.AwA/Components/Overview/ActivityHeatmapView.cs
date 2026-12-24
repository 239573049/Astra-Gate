using System.Globalization;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using AwAUI;
using ActivityHeatmapModel = Astra.Desktop.Core.Overview.ActivityHeatmapModel;

namespace Astra.Desktop.Components.Overview;

/// <summary>
/// The overview's contribution heatmap (web <c>components/arc/activity-heatmap</c>). Arc's own heatmap cannot take the web's labels, legend or bubble text, so
/// this is the web's: a month band over a weekday column and Monday-first week columns that spread across the card with 12px cells and 3px gaps, one
/// bubble over the hovered cell, and a foot with the summary and the localized legend. The 371 cells are one painted surface.
/// </summary>
public sealed partial class ActivityHeatmapView : View
{
    private const float Cell = 12, Gap = 3;
    private readonly AwAUI.UI.Ref<Element> _plot = new();
    private readonly AwAUI.UI.Ref<Element> _cells = new();
    private int _hover = -1;

    /// <summary>Days, counts and levels.</summary>
    public ActivityHeatmapModel? Model { get; set; }

    /// <summary>The accessible name.</summary>
    public string Label { get; set; } = "";

    /// <summary>The line under the grid.</summary>
    public string Summary { get; set; } = "";

    /// <summary>The unit in a bubble ("requests").</summary>
    public string Unit { get; set; } = "";

    /// <summary>A bubble's text for a day without any.</summary>
    public string None { get; set; } = "";

    /// <summary>The legend's left end.</summary>
    public string Less { get; set; } = "";

    /// <summary>The legend's right end.</summary>
    public string More { get; set; } = "";

    /// <inheritdoc />
    protected override Node Render()
    {
        if (Model is not { } model) return new Fragment();
        var colors = Levels(ArcThemeManager.Current);
        var cells = new DrawingSurface(ctx => Paint(ctx, model, colors))
        {
            Ref = _cells,
            // Only a new year of data or another theme repaints; a hover does not.
            PaintVersion = HashCode.Combine(model, colors[0], colors[4]),
            Style = $"display:block;width:100%;height:{KitStyle.Px(7 * Cell + 6 * Gap)}",
            OnPointerMove = e => Hover(HitTest(model, e.Position)),
            OnPointerLeave = _ => Hover(-1),
        };
        return new Div
        {
            Class = "min-w-0",
            Children =
            [
                new Div
                {
                    Ref = _plot,
                    Class = "relative flex min-w-0 flex-row gap-1.5 text-[11px] leading-[12px] text-muted",
                    Role = Role.Image,
                    AriaLabel = $"{Label}. {Summary}",
                    Children =
                    [
                        new Div
                        {
                            Class = "flex shrink-0 flex-col items-end gap-[3px] pt-5",
                            Children = [.. Enumerable.Range(0, 7).Select(row => new Div { Key = Index(row), Class = "h-3 whitespace-nowrap", Children = [ActivityHeatmapModel.WeekdayName(row, Loc.Language)] })],
                        },
                        new Div
                        {
                            Class = "min-w-0 flex-1",
                            Children = [new Div { Class = "relative mb-1 h-4", Children = [.. Months(model)] }, cells],
                        },
                        _hover >= 0 && _hover < model.Days.Count ? Bubble(model, _hover) : null,
                    ],
                },
                new Div
                {
                    Class = "mt-3.5 flex flex-row items-center gap-3 border-t border-border pt-3",
                    Children =
                    [
                        new Div { Class = "min-w-0 flex-1", Children = [Ui.Text(Summary, 13, Ink.Secondary)] },
                        new Div
                        {
                            Class = "flex shrink-0 flex-row items-center gap-0.5 text-[11px] text-muted",
                            Children =
                            [
                                Less,
                                .. colors.Select((color, level) => new Div { Key = Index(level), Class = "mx-0.5 size-[11px] rounded-[3px]", Style = $"background-color:{Css(color)}" }),
                                More,
                            ],
                        },
                    ],
                },
            ],
        };
    }

    // Each label starts at its column's left edge and may run on over the quiet columns beside it.
    private static IEnumerable<Node> Months(ActivityHeatmapModel model)
    {
        for (var column = 0; column < model.Weeks; column++)
            if (model.MonthLabels[column] is { } label)
                yield return new Div
                {
                    Key = Index(column),
                    Class = "absolute top-0 whitespace-nowrap",
                    Style = string.Create(CultureInfo.InvariantCulture, $"left:calc((100% + 3px) * {(double)column / model.Weeks:0.#####})"),
                    Children = [label],
                };
    }

    private static string Index(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static string Css(Color c) => string.Create(CultureInfo.InvariantCulture, $"rgb({c.R * 255:0} {c.G * 255:0} {c.B * 255:0})");

    /// <summary>The empty cell and the four shares of the accent over the card (web <c>:where(.cell, .swatch)[data-level]</c>).</summary>
    private static Color[] Levels(ArcThemeState theme)
    {
        var dark = theme.Appearance == ArcAppearance.Dark;
        var accent = Bytes(theme.CssOverrides.TryGetValue("--kit-accent", out var hex) && Color.TryParse(hex, out var chosen) ? chosen : theme.ResolveTokens().Accent);
        var surface = Bytes(Color.Parse(Theme.ThemeTokens.Value("--arc-surface", dark)));
        double[] shares = dark ? [0.28, 0.48, 0.68, 0.88] : [0.20, 0.40, 0.62, 0.85];
        return
        [
            Color.Parse(dark ? "#1f232c" : "#f1f2f5"),
            .. shares.Select(share =>
            {
                var (r, g, b, _) = OklabMix.Mix(accent, share, surface);
                return Color.FromRgb(r, g, b);
            }),
        ];
    }

    private static (byte R, byte G, byte B, double A) Bytes(Color c) => ((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255), 1);

    /// <summary>A cell in a plot <paramref name="width"/> wide: each column takes an equal share of what the gaps leave, its cell centred in it.</summary>
    private static Rect CellRect(int index, int weeks, float width)
    {
        var column = Math.Max(Cell, (width - (weeks - 1) * Gap) / weeks);
        return new Rect(index / 7 * (column + Gap) + (column - Cell) / 2, index % 7 * (Cell + Gap), Cell, Cell);
    }

    private static void Paint(DrawingSurfacePaintContext ctx, ActivityHeatmapModel model, Color[] colors)
    {
        var box = ctx.ContentBox;
        var rects = new List<Rect>();
        for (var level = 0; level < colors.Length; level++)
        {
            rects.Clear();
            for (var i = 0; i < model.Days.Count; i++)
                if (model.Levels[i] == level)
                {
                    var r = CellRect(i, model.Weeks, box.Width);
                    rects.Add(new Rect(box.X + r.X, box.Y + r.Y, r.Width, r.Height));
                }
            if (rects.Count > 0) ctx.DrawingContext.FillRoundRects([.. rects], 3, colors[level]);
        }
    }

    private int HitTest(ActivityHeatmapModel model, Point at)
    {
        if (_cells.Current?.GetBoundingClientRect() is not { } box) return -1;
        var x = at.X - box.X;
        var y = at.Y - box.Y;
        var column = (int)Math.Floor(x / ((box.Width + Gap) / model.Weeks));
        var index = column * 7 + (int)Math.Floor(y / (Cell + Gap));
        if (column < 0 || column >= model.Weeks || y < 0 || index < 0 || index >= model.Days.Count) return -1;
        var cell = CellRect(index, model.Weeks, box.Width);
        return x >= cell.Left && x <= cell.Right && y >= cell.Top && y <= cell.Bottom ? index : -1;
    }

    private void Hover(int index)
    {
        if (index == _hover) return;
        _hover = index;
        Refresh();
    }

    /// <summary>The bubble: 8px off the cell, above it unless the cell is near the top, held inside the card at both sides.</summary>
    private Node? Bubble(ActivityHeatmapModel model, int index)
    {
        if (_plot.Current?.GetBoundingClientRect() is not { } plot || _cells.Current?.GetBoundingClientRect() is not { } box) return null;
        var cell = CellRect(index, model.Weeks, box.Width);
        var place = ActivityHeatmapModel.Place(box.X - plot.X + cell.Center.X, box.Y - plot.Y + cell.Top, plot.Width);
        var x = place.Align switch { BubbleAlign.Start => "0", BubbleAlign.End => "-100%", BubbleAlign.Center => "-50%", _ => throw new InvalidOperationException() };
        return new Div
        {
            Class = "pointer-events-none absolute z-10 whitespace-nowrap rounded-[10px] border border-[color-mix(in_oklab,#eef0f5_14%,var(--arc-foreground))] bg-foreground px-2.5 py-1.5 text-[13px] leading-[18.2px] text-[#eef0f5] shadow-[0_6px_18px_rgb(0_0_0/0.07)] dark:border-[color-mix(in_oklab,#161618_14%,var(--arc-foreground))] dark:text-[#161618] dark:shadow-[0_8px_22px_rgb(0_0_0/0.22)]",
            Style = $"left:{KitStyle.Px(place.Left)};top:{KitStyle.Px(place.Above ? place.Top - 8 : place.Top + 8)};transform:translate({x}, {(place.Above ? "-100%" : "0")})",
            Children = [ActivityHeatmapModel.DayCount(model.Days[index], model.Counts[index], Loc.Language, Unit, None)],
        };
    }
}
