using System.Globalization;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using AwAUI.UI;

namespace Astra.Desktop.Components.Kit;

/// <summary>
/// A text box that owns what is typed (see <see cref="Ui.TextBox"/>): the page hears every change, need not rebuild for it, and replaces the text by
/// handing over a different <see cref="Value"/>.
/// </summary>
public sealed partial class TextInput : Component
{
    private readonly State<string> _text = new("");
    private readonly State<bool> _revealed = new(false);
    private readonly Ref<Element> _element = new();
    private string? _given;

    /// <summary>The page's value.</summary>
    public string Value { get; set; } = "";

    /// <summary>Raised with the text on every change by the user.</summary>
    public Action<string>? Changed { get; set; }

    /// <summary>Enter was pressed (single line).</summary>
    public Action? Submit { get; set; }

    /// <summary>Width in px; null fills the container.</summary>
    public double? Width { get; set; }

    /// <summary>Height in px of a multi-line box, instead of <see cref="Rows"/>.</summary>
    public double? Height { get; set; }

    /// <summary>Accessible name.</summary>
    public string? Name { get; set; }

    /// <summary>Shown while empty.</summary>
    public string? Placeholder { get; set; }

    /// <summary>Monospace text.</summary>
    public bool Mono { get; set; }

    /// <summary>Whether it can be edited.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Selectable but not editable.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Marks the value as wrong.</summary>
    public bool Invalid { get; set; }

    /// <summary>Password dots, with an eye at the end that shows the text (instead of <see cref="Trailing"/>).</summary>
    public bool Masked { get; set; }

    /// <summary>More than zero: a multi-line box of that many lines.</summary>
    public int Rows { get; set; }

    /// <summary>Control height.</summary>
    public ControlSize Size { get; set; } = ControlSize.Small;

    /// <summary>An icon inside the box, before the text.</summary>
    public LucideIconKind? LeadingIcon { get; set; }

    /// <summary>A node inside the box, after the text.</summary>
    public Node? Trailing { get; set; }

    /// <summary>Takes the focus when it appears.</summary>
    public bool AutoFocus { get; set; }

    /// <inheritdoc />
    protected override void OnMount()
    {
        if (AutoFocus) Root?.RequestAfterLayout(() => _element.Current?.Focus());
    }

    // Arc's own password field names its eye in English only, takes no ref and has no submit.
    private Node Eye()
        => Ui.IconButton(
            _revealed.Value ? LucideIconKind.EyeOff : LucideIconKind.Eye, Loc.T(_revealed.Value ? "common.hideSecret" : "common.showSecret"),
            () => _revealed.Value = !_revealed.Peek(), Enabled, cls: "-mr-2 text-muted");

    // The prop follows the text, so a page that puts the earlier value back (clearing a draft) is seen as a change.
    private static void Follow(TextInput box, string text) => box.Value = text;

