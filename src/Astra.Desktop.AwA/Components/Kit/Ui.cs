using Astra.Desktop.Core.I18n;
using AwAUI.Svg;

namespace Astra.Desktop.Components.Kit;

/// <summary>One entry of a <see cref="Ui.Menu"/> / <see cref="Ui.MoreMenu"/>.</summary>
public sealed record MenuItem(string Label, LucideIconKind? Icon, Action OnSelect, bool Destructive = false, bool SeparatorBefore = false, bool Enabled = true);

/// <summary>One choice of a <see cref="Ui.Choice(IEnumerable{Option}, string?, Action{string}, double?, string?, string?, bool, ControlSize)"/>.</summary>
public sealed record Option(string Value, string Label, string? Detail = null, LucideIconKind? Icon = null, bool Enabled = true);

/// <summary>
/// The app's shared vocabulary, in the web's words (<c>Button size="sm"</c>, a muted 12px note, a card with divided rows): small builders over
/// Arc's controls and the theme's classes. They return fresh nodes — a node belongs to one place in one build and is never kept. Inputs that hold
/// a typed value keep what the user types themselves (<see cref="TextInput"/>); switches, selects and segments always show the value they are given,
/// so the page decides (after a confirmation, after the server saved) and then rebuilds.
/// </summary>
public static partial class Ui
{
    // ---- text

    /// <summary>One line of text, trimmed with an ellipsis; <paramref name="wrap"/> lets it take several.</summary>
    public static Node Text(string? text, double size = 13, Ink ink = Ink.Foreground, Weight weight = Weight.Normal, bool wrap = false, bool mono = false, string? cls = null)
        => new Div
        {
            Class = Join(wrap ? "min-w-0 whitespace-pre-wrap break-words" : "min-w-0 truncate", KitStyle.SizeClass(size), ink.Class(), weight.Class(), mono ? "font-mono" : null, cls),
            Style = KitStyle.SizeStyle(size),
            Children = [text ?? ""],
        };

    /// <summary>A muted explanation that wraps (web <c>text-[12px] text-[var(--text-muted)]</c>).</summary>
    public static Node Note(string? text, Ink ink = Ink.Muted, double size = 12, string? cls = null) => Text(text, size, ink, wrap: true, cls: cls);

    /// <summary>Text the user can select and copy (ids, messages, bodies).</summary>
    public static Node Selectable(string? text, double size = 12, Ink ink = Ink.Foreground, bool mono = false, bool wrap = true, string? cls = null)
        => new SelectableTextBlock(text ?? "")
        {
            Class = Join("select-text", wrap ? "min-w-0 whitespace-pre-wrap break-words" : "min-w-0 truncate", KitStyle.SizeClass(size), ink.Class(), mono ? "font-mono" : null, cls),
            Style = KitStyle.SizeStyle(size),
        };

    /// <summary>The red text of a failed query inside a page.</summary>
    public static Node ErrorText(string? text) => Text(text, 12, Ink.Danger, wrap: true, cls: "mb-5");

    /// <summary>A text link.</summary>
    public static Node Link(string text, Action onClick, double size = 12, string? cls = null)
    {
        var link = new Button
        {
            Class = Join("cursor-pointer border-0 bg-transparent p-0 text-left text-accent outline-none hover:underline focus-visible:underline", KitStyle.SizeClass(size), cls),
            OnClick = _ => onClick(),
            Children = [text],
        };
        link.Attributes["type"] = "button";
        return link;
    }

    /// <summary>A bulleted list of lines.</summary>
    public static Node Bullets(IEnumerable<string> lines, double size = 12, Ink ink = Ink.Secondary)
        => Stack(2, [.. lines.Select(line => (Node?)Row(6, Text("•", size, ink, cls: "self-start shrink-0"), Text(line, size, ink, wrap: true, cls: "flex-1")))]);

    // ---- icons and small marks

    /// <summary>A Lucide icon in the surrounding text color, or <paramref name="ink"/>.</summary>
    public static Node Icon(LucideIconKind kind, double size = 14, Ink ink = Ink.Inherit, string? cls = null)
        => new Icon(Lucide.Document(kind)) { Size = KitStyle.Px(size), Class = Join("shrink-0", ink.Class(), cls) };

