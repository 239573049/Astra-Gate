using AwAUI;
using AwAUI.Platform;

namespace Astra.Desktop.Platform.Tray;

/// <summary>
/// A frameless window with nothing but a card in it: transparent around the card, always on top, out of the taskbar, as large as its content and kept in
/// its place as the content grows. The notice and update cards never take focus; a message box does.
/// </summary>
internal static class CardWindow
{
    /// <summary>Makes the window and shows it.</summary>
    /// <param name="content">The card, with its own margin around it (room for the shadow).</param>
    /// <param name="width">The window's width, or null to follow the content.</param>
    /// <param name="activate">Whether it takes focus.</param>
    /// <param name="place">Where its top-left corner goes, from the primary screen's working area and the window's size.</param>
    public static Window Show(Node content, double? width, bool activate, Func<Rect, Size, Point> place)
    {
        var window = new Window(new WindowOptions
        {
            Title = "Astra",
            Size = new Size((float)(width ?? 400), 120),
            SizeToContent = width is null ? SizeToContent.WidthAndHeight : SizeToContent.Height,
            Resizable = false,
            ShowInTaskbar = false,
            ShowActivated = activate,
            Topmost = true,
            Decorations = WindowDecorations.None,
            TransparentBackground = true,
        })
        { Content = content };
        var platform = AwAUI.UI.Application.Current?.Platform;
        var placed = default(Size);
        void Place(Size size)
        {
            placed = size;
            if ((window.Screens ?? platform?.Screens)?.Primary is { } screen) window.Position = place(screen.WorkingArea, size);
        }
        Place(window.Options.Size);
        window.Show();
        if (window.Host is { } host)
            host.FrameCompleted += _ =>
            {
                if (!window.IsClosed && window.ClientSize != placed) Place(window.ClientSize);
            };
        return window;
    }

    /// <summary>The bottom-right corner of the working area.</summary>
    public static Point BottomRight(Rect area, Size size, double margin = 0) => new((float)(area.Right - size.Width - margin), (float)(area.Bottom - size.Height - margin));
}
