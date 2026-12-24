using Astra.Desktop.Core.Currency;
using Astra.Desktop.Core.Pricing;
using AwAUI.UI;

namespace Astra.Desktop.Components.Pricing;

/// <summary>
/// The web's <c>NumberInput</c>: an optional number in a right-aligned box — an empty box is null. The value is a <see cref="decimal"/> parsed by
/// <see cref="PriceNumber"/>, so <c>0.000003</c> and <c>1e-7</c> are exact, and the typed text is never rewritten (<c>1.</c> stays <c>1.</c>). Text that
/// is not a valid number marks the box and changes nothing: the page keeps the last good value.
/// </summary>
public sealed partial class NumberBox : Component
{
    private readonly State<string> _text = new("");
    private decimal? _good;
    private bool _ready;

    /// <summary>The page's value.</summary>
    public decimal? Value { get; set; }

    /// <summary>Raised with the number (null when emptied) on every valid edit.</summary>
    public Action<decimal?>? Changed { get; set; }

    /// <summary>
    /// The value is a USD unit price (web <c>PriceInput</c>): in another display currency the box shows and takes that currency, its name says which
    /// and its tooltip carries the USD value.
    /// </summary>
    public bool IsPrice { get; set; }

    /// <summary>Only whole numbers are valid (token counts, thresholds).</summary>
    public bool Integer { get; set; }

    /// <summary>Smallest valid value.</summary>
    public decimal? Minimum { get; set; }

    /// <summary>What Arrow Up / Down add; null = the arrows do nothing.</summary>
    public decimal? Step { get; set; }

    /// <summary>How low the arrows go; typing may go below (the server then says what is wrong).</summary>
    public decimal? StepFloor { get; set; }

    /// <summary>Width in px; null fills the container.</summary>
    public double? Width { get; set; }

    /// <summary>Accessible name.</summary>
    public string? Name { get; set; }

    /// <summary>Shown while empty.</summary>
    public string? Placeholder { get; set; }

    /// <summary>Shown but not editable.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Whether it can be used at all.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Marks the box whatever it holds (a missing required number).</summary>
    public bool Invalid { get; set; }

    /// <summary>Control height.</summary>
    public ControlSize Size { get; set; } = ControlSize.Medium;

    /// <inheritdoc />
    protected override Node Build()
    {
        var currency = DisplayMoney.Current;
        // A value from outside replaces the text; the one this box reported, or a rebuild for another reason, does not.
        if (!_ready || Value != _good)
        {
            _ready = true;
            _good = Value;
            if (!TryRead(_text.Peek(), out var shown) || shown != Value || shown is null)
            {
                var value = IsPrice ? PriceCurrency.ToInput(Value, currency) : Value;
                Reactive.Untrack(() => _text.Value = value is { } v ? PriceNumber.ToText(v) : "");
            }
        }
        var foreign = IsPrice && !currency.IsUsd;
        var rest = Ui.Named(foreign ? Name is null ? currency.Code : $"{Name} ({currency.Code})" : Name) ?? [];
        rest["class"] = "text-right tabular-nums";
        rest["inputmode"] = Integer ? "numeric" : "decimal";
        Node box = new Div
        {
            Class = Width is null ? "w-full min-w-0" : "min-w-0 max-w-full shrink-0",
            Style = Width is { } w ? $"width:{KitStyle.Px(w)}" : null,
            OnKeyDown = OnKey,
            Children =
            [
                new ArcInput
                {
                    Value = _text.Value, ValueChanged = OnText, Placeholder = Placeholder, Disabled = !Enabled, ReadOnly = ReadOnly, Size = Size,
                    Invalid = Invalid || !TryRead(_text.Value, out _), Rest = rest,
                },
            ],
        };
        // Always wrapped in a foreign currency: a tooltip that came and went would remount the box under the caret.
        return foreign ? new Tooltip { Content = _good is > 0 ? PriceCurrency.Equivalent(_good, currency) : null, DelayMs = 400, Class = null, Children = [box] } : box;
    }

    // The prop follows the text, so a page that puts the earlier value back is seen as a change.
    private static void Follow(NumberBox box, decimal? value) => box.Value = value;

    private bool TryRead(string text, out decimal? value)
    {
        if (!PriceNumber.TryParse(text, out value)) return false;
        if (value is not { } d) return true;
        if (Integer && d != decimal.Truncate(d) || Minimum is { } min && d < min) return false;
        if (IsPrice) value = PriceCurrency.ToUsd(d);
        return true;
    }

    private void OnText(string text)
    {
        _text.Value = text;
        if (!TryRead(text, out var value)) return;
        _good = value;
        Follow(this, value);
        Changed?.Invoke(value);
    }

    private void OnKey(KeyEvent e)
    {
        if (Step is not { } step || !Enabled || ReadOnly || e.Key is not ("ArrowUp" or "ArrowDown")) return;
        e.PreventDefault();
        if (!TryRead(_text.Peek(), out var value)) return;
        var next = (value ?? 0) + (e.Key == "ArrowUp" ? step : -step);
        if ((StepFloor ?? Minimum) is { } floor && next < floor) next = floor;
        OnText(PriceNumber.ToText(next));
    }
}
