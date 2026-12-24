using System.Globalization;
using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;

namespace Astra.Desktop.Components.SmartRouting;

/// <summary>Pieces the sections of the Smart routing form share.</summary>
internal static class RoutingUi
{
    /// <summary>More options than this get a searchable list (web <c>COMBOBOX_THRESHOLD</c>).</summary>
    public const int ComboboxThreshold = 12;

    /// <summary>A settings row whose detail wraps onto as many lines as it needs: what a rule does and costs is a sentence, not a caption.</summary>
    public static SettingsRow HintRow(string label, string? detail, params Node?[] trailing)
        => new() { Key = label, Label = label, DetailNode = string.IsNullOrEmpty(detail) ? null : Hint(detail), Trailing = trailing };

    /// <summary>The wrapping 11px hint of a row.</summary>
    public static Node Hint(string text) => Ui.Text(text, 11, Ink.Secondary, wrap: true, cls: "leading-[16px]");

    /// <summary>A paragraph of an alert.</summary>
    public static Node Paragraph(string text, Ink ink = Ink.Secondary) => Ui.Text(text, 11, ink, wrap: true, cls: "leading-[16px]");

    /// <summary>An alert or block inside a group card.</summary>
    public static Node Inset(Node child) => Ui.Pad(child, 12, 8);

    /// <summary>A closed-by-default collapsible section (web <c>Disclosure</c>).</summary>
    public static Node Disclosure(string title, bool open, Action<bool> toggled, Node content) => new Accordion
    {
        Value = open ? title : "",
        ValueChanged = v => toggled(v.Length > 0),
        Children = [new AccordionItem { Value = title, Title = title, Children = [content] }],
    };

    /// <summary>An optional whole number; the arrows add <paramref name="step"/> and stop at <paramref name="floor"/>.</summary>
    public static Node Integer(string name, int? value, Action<int?> changed, int step, int floor)
        => Number(name, value, v => changed(v is { } n ? (int)Math.Clamp(n, int.MinValue, int.MaxValue) : null), step, floor, integer: true);

    /// <summary>An optional number.</summary>
    public static Node Number(string name, decimal? value, Action<decimal?> changed, decimal step, decimal floor, bool integer = false)
        => new NumberBox { Name = name, Value = value, Changed = changed, Step = step, StepFloor = floor, Integer = integer, Width = 112 };

    /// <summary>The number a double was written as: .NET 11 converts a double to its exact decimal value, so 0.6 cast is 0.5999999999999999777955395075.</summary>
    public static decimal? Exact(double? value)
        => value is { } v && decimal.TryParse(v.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) ? exact : null;

    /// <summary>A select, or a searchable list when there are many options (web <c>Select</c>); a value none of them has shows the placeholder.</summary>
    public static Node Picker(string name, IReadOnlyList<Option> options, string? value, Action<string> chosen, string? placeholder = null, double? width = null)
    {
        if (options.Count <= ComboboxThreshold) return Ui.Choice(options, value, chosen, width, name, placeholder, size: ControlSize.Medium);
        return new Div
        {
            Role = Role.Group,
            AriaLabel = name,
            Class = "min-w-0 max-w-full",
            Style = width is { } w ? $"width:{KitStyle.Px(w)}" : null,
            Children =
            [
                new Combobox
                {
                    Options = [.. options.Select(o => new SelectOption(o.Value, o.Label, o.Detail))], Value = value ?? "", ValueChanged = chosen, Class = "w-full",
                    Placeholder = placeholder ?? Loc.T("common.search"), SearchPlaceholder = Loc.T("common.search"), EmptyText = Loc.T("common.noResults"),
                },
            ],
        };
    }

    /// <summary>Scrolls the page to <paramref name="element"/>. A card clips its content, which makes it a scroll container too: the first one that can scroll is the page.</summary>
    public static void Reveal(Element? element)
    {
        for (var e = element; e is not null; e = e.Parent)
        {
            if (e.GetScrollContainer() is not { MaxOffset.Y: > 0 } page) continue;
            _ = page.ScrollIntoView(element!);
            return;
        }
    }

    /// <summary>The kit's tone of a logic tone.</summary>
    public static Tone Of(PluginTone tone) => tone switch
    {
        PluginTone.Neutral => Tone.Neutral,
        PluginTone.Green => Tone.Green,
        PluginTone.Orange => Tone.Orange,
        PluginTone.Accent => Tone.Accent,
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };
}