    /// <inheritdoc />
    protected override Node Build()
    {
        // A different value from the page wins over the text; the same one again (a rebuild for another reason) does not undo typing.
        if (!string.Equals(_given, Value, StringComparison.Ordinal))
        {
            _given = Value;
            var given = Value;
            if (!string.Equals(_text.Peek(), given, StringComparison.Ordinal)) Reactive.Untrack(() => _text.Value = given);
        }
        void OnText(string text)
        {
            _text.Value = text;
            _given = text;
            Follow(this, text);
            Changed?.Invoke(text);
        }
        var style = $"{(Width is { } w ? $"width:{KitStyle.Px(w)};" : "")}{(Height is { } h ? $"height:{KitStyle.Px(h)};" : "")}";
        var rest = Ui.Named(Name) ?? [];
        Node box = Rows > 0
            // Arc makes the rows a least height (22 px each and 20 px of padding): with a given height, as many as fit, and the box grows into the rest.
            ? new Textarea
            {
                Value = _text.Value, ValueChanged = OnText, Rows = Height is { } room ? Math.Max(1, (int)((room - 20) / 22)) : Rows, Placeholder = Placeholder, Disabled = !Enabled, ReadOnly = ReadOnly, Invalid = Invalid, Ref = _element,
                Class = Ui.Join("text-[13px]", Mono ? "font-mono text-[12px]" : null, Height is null ? null : "flex-1"), Rest = rest,
            }
            : new ArcInput
            {
                Value = _text.Value, ValueChanged = OnText, Placeholder = Placeholder, Disabled = !Enabled, ReadOnly = ReadOnly, Invalid = Invalid, Size = Size,
                InputType = Masked && !_revealed.Value ? "password" : "text", Ref = _element, Leading = LeadingIcon is { } icon ? Ui.Icon(icon, 14, Ink.Muted) : null,
                Trailing = Masked ? Eye() : Trailing,
                OnSubmit = Submit is null ? null : _ => Submit?.Invoke(), Class = Mono ? "font-mono text-[12px]" : null, Rest = rest,
            };
        return new Div { Class = Ui.Join(Width is null ? "w-full min-w-0" : "min-w-0 max-w-full shrink-0", Rows > 0 && Height is not null ? "flex shrink-0 flex-col" : null), Style = style, Children = [box] };
    }
}

/// <summary>A box for an optional number (see <see cref="Ui.Number"/>).</summary>
public sealed partial class NumberInput : Component
{
    private string? _text;
    private decimal? _reported;

    /// <summary>The page's value.</summary>
    public decimal? Value { get; set; }

    /// <summary>Raised with the parsed number, or null while the box is empty or not a number.</summary>
    public Action<decimal?>? Changed { get; set; }

    /// <summary>Width in px; null fills the container.</summary>
    public double? Width { get; set; }

    /// <summary>Accessible name.</summary>
    public string? Name { get; set; }

    /// <summary>Whole numbers only.</summary>
    public bool Integer { get; set; }

    /// <summary>Smallest value accepted.</summary>
    public decimal? Min { get; set; }

    /// <summary>Largest value accepted.</summary>
    public decimal? Max { get; set; }

    /// <summary>Shown while empty.</summary>
    public string? Placeholder { get; set; }

    /// <summary>Unit after the number.</summary>
    public string? Unit { get; set; }

    /// <summary>Whether it can be edited.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Control height.</summary>
    public ControlSize Size { get; set; } = ControlSize.Small;

    /// <inheritdoc />
    protected override Node Build()
    {
        if (_text is null || Value != _reported)
        {
            _text = Value?.ToString("0.############", CultureInfo.InvariantCulture) ?? "";
            _reported = Value;
        }
        var parsed = Parse(_text);
        return new TextInput
        {
            Value = _text,
            Width = Width,
            Name = Name,
            Placeholder = Placeholder,
            Enabled = Enabled,
            Size = Size,
            Invalid = _text.Trim().Length > 0 && parsed is null,
            Trailing = Unit is null ? null : Ui.Text(Unit, 11, Ink.Muted),
            Changed = text =>
            {
                _text = text;
                _reported = Parse(text);
                Follow(this, _reported);
                Changed?.Invoke(_reported);
                Invalidate();
            },
        };
    }

    // As in TextInput.
    private static void Follow(NumberInput box, decimal? value) => box.Value = value;

    private decimal? Parse(string text)
        => decimal.TryParse(text.Trim(), Integer ? NumberStyles.AllowLeadingSign : NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && (Min is not { } min || n >= min) && (Max is not { } max || n <= max)
            ? n
            : null;
}

/// <summary>A number field saved once it has settled (see <see cref="Ui.DeferredNumber"/>). A new value from the server replaces the shown one.</summary>
public sealed partial class DeferredNumber : Component
{
    private readonly Ref<Element> _box = new();
    private decimal _shown, _start;
    private decimal? _saved;
    private int _reverts;
    private IDisposable? _timer;

    /// <summary>How long the value must rest before it is saved.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(600);

