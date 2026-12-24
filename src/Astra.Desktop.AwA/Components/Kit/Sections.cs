namespace Astra.Desktop.Components.Kit;

/// <summary>Headings and key / value lines of a page.</summary>
public static partial class Ui
{
    /// <summary>Web <c>SectionTitle</c>: a 13px medium heading with an optional action on the right, above a card or list.</summary>
    public static Node SectionTitle(string text, Node? action = null)
        => new Div { Class = "mx-1 mb-2 min-w-0", Children = [Split(Text(text, 13, Ink.Foreground, Weight.Medium), action)] };

    /// <summary>Web <c>DetailSection</c>: a titled block inside a sheet (a 12px secondary heading row over its content).</summary>
    public static Node DetailSection(string title, Node? body, Node? action = null)
        => new Div { Class = "flex min-w-0 flex-col gap-2", Children = [Split(Text(title, 12, Ink.Secondary, Weight.Medium), action), body] };

    /// <summary>Web <c>KV</c>: a label on the left, a right-aligned selectable value on the right (12px; mono 11px for ids).</summary>
    public static Node KeyValue(string label, string? value, bool mono = false)
        => KeyValue(label, Selectable(value, mono ? 11 : 12, mono: mono, wrap: false, cls: "text-right"));

    /// <summary>A key / value line whose value is a node.</summary>
    public static Node KeyValue(string label, Node value)
        => new Div { Class = "flex min-w-0 flex-row items-center gap-3 py-1", Children = [Text(label, 12, Ink.Secondary, cls: "shrink-0"), new Div { Class = "flex min-w-0 flex-1 flex-row justify-end", Children = [value] }] };
}

/// <summary>Whether rows and groups below use the compact metrics (36 px rows, tighter padding and gaps): the Settings page provides it.</summary>
public sealed record Density(bool Dense);

/// <summary>
/// An iOS-style grouped list (web <c>Group</c>): an optional small title above, a rounded card of rows separated by hairlines, an optional footnote
/// below. Rows are usually <see cref="SettingsRow"/>s but any node goes in.
/// </summary>
public sealed partial class SettingsGroup : Component
{
    /// <summary>Small heading above the card.</summary>
    public string? Title { get; set; }

    /// <summary>Footnote under the card.</summary>
    public string? Footer { get; set; }

    /// <summary>An explanation of the whole group, shown as a tooltip on an ⓘ after the title (needs a title).</summary>
    public string? Hint { get; set; }

    /// <summary>Right side of the heading.</summary>
    public Node? Action { get; set; }

    /// <summary>The rows; nulls are left out.</summary>
    public IReadOnlyList<Node?> Rows { get; set; } = [];

    /// <inheritdoc />
    protected override Node Build()
    {
        var dense = TryUse<Density>(out var density) && density.Dense;
        var heading = string.IsNullOrEmpty(Title)
            ? null
            : Ui.Tip(Hint, new Div
            {
                Class = "inline-flex min-w-0 flex-row items-center gap-[5px]",
                Children = [Ui.Text(Title, 12, Ink.Secondary, Weight.Medium), string.IsNullOrEmpty(Hint) ? null : Ui.Icon(LucideIconKind.Info, 12, Ink.Muted)],
            });
        return new Div
        {
            Class = dense ? "mb-4 flex min-w-0 flex-col" : "mb-5 flex min-w-0 flex-col",
            Children =
            [
                heading is null && Action is null ? null : new Div { Class = dense ? "mx-1 mb-1.5 min-w-0" : "mx-1 mb-2 min-w-0", Children = [Ui.Split(heading, Action)] },
                Ui.Card(Ui.Divided(Rows)),
                string.IsNullOrEmpty(Footer) ? null : Ui.Text(Footer, 11, Ink.Muted, wrap: true, cls: dense ? "mx-1 mt-1.5" : "mx-1 mt-2"),
            ],
        };
    }
}

/// <summary>
/// One row of a <see cref="SettingsGroup"/> (web <c>Row</c>): optional icon, a label with an optional detail line, and trailing controls. With
/// <see cref="OnPress"/> it is clickable (hover tint, Enter / Space) and may still hold its own controls, which keep their clicks.
/// </summary>
public sealed partial class SettingsRow : Component
{
    /// <summary>The row's name.</summary>
    public string? Label { get; set; }

    /// <summary>The row's name as a node, instead of <see cref="Label"/>.</summary>
    public Node? LabelNode { get; set; }

    /// <summary>A second, smaller line.</summary>
    public string? Detail { get; set; }

    /// <summary>The second line as a node, instead of <see cref="Detail"/>.</summary>
    public Node? DetailNode { get; set; }