    /// <summary>The busy mark (web <c>Spinner</c>).</summary>
    public static Node Spinner(double size = 14, string? cls = null) => Icon(LucideIconKind.LoaderCircle, size, Ink.Muted, Join("animate-spin", cls));

    /// <summary>A small badge.</summary>
    public static Node Badge(string text, Tone tone = Tone.Neutral, string? tip = null, bool dot = false)
        => Tip(tip, new Badge { Variant = tone.BadgeVariant(), ShowDot = dot, Class = "min-h-[22px] px-2 py-0 text-[11px]", Children = [text] });

    /// <summary>A badge from a logic tone name (neutral, accent, green, orange, red).</summary>
    public static Node Badge(string text, string tone, string? tip = null) => Badge(text, ToneNamed(tone), tip);

    /// <summary>The tone a logic class names.</summary>
    public static Tone ToneNamed(string? tone) => tone switch
    {
        "accent" => Tone.Accent,
        "green" => Tone.Green,
        "orange" => Tone.Orange,
        "red" => Tone.Red,
        _ => Tone.Neutral,
    };

    /// <summary>A status dot.</summary>
    public static Node Dot(Tone tone, bool pulse = false) => new StatusDot { Tone = tone, IsPulsing = pulse };

    /// <summary>A status dot of a logic <see cref="Core.Settings.DotTone"/>.</summary>
    public static Node Dot(Core.Settings.DotTone tone) => Dot(tone switch
    {
        Core.Settings.DotTone.Green => Tone.Green,
        Core.Settings.DotTone.Orange => Tone.Orange,
        Core.Settings.DotTone.Red => Tone.Red,
        _ => Tone.Neutral,
    });

    /// <summary>Shows <paramref name="tip"/> over <paramref name="target"/>; without a tip the target itself.</summary>
    public static Node Tip(string? tip, Node target, Side side = Side.Top)
        => string.IsNullOrEmpty(tip) ? target : new Tooltip { Content = tip, Side = side, DelayMs = 400, Children = [target] };

    // ---- buttons and menus

    /// <summary>
    /// A button: text and / or a Lucide icon. An icon alone needs <paramref name="tip"/> (its accessible name and tooltip). While
    /// <paramref name="loading"/> it shows Arc's spinner and takes no clicks.
    /// </summary>
    public static Node Button(
        string? text, Action? onClick, ButtonVariant variant = ButtonVariant.Secondary, LucideIconKind? icon = null, bool loading = false,
        bool enabled = true, string? tip = null, ControlSize size = ControlSize.Small, string? cls = null, Node? leading = null)
    {
        var button = new ArcButton
        {
            Variant = variant,
            Size = size,
            IsLoading = loading,
            Disabled = !enabled,
            OnClick = _ => onClick?.Invoke(),
            Class = Join(text is null ? SquareClass(size) : null, cls),
            Children = [leading ?? (icon is { } kind ? Icon(kind, size == ControlSize.Large ? 16 : 14) : null), text],
        };
        if (tip is null) return button;
        button.Rest = new AttributeDictionary { ["aria-label"] = text ?? tip };
        return Tip(tip, button);
    }

    /// <summary>An icon-only ghost button; <paramref name="label"/> is its name and tooltip.</summary>
    public static Node IconButton(LucideIconKind icon, string label, Action? onClick, bool enabled = true, ButtonVariant variant = ButtonVariant.Ghost, bool loading = false, ControlSize size = ControlSize.Small, string? cls = null)
        => Button(null, onClick, variant, icon, loading, enabled, label, size, cls);

    /// <summary>A button that shows its spinner while <paramref name="work"/> runs (errors are the work's own to report).</summary>
    public static Node AsyncButton(
        string? text, Func<Task> work, ButtonVariant variant = ButtonVariant.Secondary, LucideIconKind? icon = null, bool enabled = true, string? tip = null,
        ControlSize size = ControlSize.Small, string? cls = null)
        => new AsyncButton { Text = text, Work = work, Variant = variant, Icon = icon, Enabled = enabled, Tip = tip, Size = size, Class = cls };

