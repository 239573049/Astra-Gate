using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using AwAUI;

namespace Astra.Desktop.Components.Traces;

/// <summary>
/// The details of one trace node (inspector.tsx <c>Inspector</c>): kind caption, icon, title and subtitle, label / value rows (values wrap, never truncate: ids, retry
/// reasons and timestamps must stay readable), account lines (topology provider), a monospace block, the raw span data folded away, and links.
/// </summary>
public sealed partial class TraceInspectorView : View
{
    /// <summary>What to show.</summary>
    public InspectorModel Model { get; set; } = null!;

    /// <summary>Follows an action link (a web path under <c>/traces</c>).</summary>
    public Action<TraceRoute>? Open { get; set; }

    /// <summary>A client kind's display name (icon fallback).</summary>
    public Func<string?, string> ClientLabel { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var m = Model;
        var p = TracePalette.Current;
        var icon = !string.IsNullOrEmpty(m.ClientIcon) ? BrandIcon.Client(m.ClientIcon, 32, fallbackName: ClientLabel(m.ClientIcon))
            : m.ProviderIcon is { } provider ? BrandIcon.Provider(provider.Name, provider.Icon, 32) : null;
        var root = new Div
        {
            Class = "flex min-w-0 flex-col gap-3",
            Children =
            [
                new Div
                {
                    Class = "mr-6 flex min-w-0 flex-col gap-0.5",
                    Children =
                    [
                        m.Kind is null ? null : Ui.Text(m.Kind, 11, Ink.Secondary),
                        Ui.Row(10, icon, Ui.Grow(Ui.Stack(0, Ui.Text(m.Title, 15, weight: Weight.SemiBold), string.IsNullOrEmpty(m.Sub) ? null : Ui.Text(m.Sub, 12, Ink.Secondary)))),
                    ],
                },
            ],
        };
        if (m.Rows.Count > 0)
            root.Children.Add(Ui.Divided(m.Rows.Select(row => (Node?)Pair(Ui.Text(row.Label, 12, Ink.Secondary, cls: "shrink-0"),
                Ui.Selectable(row.Value, 12, cls: "text-right"), "py-1"))));
        if (m.Accounts.Count > 0)
            root.Children.Add(Ui.Stack(8,
            [
                Ui.Text(Loc.T("traces.account.title"), 11, Ink.Secondary),
                .. m.Accounts.Select(a => (Node?)Pair(Ui.Text(a.Name, 12, cls: "shrink-0"),
                    a.Muted ? Ui.Text(a.Text, 12, Ink.Secondary, wrap: true, cls: "text-right")
                        : new Div { Class = "text-right text-[12px] break-words", Style = $"color:{TracePalette.Css(p.Orange)}", Children = [a.Text] })),
            ]));
        if (m.Code is { Lines.Count: > 0 } code)
            root.Children.Add(Ui.Stack(6, Ui.Text(code.Title, 11, Ink.Secondary), InspectorLines.Box(code.Lines, raw: false)));
        if (m.Raw is { Lines.Count: > 0 } raw) root.Children.Add(new InspectorRaw { Key = "raw:" + m.Title, Block = raw });
        if (m.Actions.Count > 0)
            root.Children.Add(Ui.Wrap(8, 8, [.. m.Actions.Select(a => (Node?)Ui.Link(a.Label, () => Open?.Invoke(a.Route), 12.5))]));
        return root;
    }

    private static Div Pair(Node label, Node value, string? cls = null)
        => new() { Class = Ui.Join("flex min-w-0 flex-row items-start gap-3", cls), Children = [label, new Div { Class = "min-w-0 flex-1", Children = [value] }] };
}

/// <summary>The raw span data (web <c>&lt;details&gt;</c>): a summary that opens it.</summary>
internal sealed partial class InspectorRaw : View
{
    private bool _open;

