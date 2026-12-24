namespace Astra.Desktop.Components.Kit;

/// <summary>The web's status tones (<c>Tone</c> in controls.tsx): badges and dots.</summary>
public enum Tone
{
    /// <summary>Muted, no meaning.</summary>
    Neutral,

    /// <summary>The accent color (web "accent": a badge in <c>info</c>).</summary>
    Accent,

    /// <summary>Success / healthy.</summary>
    Green,

    /// <summary>Warning / degraded.</summary>
    Orange,

    /// <summary>Danger / failed.</summary>
    Red,
}

/// <summary>Text colors by meaning (web <c>--text*</c> and the status colors).</summary>
public enum Ink
{
    /// <summary>Body text.</summary>
    Foreground,

    /// <summary>Second lines, labels.</summary>
    Secondary,

    /// <summary>Notes, captions, disabled.</summary>
    Muted,

    /// <summary>Links and the active state.</summary>
    Accent,

    /// <summary>Success.</summary>
    Success,

    /// <summary>Warning.</summary>
    Warning,

    /// <summary>Danger.</summary>
    Danger,

    /// <summary>Whatever the container has.</summary>
    Inherit,
}

/// <summary>Font weights the web uses.</summary>
public enum Weight
{
    /// <summary>400.</summary>
    Normal,

    /// <summary>500.</summary>
    Medium,

    /// <summary>600.</summary>
    SemiBold,

    /// <summary>700.</summary>
    Bold,
}

/// <summary>Class names of the tones, inks and weights (literals, so the Tailwind build sees them).</summary>
public static class KitStyle
{
    /// <summary>The text color class.</summary>
    public static string Class(this Ink ink) => ink switch
    {
        Ink.Foreground => "text-foreground",
        Ink.Secondary => "text-secondary",
        Ink.Muted => "text-muted",
        Ink.Accent => "text-accent",
        Ink.Success => "text-success",
        Ink.Warning => "text-warning",
        Ink.Danger => "text-danger",
        Ink.Inherit => "",
        _ => throw new ArgumentOutOfRangeException(nameof(ink)),
    };

    /// <summary>The font weight class.</summary>
    public static string Class(this Weight weight) => weight switch
    {
        Weight.Normal => "font-normal",
        Weight.Medium => "font-medium",
        Weight.SemiBold => "font-semibold",
        Weight.Bold => "font-bold",
        _ => throw new ArgumentOutOfRangeException(nameof(weight)),
    };

    /// <summary>The font size class for the sizes the app draws (11–26 px); another size is an inline style (<see cref="SizeStyle"/>).</summary>
    public static string SizeClass(double size) => size switch
    {
        10 => "text-[10px]",
        10.5 => "text-[10.5px]",
        11 => "text-[11px]",
        12 => "text-[12px]",
        13 => "text-[13px]",
        14 => "text-[14px]",
        15 => "text-[15px]",
        16 => "text-[16px]",
        18 => "text-[18px]",
        20 => "text-[20px]",
        22 => "text-[22px]",
        26 => "text-[26px]",
        _ => "",
    };

    /// <summary>The inline font size of a size without a class; null when it has one.</summary>
    public static string? SizeStyle(double size) => SizeClass(size).Length > 0 ? null : $"font-size:{Px(size)}";

    /// <summary>A CSS length in px, culture-invariant.</summary>
    public static string Px(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "px";

    /// <summary>The solid color class of a tone.</summary>
    public static string FillClass(this Tone tone) => tone switch
    {
        Tone.Neutral => "bg-muted",
        Tone.Accent => "bg-accent",
        Tone.Green => "bg-success",
        Tone.Orange => "bg-warning",
        Tone.Red => "bg-danger",
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };

    /// <summary>The Arc badge of a tone (web: neutral, accent → info, green → success, orange → warning, red → danger).</summary>
    public static BadgeVariant BadgeVariant(this Tone tone) => tone switch
    {
        Tone.Neutral => AwA.Arc.BadgeVariant.Default,
        Tone.Accent => AwA.Arc.BadgeVariant.Secondary,
        Tone.Green => AwA.Arc.BadgeVariant.Success,
        Tone.Orange => AwA.Arc.BadgeVariant.Warning,
        Tone.Red => AwA.Arc.BadgeVariant.Danger,
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };

    /// <summary>
    /// True when <paramref name="text"/> has a Han, kana or hangul character, where a line may break between any two: such copy fills its line
    /// (Latin headlines and empty states are balanced instead, web <c>text-wrap: balance</c>).
    /// </summary>
    public static bool HasCjk(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var c in text)
        {
            if (c is >= '\u3040' and <= '\u30FF' // kana
                or >= '\u3400' and <= '\u4DBF' // CJK extension A
                or >= '\u4E00' and <= '\u9FFF' // CJK unified
                or >= '\uAC00' and <= '\uD7AF' // hangul
                or >= '\uF900' and <= '\uFAFF' // compatibility ideographs
                or >= '\u3000' and <= '\u303F' // CJK punctuation
                or >= '\uFF00' and <= '\uFFEF') // full-width forms
                return true;
        }
        return false;
    }
}