    /// <summary>The Cancel button of a sheet: closes it (<see cref="Sheet"/>).</summary>
    public static Node CancelButton(string? text = null) => new SheetCloseButton { Text = text };

    /// <summary>A dropdown of actions opened by <paramref name="trigger"/>.</summary>
    public static Node Menu(Node trigger, IEnumerable<MenuItem> items, PopperAlign align = PopperAlign.End)
    {
        var list = new List<ArcMenuItem>();
        foreach (var item in items)
        {
            if (item.SeparatorBefore && list.Count > 0) list.Add(ArcMenuItem.Separator());
            list.Add(new ArcMenuItem(Label: item.Label, Icon: item.Icon is { } kind ? Lucide.Document(kind) : null, Danger: item.Destructive, IsEnabled: item.Enabled, OnClick: item.OnSelect));
        }
        return new DropdownMenu { Trigger = trigger, Items = list, Align = align };
    }

    /// <summary>A dropdown behind an icon button (web <c>Menu</c> with <c>items</c>).</summary>
    public static Node Menu(string label, LucideIconKind icon, IEnumerable<MenuItem> items)
        => Menu(IconButton(icon, label, null), items);

    /// <summary>The "⋯ More ⌄" button of a table row.</summary>
    public static Node MoreMenu(IEnumerable<MenuItem> items, string? label = null)
    {
        var trigger = new ArcButton
        {
            Variant = ButtonVariant.Secondary,
            Size = ControlSize.Small,
            Children = [Icon(LucideIconKind.Ellipsis), label ?? Loc.T("common.more"), Icon(LucideIconKind.ChevronDown, 12, Ink.Muted)],
        };
        return Menu(trigger, items);
    }

    // ---- inputs

    /// <summary>
    /// A text box that keeps what is typed and reports every change. A new <paramref name="value"/> from the page (a reset, the server's answer)
    /// replaces the text.
    /// </summary>
    public static Node TextBox(
        string? value, Action<string> changed, double? width = null, string? name = null, string? placeholder = null, bool mono = false, bool enabled = true,
        Action? submit = null, bool invalid = false, ControlSize size = ControlSize.Small, LucideIconKind? icon = null, bool autoFocus = false, Node? trailing = null, bool readOnly = false)
        => new TextInput
        {
            Value = value ?? "", Changed = changed, Width = width, Name = name, Placeholder = placeholder, Mono = mono, Enabled = enabled, Submit = submit, Invalid = invalid,
            Size = size, LeadingIcon = icon, AutoFocus = autoFocus, Trailing = trailing, ReadOnly = readOnly,
        };

    /// <summary>A masked box for keys and passwords.</summary>
    public static Node Secret(string? value, Action<string> changed, double? width = null, string? name = null, string? placeholder = null, bool mono = false, bool enabled = true, Action? submit = null, ControlSize size = ControlSize.Small)
        => new TextInput { Value = value ?? "", Changed = changed, Width = width, Name = name, Placeholder = placeholder, Mono = mono, Enabled = enabled, Submit = submit, Size = size, Masked = true };

    /// <summary>A search box (magnifier at the left).</summary>
    public static Node Search(string? value, Action<string> changed, double? width = 220, string? placeholder = null)
        => TextBox(value, changed, width, placeholder ?? Loc.T("common.search"), placeholder ?? Loc.T("common.search"), icon: LucideIconKind.Search);

    /// <summary>A multi-line text box of <paramref name="rows"/> lines.</summary>
    public static Node Area(string? value, Action<string> changed, int rows = 4, string? name = null, string? placeholder = null, bool mono = false, bool enabled = true, double? height = null, bool readOnly = false)
        => new TextInput { Value = value ?? "", Changed = changed, Rows = rows, Name = name, Placeholder = placeholder, Mono = mono, Enabled = enabled, Height = height, ReadOnly = readOnly };