    /// <summary>The lines.</summary>
    public InspectorBlock Block { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var summary = new Button
        {
            Class = "cursor-pointer self-start border-0 bg-transparent p-0 text-left text-[11px] text-secondary outline-none hover:text-foreground focus-visible:underline",
            OnClick = _ =>
            {
                _open = !_open;
                Refresh();
            },
            Children = [(_open ? "▾ " : "▸ ") + Block.Title],
        };
        summary.Attributes["type"] = "button";
        summary.Attributes["aria-expanded"] = _open ? "true" : "false";
        return Ui.Stack(6, summary, _open ? InspectorLines.Box(Block.Lines, raw: true) : null);
    }
}

/// <summary>Monospace lines in a muted box: of a rewrite, "- " lines red and "+ " lines green.</summary>
internal static class InspectorLines
{
    /// <summary>The box.</summary>
    public static Node Box(IReadOnlyList<string> lines, bool raw)
    {
        var p = TracePalette.Current;
        var box = new Div { Class = "flex min-w-0 flex-col rounded-[10px] bg-surface-muted px-3 py-2" };
        foreach (var line in lines)
        {
            Color? tone = raw ? null : line.StartsWith("- ", StringComparison.Ordinal) ? p.Red : line.StartsWith("+ ", StringComparison.Ordinal) ? p.Green : null;
            box.Children.Add(new SelectableTextBlock(line)
            {
                Class = Ui.Join("select-text", "min-w-0 font-mono whitespace-pre-wrap break-words text-secondary", raw ? "text-[11px] leading-[18px]" : "text-[11.5px] leading-[19px]"),
                Style = tone is { } color ? $"color:{TracePalette.Css(color)}" : null,
            });
        }
        return box;
    }
}

/// <summary>A stacked bar of where time went, with its legend (inspector.tsx <c>TimeBar</c>), in a card.</summary>
public static class TimeBarView
{
    /// <summary>The card for <paramref name="bar"/>.</summary>
    public static Node Create(TimeBar bar)
    {
        var p = TracePalette.Current;
        var flex = bar.Flex();
        var strip = new Div { Class = "flex h-3.5 min-w-0 flex-row gap-0.5 overflow-hidden rounded-[7px]" };
        var legend = new Div { Class = "flex min-w-0 flex-row flex-wrap items-center gap-x-4 gap-y-1.5" };
        for (var i = 0; i < bar.Parts.Count; i++)
        {
            var part = bar.Parts[i];
            var color = TracePalette.Css(p.Swatch(part.Swatch));
            if (flex[i] is { } weight)
            {
                // the weights carry the widths; none gets thinner than 3 px
                var grow = weight.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
                strip.Children.Add(new Div
                {
                    Key = "part:" + part.Label, Class = "flex min-w-[3px] flex-col", Style = $"flex:{grow} 1 0px;background:{color}",
                    // the tooltip's own box is as wide as its content: a column stretches it over the part
                    Children = [Ui.Tip($"{part.Label} {part.Text}", new Div { Class = "h-3.5 w-full" })],
                });
            }
            legend.Children.Add(new Div
            {
                Key = "legend:" + part.Label,
                Class = "flex shrink-0 flex-row items-center gap-1.5 whitespace-nowrap text-[12px] text-secondary",
                Children =
                [
                    new Div { Class = "size-2.5 shrink-0 rounded-[3px]", Style = $"background:{color}" },
                    new Span { Children = [part.Label] },
                    new Span { Class = "-ml-0.5 font-bold text-foreground", Children = [part.Text] },
                    part.Note is null ? null : new Span
                    {
                        Class = "rounded-[8px] px-1.5 text-[10.5px] text-foreground", Style = $"background:{TracePalette.Css(TracePalette.WithAlpha(p.Accent2, 0.2))}", Children = [part.Note],
                    },
                ],
            });
        }
        return Ui.Card(Ui.Stack(10, Ui.Split(new Div { Class = "text-[12px] font-bold", Children = [bar.Title] }, Ui.Text(bar.Total, 12, Ink.Secondary)), strip, legend), 14, "shrink-0");
    }
}