    /// <summary>Accessible name.</summary>
    public string? Name { get; set; }

    /// <summary>The saved value.</summary>
    public decimal Value { get; set; }

    /// <summary>Saves a settled value.</summary>
    public Action<decimal>? Commit { get; set; }

    /// <summary>Unit after the number.</summary>
    public string? Unit { get; set; }

    /// <summary>Width in pixels (the unit takes its share, so a long one needs more).</summary>
    public double Width { get; set; } = 144;

    /// <summary>Stepper step.</summary>
    public decimal Step { get; set; } = 1;

    /// <summary>Smallest value.</summary>
    public decimal? Min { get; set; }

    /// <summary>Largest value.</summary>
    public decimal? Max { get; set; }

    /// <summary>Whether it can be edited.</summary>
    public bool Enabled { get; set; } = true;

    /// <inheritdoc />
    protected override void OnUnmount() => _timer?.Dispose();

    private decimal Origin => Min ?? 0;

    private decimal Snap(decimal value) => Origin + (Math.Floor(((value - Origin) / Step) + 0.5m) * Step);

    private void Accept(decimal value)
    {
        if (value != _shown)
        {
            _shown = value;
            _timer?.Dispose();
            if (_shown != _saved) _timer = UiThread.After(Delay, () => { if (_shown != _saved) Commit?.Invoke(_shown); });
        }
        Invalidate();
    }

    private void Changed(decimal value)
    {
        if (Snap(value) == value)
        {
            Accept(value);
            return;
        }
        // Off the step grid: a typed number waits for Settle; a step from an off-grid value goes to the grid line in its direction.
        var steps = (value - _shown) / Step;
        if (Math.Abs(steps) is not (1 or 10)) return;
        var index = (_shown - Origin) / Step;
        Accept(Origin + (((steps > 0 ? Math.Floor(index) : Math.Ceiling(index)) + steps) * Step));
    }

    // What the box says; the field drops a draft at its next build, so on Enter and on leaving this is still what was typed.
    private decimal? Text()
        => decimal.TryParse((Input(_box.Current) as InputElement)?.Value?.Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var n) ? n : null;

    // Enter, or the box was left: what is typed goes onto the step grid.
    private void Settle()
    {
        if (Text() is { } typed && typed != _shown) Accept(Math.Clamp(Snap(typed), Min ?? decimal.MinValue, Max ?? decimal.MaxValue));
    }

    private void OnKey(KeyEvent e)
    {
        if (e.Target is not InputElement) return;
        switch (e.Key)
        {
            case "Enter":
                Settle();
                _start = _shown;
                break;
            case "ArrowUp" or "ArrowDown" or "PageUp" or "PageDown":
                // Shift makes a large step: the field itself has taken one of the ten already.
                if (e.Modifiers.HasFlag(AwAUI.Platform.KeyModifiers.Shift) && e.Key.StartsWith("Arrow", StringComparison.Ordinal)) StepBy(e.Key == "ArrowUp" ? 9 : -9);
                _start = _shown;
                break;
            case "Escape" when Text() != _start:
                e.PreventDefault();
                e.StopPropagation();
                Revert();
                break;
        }
    }

    private void StepBy(int steps) => Accept(Math.Clamp(Snap(_shown + (steps * Step)), Min ?? decimal.MinValue, Max ?? decimal.MaxValue));

    // The wheel steps the number only while the box has the focus; otherwise it scrolls the page.
    private void OnWheel(AwAUI.UI.WheelEvent e)
    {
        if (!Enabled || e.DeltaY == 0 || Input(_box.Current) is not { IsFocused: true }) return;
        e.PreventDefault();
        StepBy(e.DeltaY < 0 ? 1 : -1);
        _start = _shown;
    }

    // Escape: the number from before the edit. The field keeps its draft to itself, so it is made anew and focused again.
    private void Revert()
    {
        _reverts++;
        Accept(_start);
        Root?.RequestAfterLayout(() => Input(_box.Current)?.Focus());
    }