    /// <summary>A number box; empty is null. What does not parse is kept but reported as null.</summary>
    public static Node Number(
        decimal? value, Action<decimal?> changed, double? width = 144, string? name = null, bool integer = false, decimal? min = null, decimal? max = null,
        string? placeholder = null, string? unit = null, bool enabled = true, ControlSize size = ControlSize.Small)
        => new NumberInput { Value = value, Changed = changed, Width = width, Name = name, Integer = integer, Min = min, Max = max, Placeholder = placeholder, Unit = unit, Enabled = enabled, Size = size };

    /// <summary>A number that is saved once it has settled (600 ms after the last change), so not every keystroke is a request.</summary>
    public static Node DeferredNumber(string name, decimal value, Action<decimal> commit, string? unit = null, decimal step = 1, decimal? min = 0, decimal? max = null, bool enabled = true, double width = 144, TimeSpan? delay = null)
        => new DeferredNumber { Width = width, Delay = delay ?? TimeSpan.FromMilliseconds(600), Name = name, Value = value, Commit = commit, Unit = unit, Step = step, Min = min, Max = max, Enabled = enabled };

    /// <summary>A select showing <paramref name="value"/>.</summary>
    public static Node Choice(
        IEnumerable<Option> options, string? value, Action<string> changed, double? width = 160, string? name = null, string? placeholder = null, bool enabled = true,
        ControlSize size = ControlSize.Small)
    {
        var select = new Select
        {
            Options = [.. options.Select(o => new SelectOption(o.Value, o.Label, o.Detail, o.Icon is { } kind ? Lucide.Document(kind) : null, o.Enabled))],
            Value = value ?? "",
            ValueChanged = changed,
            Placeholder = placeholder ?? Loc.T("common.select"),
            Size = size,
            Disabled = !enabled,
            Rest = Named(name),
        };
        return width is { } w ? new Div { Class = "shrink-0 max-w-full", Style = $"width:{KitStyle.Px(w)}", Children = [select] } : select;
    }

    /// <summary>A select of plain value / label pairs.</summary>
    public static Node Choice(
        IEnumerable<(string Value, string Label)> options, string? value, Action<string> changed, double? width = 160, string? name = null, string? placeholder = null, bool enabled = true,
        ControlSize size = ControlSize.Small)
        => Choice(options.Select(o => new Option(o.Value, o.Label)), value, changed, width, name, placeholder, enabled, size);

    /// <summary>A segmented control showing <paramref name="value"/>.</summary>
    public static Node Segmented(IEnumerable<(string Value, string Label)> options, string? value, Action<string> changed, string? name = null, ControlSize size = ControlSize.Small, bool fullWidth = false)
        => new SegmentedControl { Options = [.. options.Select(o => new SegmentedOption(o.Value, o.Label))], Value = value ?? "", ValueChanged = changed, Size = size, FullWidth = fullWidth, Rest = Named(name) };

    /// <summary>A switch showing <paramref name="on"/>; a click only asks, with the state wanted.</summary>
    public static Node Toggle(bool on, Action<bool> asked, string? name = null, bool enabled = true)
        => new Switch { Checked = on, CheckedChanged = asked, Disabled = !enabled, Rest = Named(name) };

    /// <summary>A switch with its caption beside it.</summary>
    public static Node LabeledToggle(bool on, Action<bool> asked, string label, bool captionFirst = false, bool enabled = true)
        => captionFirst ? Row(8, Text(label, 12, Ink.Secondary), Toggle(on, asked, label, enabled)) : Row(8, Toggle(on, asked, label, enabled), Text(label, 12, Ink.Secondary));

    /// <summary>A checkbox with its caption.</summary>
    public static Node Check(bool on, Action<bool> asked, string label, bool enabled = true)
        => new Checkbox { Checked = on, CheckedChanged = asked, Label = label, Disabled = !enabled, Rest = Named(label) };

    /// <summary>Chips of which any number may be on.</summary>
    public static Node Chips(IEnumerable<(string Value, string Label)> options, IEnumerable<string> selected, Action<IReadOnlyList<string>> changed, string? name = null)
        => new Div
        {
            Role = Role.Group, AriaLabel = name,
            Children = [new ChipGroup { Multiple = true, Options = [.. options.Select(o => new ChipOption(o.Value, o.Label))], Values = [.. selected], ValuesChanged = changed }],
        };

