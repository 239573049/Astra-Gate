using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Tray;

namespace Astra.Desktop.Platform.Tray;

/// <summary>
/// Pop-up menus: the bridge's <c>showContextMenu</c> (the tray panel's client switch) and, on Windows / Linux, the tray menu opened from the
/// panel's "more" button (a tray icon's own menu cannot be opened by the app there). macOS uses a native <c>NSMenu</c> at the mouse like Electron's
/// <c>Menu.popup</c>; elsewhere the window's own <see cref="PopupMenus"/>.
/// </summary>
internal static class ContextMenus
{
    /// <summary>Shows <paramref name="items"/>; resolves with the chosen id, or null when dismissed.</summary>
    public static async Task<string?> ShowAsync(IReadOnlyList<ContextMenuItem> items, UIRoot? owner)
    {
        string? picked = null;
        if (OperatingSystem.IsMacOS())
        {
            using var menu = MacMenu.Build(items, id => picked = id);
            // Runs the menu's tracking loop; the choice is known when it returns.
            menu.PopUpAtMouse();
            return picked;
        }
        if (owner is null) return null;
        await PopupMenus.Of(owner).ShowAsync([.. items.Select(item => item.Separator
            ? PopupMenuLine.Separator
            : new PopupMenuLine(item.Label ?? "", () => picked = item.Id, item.Enabled, item.Checkbox ? item.Checked : null))]);
        return picked;
    }

    /// <summary>The tray menu as a popup menu in <paramref name="owner"/> (Windows / Linux "more" button); resolves when it closed.</summary>
    public static Task ShowTrayMenuAsync(IReadOnlyList<TrayMenuItem> items, UIRoot owner, Action<TrayMenuAction> onSelect)
        => PopupMenus.Of(owner).ShowAsync(Lines(items, onSelect));

    internal static IReadOnlyList<PopupMenuLine> Lines(IReadOnlyList<TrayMenuItem> items, Action<TrayMenuAction> onSelect) => [.. items.Select(item =>
        item.Kind == TrayMenuItemKind.Separator
            ? PopupMenuLine.Separator
            : new PopupMenuLine(item.Label, item is { Submenu: null, Action: { } action } ? () => onSelect(action) : null, item.Enabled,
                item.Kind is TrayMenuItemKind.Checkbox or TrayMenuItemKind.Radio ? item.Checked : null, item.Sublabel,
                item.Submenu is { } children ? Lines(children, onSelect) : null))];
}
