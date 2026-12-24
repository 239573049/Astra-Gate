using Astra.Desktop.Core.Traces;
using Astra.Desktop.Platform;
using Astra.Desktop.Theme;
using AwAUI;

namespace Astra.Desktop.Components.Traces;

/// <summary>
/// The colors the trace views draw with: the web's CSS variables (<c>--label</c>, <c>--label-3</c>, <c>--separator</c>, <c>--accent-2</c>, <c>--green</c> …) and the
/// semantic mappings of traces/model.ts (<c>COLORS</c>, <c>PHASE_COLOR</c>) and session.tsx (<c>BAR</c>). Theme tokens where they have the same value, the web's
/// literals where they do not. <c>color-mix(in oklab, X p%, transparent)</c> is X at alpha p; <c>color-mix(in oklab, A p%, B)</c> is approximated in sRGB.
/// </summary>
public sealed record TracePalette(bool Dark, Color Accent, Color Accent2, Color Label, Color Label2, Color Label3, Color Separator, Color SurfaceSolid, Color SurfaceMuted,
    Color Green, Color Red, Color Orange, Color TextMuted, Color Fill)
{
    private static (ArcThemeState State, TracePalette Palette)? _last;

    /// <summary>The palette of the theme in effect. Read while a view is built, it also makes the view follow the theme and the accent.</summary>
    public static TracePalette Current => Of(ArcThemeManager.Current);

    /// <summary>The palette of the theme in effect, for code that paints (follows nothing).</summary>
    public static TracePalette Peek() => Of(ArcThemeManager.Peek());

    private static TracePalette Of(ArcThemeState state)
    {
        if (_last is { } last && ReferenceEquals(last.State, state)) return last.Palette;
        var dark = state.Appearance == ArcAppearance.Dark;
        // the theme lightens the chosen accent for the dark background
        var accent = ArcPalette.Resolve(state.AccentSeed ?? Color.Parse(ThemeService.DefaultAccent), dark).Accent;
        var a2 = WallpaperPalette.RotateHue(((uint)Byte(accent.R) << 16) | ((uint)Byte(accent.G) << 8) | Byte(accent.B), 70);
        var label = Token("--arc-foreground");
        var baseLabel = dark ? Color.White : Color.Black;
        var palette = new TracePalette(dark, accent, Color.FromRgb((byte)(a2 >> 16), (byte)(a2 >> 8), (byte)a2), label, Token("--arc-text-secondary"),
            WithAlpha(baseLabel, 0.3),
            WithAlpha(baseLabel, dark ? 0.1 : 0.09),
            dark ? Color.FromRgb(0x2a, 0x2a, 0x2d) : Color.White,
            WithAlpha(label, 0.06),
            // index.css --green / --red / --orange: Arc's status tokens are darker shades in this theme.
            dark ? Color.FromRgb(0x30, 0xd1, 0x58) : Color.FromRgb(0x34, 0xc7, 0x59),
            dark ? Color.FromRgb(0xff, 0x45, 0x3a) : Color.FromRgb(0xff, 0x3b, 0x30),
            dark ? Color.FromRgb(0xff, 0x9f, 0x0a) : Color.FromRgb(0xff, 0x95, 0x00),
            Token("--arc-text-muted"),
            Color.FromRgba(120, 120, 128, (byte)Math.Round((dark ? 0.28 : 0.14) * 255)));
        _last = (state, palette);
        return palette;

        Color Token(string name) => Color.Parse(ThemeTokens.Value(name, dark));
    }

    /// <summary>The user's prompt going out on the topology and its chip in the activity feed (flow.css <c>.trace-cap.out</c>: <c>#64d2ff</c>, both themes).</summary>
    public static readonly Color Cyan = Color.FromRgb(0x64, 0xd2, 0xff);

    /// <summary>Text on the bright cyan / green capsules and chips (<c>#0b0b0d</c>).</summary>
    public static readonly Color Ink = Color.FromRgb(0x0b, 0x0b, 0x0d);

    /// <summary><paramref name="c"/> with its alpha multiplied by <paramref name="alpha"/>.</summary>
    public static Color WithAlpha(Color c, double alpha) => c.WithAlpha((float)(c.A * Math.Clamp(alpha, 0, 1)));

    /// <summary><c>color-mix(a p%, b)</c> (premultiplied blend in sRGB).</summary>
    public static Color Mix(Color a, double p, Color b)
    {
        var aa = a.A * p;
        var ba = b.A * (1 - p);
        var alpha = aa + ba;
        if (alpha <= 0) return Color.Transparent;
        float Channel(float x, float y) => (float)((x * aa + y * ba) / alpha);
        return new Color(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B), (float)alpha);
    }

    /// <summary>A color as CSS <c>#rrggbbaa</c>.</summary>
    public static string Css(Color c) => $"#{Byte(c.R):x2}{Byte(c.G):x2}{Byte(c.B):x2}{Byte(c.A):x2}";

    private static byte Byte(float channel) => (byte)Math.Round(Math.Clamp(channel, 0, 1) * 255);

    /// <summary>The stroke of an edge (model.ts <c>COLORS</c>).</summary>
    public Color Edge(EdgeTone tone) => tone switch
    {
        EdgeTone.Flow => WithAlpha(Accent, 0.55),
        EdgeTone.Request => Label3,
        EdgeTone.Response => WithAlpha(Accent, 0.7),
        EdgeTone.Warn => WithAlpha(Orange, 0.8),
        EdgeTone.Error => Red,
        EdgeTone.Ok => Green,
        _ => Accent2,
    };

    /// <summary>A model phase (<c>PHASE_COLOR</c>).</summary>
    public Color Phase(PhaseKind kind) => kind switch
    {
        PhaseKind.Wait => WithAlpha(Label3, 0.7),
        PhaseKind.Think => Accent2,
        PhaseKind.Write => Accent,
        _ => Green,
    };

    /// <summary>A time-bar part.</summary>
    public Color Swatch(TraceSwatch swatch) => swatch switch
    {
        TraceSwatch.Accent => Accent,
        TraceSwatch.Accent2 => Accent2,
        TraceSwatch.Muted => Label3,
        TraceSwatch.Orange => Orange,
        TraceSwatch.Red => Red,
        TraceSwatch.AccentSoft45 => WithAlpha(Accent, 0.45),
        TraceSwatch.AccentSoft35 => WithAlpha(Accent, 0.35),
        TraceSwatch.PhaseWait => Phase(PhaseKind.Wait),
        TraceSwatch.PhaseThink => Phase(PhaseKind.Think),
        TraceSwatch.PhaseWrite => Phase(PhaseKind.Write),
        _ => Phase(PhaseKind.Tool),
    };

    /// <summary>A timeline bar (session.tsx <c>BAR</c>); the failed attempt's stripes are the timeline's own.</summary>
    public Color Bar(TimelineRowKind kind) => kind switch
    {
        TimelineRowKind.Turn => Fill,
        TimelineRowKind.Llm => Accent,
        TimelineRowKind.Sub => Accent2,
        TimelineRowKind.Tool => Label3,
        TimelineRowKind.AttemptOk => WithAlpha(Accent, 0.7),
        TimelineRowKind.AttemptFail => Red,
        _ => Accent,
    };

    /// <summary>Glass toolbar fill (web <c>.glass</c>: <c>--glass-tint</c> at <c>--glass-alpha</c>).</summary>
    public Color Glass => Dark ? new Color(0x3a / 255f, 0x3a / 255f, 0x3e / 255f, 0.52f) : new Color(1, 1, 1, 0.55f);

    /// <summary>Glass edge (<c>--glass-edge</c>).</summary>
    public Color GlassEdge => new(1, 1, 1, Dark ? 0.14f : 0.65f);
}