    private static Element? Input(Element? within)
        => within is null or InputElement ? within : within.Children.Select(Input).FirstOrDefault(e => e is not null);

    /// <inheritdoc />
    protected override Node Build()
    {
        if (_saved != Value)
        {
            _saved = _shown = Value;
            _timer?.Dispose();
        }
        return new Div
        {
            Ref = _box,
            Class = "shrink-0", Style = $"width:{KitStyle.Px(Width)}",
            OnFocusIn = _ => _start = _shown,
            OnFocusOut = _ => Settle(),
            OnKeyDown = OnKey,
            OnWheel = OnWheel,
            Children =
            [
                new NumberField
                {
                    Key = _reverts.ToString(CultureInfo.InvariantCulture),
                    Value = (double)_shown, Min = (double?)Min, Max = (double?)Max, Step = (double)Step, Precision = 0, Unit = Unit?.Trim(), Size = ControlSize.Small, Disabled = !Enabled,
                    AllowNegative = Min is null or < 0, Rest = Ui.Named(Name),
                    // Through its text: a cast gives the exact binary value (0.6 → 0.59999…).
                    ValueChanged = v => Changed(decimal.Parse(v.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture)),
                },
            ],
        };
    }
}

/// <summary>A button that is busy while its work runs (see <see cref="Ui.AsyncButton"/>).</summary>
public sealed partial class AsyncButton : Component
{
    private bool _busy;

    /// <summary>The label.</summary>
    public string? Text { get; set; }

    /// <summary>What a press does.</summary>
    public Func<Task>? Work { get; set; }

    /// <summary>Look.</summary>
    public ButtonVariant Variant { get; set; } = ButtonVariant.Secondary;

    /// <summary>Icon before the label.</summary>
    public LucideIconKind? Icon { get; set; }

    /// <summary>Whether it can be pressed.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Tooltip.</summary>
    public string? Tip { get; set; }

    /// <summary>Height.</summary>
    public ControlSize Size { get; set; } = ControlSize.Small;

    /// <summary>More classes.</summary>
    public string? Class { get; set; }

    /// <inheritdoc />
    protected override Node Build() => Ui.Button(Text, Run, Variant, Icon, _busy, Enabled, Tip, Size, Class);

    private async void Run()
    {
        if (_busy || Work is null) return;
        _busy = true;
        Invalidate();
        try { await Work(); }
        finally
        {
            _busy = false;
            Invalidate();
        }
    }
}

/// <summary>Copies a text and shows a check for a moment (see <see cref="Ui.CopyButton"/>).</summary>
public sealed partial class CopyButton : Component
{
    private bool _done;
    private IDisposable? _timer;

    /// <summary>The text copied.</summary>
    public string Value { get; set; } = "";

    /// <summary>The label; null shows the icon alone.</summary>
    public string? Label { get; set; }

    /// <summary>Tooltip (default: "Copy").</summary>
    public string? Tip { get; set; }

    /// <summary>Look.</summary>
    public ButtonVariant Variant { get; set; } = ButtonVariant.Ghost;

    /// <summary>Told whether the clipboard took the text.</summary>
    public Action<bool>? Copied { get; set; }

    /// <inheritdoc />
    protected override void OnUnmount() => _timer?.Dispose();

    /// <inheritdoc />
    protected override Node Build()
        => Ui.Button(Label, Copy, Variant, _done ? LucideIconKind.Check : LucideIconKind.Copy, tip: Tip ?? (Label is null ? Loc.T("common.copy") : null));

    private async void Copy()
    {
        var ok = await Platform.Clipboard.SetTextAsync(Value);
        Copied?.Invoke(ok);
        if (!ok || !IsMounted) return;
        _done = true;
        Invalidate();
        _timer?.Dispose();
        _timer = UiThread.After(TimeSpan.FromSeconds(1.5), () =>
        {
            _done = false;
            Invalidate();
        });
    }
}