    /// <summary>An explanation kept out of the row: an ⓘ after the label shows it as a tooltip.</summary>
    public string? Hint { get; set; }

    /// <summary>Leading glyph or avatar.</summary>
    public Node? Icon { get; set; }

    /// <summary>Highlights the row with the accent tint.</summary>
    public bool Selected { get; set; }

    /// <summary>Makes the row clickable.</summary>
    public Action? OnPress { get; set; }

    /// <summary>The trailing controls; nulls are left out.</summary>
    public IReadOnlyList<Node?> Trailing { get; set; } = [];

    /// <summary>More classes for the row (an opacity, a fill).</summary>
    public string? Class { get; set; }

    /// <inheritdoc />
    protected override Node Build()
    {
        var dense = TryUse<Density>(out var density) && density.Dense;
        var label = LabelNode ?? (Label is null ? null : Ui.Text(Label, 13, cls: "leading-[19px]"));
        if (label is not null && !string.IsNullOrEmpty(Hint))
            label = Ui.Tip(Hint, new Div { Class = "inline-flex max-w-full min-w-0 flex-row items-center gap-[5px]", Children = [label, Ui.Icon(LucideIconKind.Info, 13, Ink.Muted)] });
        var detail = DetailNode ?? (string.IsNullOrEmpty(Detail) ? null : Ui.Text(Detail, 11, Ink.Secondary, cls: "leading-[16px]"));
        var hasTrailing = Trailing.Any(t => t is not null);
        var press = OnPress;
        var row = new Div
        {
            Class = Ui.Join(
                "flex min-w-0 flex-row items-center", dense ? "min-h-9 px-3.5 py-[5px]" : "min-h-11 px-4 py-2", Selected ? "bg-accent-subtle" : null,
                press is null ? null : "cursor-pointer outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring",
                press is not null && !Selected ? "hover:bg-surface-muted" : null, Class),
            Children =
            [
                Icon is null ? null : new Div { Class = "mr-3 flex shrink-0 items-center", Children = [Icon] },
                new Div { Class = "flex min-w-0 flex-1 flex-col justify-center", Children = [label, detail] },
                hasTrailing ? new Div { Class = "ml-3 flex shrink-0 flex-row items-center gap-2", Children = [.. Trailing] } : null,
            ],
        };
        if (press is null) return row;
        row.TabIndex = 0;
        row.Role = Role.Button;
        row.OnClick = e => { if (!Ui.FromInnerControl(e.Target, e.CurrentTarget)) press(); };
        row.OnKeyDown = e =>
        {
            if (e.Key is not ("Enter" or " ") || !ReferenceEquals(e.Target, e.CurrentTarget)) return;
            e.PreventDefault();
            press();
        };
        return row;
    }
}

/// <summary>Shorthand for the rows and groups the pages are made of (web <c>Row label detail icon</c> + children).</summary>
public static class RowBuilder
{
    /// <summary>A row with its trailing controls.</summary>
    public static SettingsRow Row(string? label, string? detail = null, params Node?[] trailing) => new() { Label = label, Detail = detail, Trailing = trailing };

    /// <summary>A row whose explanation is an ⓘ tooltip on the label instead of a second line.</summary>
    public static SettingsRow Hinted(string? label, string? hint, params Node?[] trailing) => new() { Label = label, Hint = hint, Trailing = trailing };

    /// <summary>A group with its rows.</summary>
    public static SettingsGroup Group(string? title, string? footer, params Node?[] rows) => new() { Title = title, Footer = footer, Rows = rows };

    /// <summary>A group whose explanation is an ⓘ tooltip after its title.</summary>
    public static SettingsGroup HintedGroup(string title, string? hint, params Node?[] rows) => new() { Title = title, Hint = hint, Rows = rows };

    /// <summary>A full-width line inside a group card (a note, a button).</summary>
    public static Node Line(Node content, double y = 8) => new Div { Class = "flex min-w-0 flex-col items-start px-4", Style = $"padding-top:{KitStyle.Px(y)};padding-bottom:{KitStyle.Px(y)}", Children = [content] };

    /// <summary>A line of text inside a group card.</summary>
    public static Node NoteLine(string text, Ink ink = Ink.Muted, double size = 12) => Line(Ui.Note(text, ink, size));

    /// <summary>An alert inside a group card.</summary>
    public static Node AlertLine(AlertTone tone, string? title, string? body = null) => new Div { Class = "px-3 py-2", Children = [Ui.Alert(tone, title, body)] };

    /// <summary>Buttons at the right edge of a group.</summary>
    public static Node ButtonBar(params Node?[] buttons) => new Div { Class = "flex flex-row flex-wrap justify-end gap-2 px-4 py-2", Children = [.. buttons] };
}
