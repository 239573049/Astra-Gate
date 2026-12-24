using AwAUI.Text;

namespace Astra.Desktop.Theme;

/// <summary>The font the app brings along.</summary>
public static class AppFonts
{
    /// <summary>
    /// Registers Inter in the four weights the UI uses (Assets/Fonts, SIL Open Font License), so Latin text looks the same on every system. macOS's own
    /// SF is one variable font, and AwAUI 0.3.13 applies no optical sizing to it: small text comes out too tight. Han text comes from the system.
    /// </summary>
    public static void Register(FontCollection fonts)
    {
        foreach (var weight in new[] { "Regular", "Medium", "SemiBold", "Bold" }) fonts.Register(AppAssets.Bytes($"Inter-{weight}.ttf"));
    }
}
