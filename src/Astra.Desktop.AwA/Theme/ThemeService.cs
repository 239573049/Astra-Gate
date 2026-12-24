using AwAUI.Platform;

namespace Astra.Desktop.Theme;

/// <summary>One of the web's manual accent colors (<c>ACCENT_PRESETS</c> in web/src/shell/appearance.tsx: the macOS set).</summary>
public sealed record AccentPreset(string Id, string Hex);

/// <summary>
/// Light / dark / follow-system plus the accent, on Arc's theme (<see cref="ThemeTokens"/>). The choice is read from <see cref="DesktopPrefs"/> and applied
/// before the first window exists (<see cref="ApplyInitial"/>), so it already has its final colors; the OS's own appearance and accent are read from the
/// first window (<see cref="Attach"/>) and followed from then on. The accent follows the OS ("system") unless a preset is chosen, like the web.
/// </summary>
public sealed class ThemeService
{
    /// <summary>The web's fallback when the OS reports no accent (Pure Slate cobalt).</summary>
    public const string DefaultAccent = "#2563eb";

    /// <summary>The accents a user can choose.</summary>
    public static readonly IReadOnlyList<AccentPreset> Presets =
    [
        new("blue", "#2563eb"), new("purple", "#a550a7"), new("pink", "#f74f9e"), new("red", "#ff5257"),
        new("orange", "#f7821b"), new("yellow", "#ffc600"), new("green", "#62ba46"), new("graphite", "#8c8c8c"),
    ];

    private readonly DesktopPrefs _prefs;
    private PlatformSettings? _settings;
    private IAppearancePreference? _appearance;

    /// <param name="prefs">Where the choice is kept.</param>
    public ThemeService(DesktopPrefs prefs)
    {
        _prefs = prefs;
        AccentHex = ResolveAccentHex();
    }

    /// <summary>The accent in effect (<c>#rrggbb</c>).</summary>
    public string AccentHex { get; private set; }

    /// <summary>Whether the dark palette is on.</summary>
    public bool IsDark { get; private set; }

    /// <summary>The OS accent (<c>#rrggbb</c>; the last one seen before the OS can be read), or null when the platform has none.</summary>
    public string? SystemAccentHex => Hex(_settings?.AccentColor) ?? _prefs.LastSystemAccent;

    /// <summary>Raised after the accent or the light / dark choice was applied (the window chrome follows).</summary>
    public event Action? AppearanceChanged;

    /// <summary>Light, dark or follow the system.</summary>
    public ThemeSource Source => _prefs.Theme;

    /// <summary>"system" or a <c>#rrggbb</c> preset.</summary>
    public string AccentChoice => _prefs.Accent;

    /// <summary>
    /// Before the first window: the user's choice. Follow-system starts with what <paramref name="systemDark"/> says (null = light) and is corrected by
    /// <see cref="Attach"/>.
    /// </summary>
    public void ApplyInitial(bool? systemDark = null)
    {
        IsDark = _prefs.Theme == ThemeSource.Dark || (_prefs.Theme == ThemeSource.System && systemDark == true);
        ArcTheme.Apply(t => ThemeTokens.Describe(t, IsDark, AccentHex));
    }

    /// <summary>Reads the OS appearance and accent from the first window's platform and follows their changes. Later windows change nothing.</summary>
    public void Attach(PlatformSettings? settings, IAppearancePreference? appearance)
    {
        if (_settings is null && settings is not null)
        {
            _settings = settings;
            settings.Changed += Apply;
        }
        if (_appearance is null && appearance is not null)
        {
            _appearance = appearance;
            appearance.PrefersDarkChanged += _ => Apply();
        }
        if (Hex(_settings?.AccentColor) is { } seen && seen != _prefs.LastSystemAccent)
        {
            _prefs.LastSystemAccent = seen;
            _prefs.Save();
        }
        Apply();
    }

    /// <summary>Chooses light, dark or follow-system.</summary>
    public Task SetSourceAsync(ThemeSource source)
    {
        _prefs.Theme = source;
        _prefs.Save();
        Apply();
        return Task.CompletedTask;
    }

    /// <summary>Chooses the accent: "system" or a <c>#rrggbb</c>.</summary>
    public Task SetAccentAsync(string choice)
    {
        _prefs.Accent = choice;
        _prefs.Save();
        Apply();
        return Task.CompletedTask;
    }

    /// <summary>Applies the current choice, if anything about it is different from what shows.</summary>
    public void Apply()
    {
        var dark = _prefs.Theme switch
        {
            ThemeSource.Dark => true,
            ThemeSource.Light => false,
            _ => _appearance?.PrefersDark ?? IsDark,
        };
        var accent = ResolveAccentHex();
        if (dark == IsDark && accent == AccentHex) return;
        IsDark = dark;
        AccentHex = accent;
        ArcTheme.Apply(t => ThemeTokens.Describe(t, dark, accent));
        AppearanceChanged?.Invoke();
    }

    private string ResolveAccentHex() => _prefs.Accent == DesktopPrefs.SystemAccent ? SystemAccentHex ?? DefaultAccent : _prefs.Accent;

    private static string? Hex(AwAUI.Color? color) => color is { A: > 0 } c ? $"#{Channel(c.R):x2}{Channel(c.G):x2}{Channel(c.B):x2}" : null;

    private static int Channel(float value) => (int)Math.Round(Math.Clamp(value, 0f, 1f) * 255);
}