    // ---- layout

    /// <summary>A vertical stack with a gap; nulls are left out.</summary>
    public static Node Stack(double gap, params Node?[] children) => new Div { Class = "flex min-w-0 flex-col", Style = $"gap:{KitStyle.Px(gap)}", Children = [.. children] };

    /// <summary>A horizontal line-up, vertically centred.</summary>
    public static Node Row(double gap, params Node?[] children) => new Div { Class = "flex min-w-0 flex-row items-center", Style = $"gap:{KitStyle.Px(gap)}", Children = [.. children] };

    /// <summary>A horizontal line-up that wraps.</summary>
    public static Node Wrap(double gap, double lineGap, params Node?[] children)
        => new Div { Class = "flex min-w-0 flex-row flex-wrap items-center", Style = $"gap:{KitStyle.Px(lineGap)} {KitStyle.Px(gap)}", Children = [.. children] };

    /// <summary><paramref name="left"/> takes the room, <paramref name="right"/> stays at the right edge.</summary>
    public static Node Split(Node? left, Node? right, double gap = 8, bool top = false)
        => new Div
        {
            Class = top ? "flex min-w-0 flex-row items-start" : "flex min-w-0 flex-row items-center",
            Style = $"gap:{KitStyle.Px(gap)}",
            Children = [new Div { Class = "min-w-0 flex-1", Children = [left] }, right is null ? null : new Div { Class = "flex shrink-0 flex-row items-center gap-2", Children = [right] }],
        };

    /// <summary>Lets a child take the room left in a <see cref="Row"/>.</summary>
    public static Node Grow(Node child) => new Div { Class = "min-w-0 flex-1", Children = [child] };

    /// <summary>A box of the given CSS width (and height) in px.</summary>
    public static Node Sized(double? width, Node child, double? height = null)
        => new Div { Class = "min-w-0 max-w-full shrink-0", Style = $"{(width is { } w ? $"width:{KitStyle.Px(w)};" : "")}{(height is { } h ? $"height:{KitStyle.Px(h)}" : "")}", Children = [child] };

    /// <summary>Padding around a node (px).</summary>
    public static Node Pad(Node? child, double x = 16, double y = 12) => new Div { Class = "min-w-0", Style = $"padding:{KitStyle.Px(y)} {KitStyle.Px(x)}", Children = [child] };

    /// <summary>The web's <c>.card</c>: surface fill, hairline edge, panel radius, whisper shadow.</summary>
    public static Node Card(Node? child, double padding = 0, string? cls = null)
        => new Div { Class = Join(CardClass, cls), Style = padding > 0 ? $"padding:{KitStyle.Px(padding)}" : null, Children = [child] };

    /// <summary>The class list of a <see cref="Card"/>, for an element that is one itself.</summary>
    public const string CardClass = "hairline min-w-0 overflow-hidden rounded-panel border-[0.5px] border-border bg-surface shadow-card";

    /// <summary>A line across its container.</summary>
    public static Node Divider(string? cls = null) => new Div { Class = Join("h-px w-full shrink-0 bg-border", cls) };

    /// <summary>Rows with a line between neighbours (web <c>divide-y</c>).</summary>
    public static Node Divided(IEnumerable<Node?> rows)
    {
        var box = new Div { Class = "flex min-w-0 flex-col" };
        foreach (var row in rows)
        {
            if (row is null) continue;
            if (box.Children.Count > 0) box.Children.Add(Divider());
            box.Children.Add(row);
        }
        return box;
    }

    /// <summary>A pressable area that holds other controls, which keep their clicks.</summary>
    public static Node Pressable(Node child, Action onClick, string? cls = null, string? name = null)
        => new Div
        {
            Class = Join("cursor-pointer outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", cls),
            TabIndex = 0,
            Role = Role.Button,
            AriaLabel = name,
            OnClick = e => { if (!FromInnerControl(e.Target, e.CurrentTarget)) onClick(); },
            OnKeyDown = e =>
            {
                if (e.Key is not ("Enter" or " ") || !ReferenceEquals(e.Target, e.CurrentTarget)) return;
                e.PreventDefault();
                onClick();
            },
            Children = [child],
        };

