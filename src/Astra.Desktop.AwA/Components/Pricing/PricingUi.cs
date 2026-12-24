using System.Globalization;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Pricing;

/// <summary>What the pricing and model views share beyond the kit: 32px form controls, decimal and price boxes, weekday chips.</summary>
public static class PricingUi
{
    /// <summary>A number box (<see cref="NumberBox"/>) of the web's form height.</summary>
    public static Node Number(
        decimal? value, Action<decimal?>? changed, double? width = null, string? name = null, bool integer = false, decimal? minimum = null, bool readOnly = false, string? placeholder = null)
        => new NumberBox { Value = value, Changed = changed, Width = width, Name = name, Integer = integer, Minimum = minimum, ReadOnly = readOnly, Placeholder = placeholder };

    /// <summary>A unit-price box: <paramref name="usd"/> and what is reported are USD, what is shown and typed is the display currency.</summary>
    public static Node Price(decimal? usd, Action<decimal?>? changed, double? width = null, string? name = null, decimal? minimum = null, bool readOnly = false)
        => new NumberBox { IsPrice = true, Value = usd, Changed = changed, Width = width, Name = name, Minimum = minimum, ReadOnly = readOnly };

    /// <summary>A text box of the web's form height.</summary>
    public static Node TextBox(
        string? text, Action<string> changed, double? width = null, bool mono = false, string? name = null, string? placeholder = null, bool readOnly = false, bool invalid = false,
        bool enabled = true, bool autoFocus = false)
        => Ui.TextBox(text, changed, width, name, placeholder, mono, enabled, invalid: invalid, size: ControlSize.Medium, autoFocus: autoFocus, readOnly: readOnly);

    /// <summary>A select of the web's form height.</summary>
    public static Node Choice(IEnumerable<(string Value, string Label)> options, string? value, Action<string> changed, double? width = null, string? name = null, bool enabled = true)
        => Ui.Choice(options, value, changed, width, name, enabled: enabled, size: ControlSize.Medium);

    /// <summary>A bordered box around one rule (web <c>rounded-[var(--radius-panel)] border p-3</c>).</summary>
    public static Node Panel(Node child, double x = 12, double y = 12)
        => new Div { Class = "min-w-0 rounded-panel border border-border", Style = $"padding:{KitStyle.Px(y)} {KitStyle.Px(x)}", Children = [child] };

    /// <summary>Two equal columns (web <c>grid-cols-2 gap-4</c>).</summary>
    public static Node TwoColumns(params Node?[] cells) => new Div { Class = "grid min-w-0 grid-cols-2 items-start gap-4", Children = [.. cells] };

    /// <summary>Three equal columns (web <c>grid-cols-3 gap-4</c>).</summary>
    public static Node ThreeColumns(params Node?[] cells) => new Div { Class = "grid min-w-0 grid-cols-3 items-start gap-4", Children = [.. cells] };

    /// <summary>The grid of token-type cells: as many 200px columns as fit.</summary>
    public static Node TypeGrid(IEnumerable<Node?> cells) => new Div { Class = "grid min-w-0 grid-cols-[repeat(auto-fill,minmax(200px,1fr))] gap-x-5 gap-y-2", Children = [.. cells] };

    /// <summary>A token type in mono at the left, its box at the right.</summary>
    public static Node TypeCell(string type, Node box, bool mono = true) => new Div
    {
        Key = type,
        Class = "flex min-w-0 flex-row items-center justify-between gap-2",
        Children = [Ui.Text(type, mono ? 11 : 12, Ink.Secondary, mono: mono), box],
    };

    /// <summary>The seven weekday chips over ISO weekdays (1 = Monday); <paramref name="changed"/> gets the chosen days in order.</summary>
    public static Node Days(IReadOnlyList<string> names, IEnumerable<int> selected, Action<IReadOnlyList<int>> changed, bool enabled = true) => new Div
    {
        Role = Role.Group,
        AriaLabel = Loc.T("pricing.days"),
        Children =
        [
            new ChipGroup
            {
                Multiple = true,
                Options = [.. names.Select((n, i) => new ChipOption((i + 1).ToString(CultureInfo.InvariantCulture), n, IsEnabled: enabled))],
                Values = [.. selected.Select(d => d.ToString(CultureInfo.InvariantCulture))],
                ValuesChanged = days => changed([.. days.Select(d => int.Parse(d, CultureInfo.InvariantCulture)).Order()]),
            },
        ],
    };
}
