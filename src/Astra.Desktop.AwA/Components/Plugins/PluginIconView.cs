using Astra.Desktop.Core.Plugins;

namespace Astra.Desktop.Components.Plugins;

/// <summary>
/// A plugin's picture (web <c>PluginIcon</c>): the one it gives (a data-URL image), a white glyph on a blue (middleware) or teal (agent) rounded
/// tile, else the brand Astra knows by its name, else its initials. The web also draws https icons as images; the desktop client does not download
/// icons (<see cref="BrandIcon"/> shows initials for them, and most of the registry's are SVG).
/// </summary>
internal static class PluginIconView
{
    /// <summary>The icon of <paramref name="size"/> px.</summary>
    public static Node Create(string name, string? icon, string kind, double size = 32) => PluginIcons.Resolve(icon, kind) switch
    {
        PluginIconKind.MiddlewareGlyph => Tile(PluginIcons.MiddlewareColor, LucideIconKind.ShieldCheck, size),
        PluginIconKind.AgentGlyph => Tile(PluginIcons.AgentColor, LucideIconKind.AppWindow, size),
        _ => BrandIcon.Provider(name, icon, size),
    };

    private static Node Tile(string color, LucideIconKind glyph, double size) => new Div
    {
        Class = "flex shrink-0 items-center justify-center text-white",
        Style = $"width:{KitStyle.Px(size)};height:{KitStyle.Px(size)};border-radius:{KitStyle.Px(PluginIcons.Radius(size))};background:{color}",
        Children = [Ui.Icon(glyph, size * 0.55)],
    };
}