    /// <summary>Monospace text in a muted box, selectable (commands, bodies, JSON).</summary>
    public static Node CodeBox(string text, double size = 12, double? maxHeight = null, bool wrap = true, string? cls = null)
        => new Div
        {
            Class = Join("min-w-0 overflow-auto rounded-control bg-surface-muted px-3 py-2", cls),
            Style = maxHeight is { } h ? $"max-height:{KitStyle.Px(h)}" : null,
            Children = [new SelectableTextBlock(text) { Class = Join("select-text", wrap ? "whitespace-pre-wrap break-all" : "whitespace-pre", "font-mono text-foreground", KitStyle.SizeClass(size)) }],
        };

    // ---- forms and messages

    /// <summary>A form field: caption, control, hint and error (web <c>Field</c>).</summary>
    public static Node Field(string label, Node editor, string? hint = null, string? error = null, Node? action = null)
        => new Div
        {
            Class = "flex min-w-0 flex-col gap-1.5",
            Children =
            [
                action is null ? Text(label, 12, Ink.Foreground, Weight.Medium) : Split(Text(label, 12, Ink.Foreground, Weight.Medium), action),
                editor,
                string.IsNullOrEmpty(hint) ? null : Text(hint, 12, Ink.Secondary, wrap: true),
                string.IsNullOrEmpty(error) ? null : Text(error, 12, Ink.Danger, wrap: true),
            ],
        };

    /// <summary>A banner: tone, title, body, and actions under them.</summary>
    public static Node Alert(AlertTone tone, string? title, string? body = null, Node? content = null, Action? dismissed = null, string? cls = null)
        => new Alert
        {
            Tone = tone,
            Title = title,
            Icon = Lucide.Document(tone switch
            {
                AlertTone.Success => LucideIconKind.CircleCheck,
                AlertTone.Warning => LucideIconKind.TriangleAlert,
                AlertTone.Danger => LucideIconKind.CircleAlert,
                AlertTone.Neutral or AlertTone.Info => LucideIconKind.Info,
                _ => throw new ArgumentOutOfRangeException(nameof(tone)),
            }),
            Dismissible = dismissed is not null,
            OnDismiss = dismissed,
            Class = Join("px-4 py-3 text-[13px]", cls),
            Children = body is null && content is null ? null : [Stack(8, body is null ? null : Text(body, 12, Ink.Secondary, wrap: true), content)],
        };

    /// <summary>A button (or any node) copying <paramref name="text"/>: shows a check for a moment.</summary>
    public static Node CopyButton(string text, string? label = null, ButtonVariant variant = ButtonVariant.Ghost, string? tip = null, Action<bool>? copied = null)
        => new CopyButton { Value = text, Label = label, Variant = variant, Tip = tip, Copied = copied };

    /// <summary>Class lists joined, empty ones left out.</summary>
    public static string Join(params ReadOnlySpan<string?> classes)
    {
        var text = new System.Text.StringBuilder();
        foreach (var c in classes)
        {
            if (string.IsNullOrEmpty(c)) continue;
            if (text.Length > 0) text.Append(' ');
            text.Append(c);
        }
        return text.ToString();
    }

    internal static AttributeDictionary? Named(string? name) => name is null ? null : new AttributeDictionary { ["aria-label"] = name };

    private static string SquareClass(ControlSize size) => size switch
    {
        ControlSize.Small => "size-7 px-0",
        ControlSize.Medium => "size-8 px-0",
        ControlSize.Large => "size-9 px-0",
        _ => throw new ArgumentOutOfRangeException(nameof(size)),
    };

    /// <summary>Whether a press inside <paramref name="row"/> landed on a control of its own (a button, switch, input or link).</summary>
    internal static bool FromInnerControl(Element? target, Element? row)
    {
        for (var e = target; e is not null && !ReferenceEquals(e, row); e = e.Parent)
            if (e.Tag is "button" or "input" or "textarea" or "a" or "select") return true;
        return false;
    }
}
