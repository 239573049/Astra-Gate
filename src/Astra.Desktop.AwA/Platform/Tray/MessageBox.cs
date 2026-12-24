using AwAUI.UI;

namespace Astra.Desktop.Platform.Tray;

/// <summary>The kind of a <see cref="MessageBox"/> (Electron <c>showMessageBox</c>'s <c>type</c>): only the icon differs.</summary>
public enum MessageBoxKind
{
    /// <summary>Information.</summary>
    Info,

    /// <summary>A warning.</summary>
    Warning,

    /// <summary>An error.</summary>
    Error,
}

/// <summary>
/// A small message box of its own window (Electron's <c>dialog.showMessageBox</c> without a parent): the API-mismatch warning and tray action errors (the
/// update reminder, check result and progress are the bottom-right update card, <see cref="UpdateNotice"/>). Its own window, not a dialog in the main one,
/// because a tray app often has no visible window (login start, closed to the tray) — exactly when these appear. Centered on the primary screen, always on
/// top, out of the taskbar; Escape / Alt+F4 pick <c>cancelIndex</c>, Enter the default. Frameless like the tray panel; its card moves the window.
/// </summary>
internal static class MessageBox
{
    private const double CardWidth = 420;

    /// <summary>Shows the box and returns the index of the button chosen (<paramref name="cancelIndex"/> when dismissed). Call on the UI thread.</summary>
    public static Task<int> ShowAsync(MessageBoxKind kind, string message, string? detail, IReadOnlyList<string> buttons, int defaultIndex = 0, int? cancelIndex = null)
    {
        // macOS: a menu-bar-only app is not frontmost, so its window would open behind other apps (Electron's bringAppToFront).
        if (OperatingSystem.IsMacOS()) MacApp.Activate();
        var result = new TaskCompletionSource<int>();
        var cancel = cancelIndex ?? buttons.Count - 1;
        Window? window = null;
        void Finish(int index)
        {
            result.TrySetResult(index);
            window?.Close();
        }
        window = CardWindow.Show(
            new MessageCard { Kind = kind, Message = message, Detail = detail, Buttons = buttons, DefaultIndex = defaultIndex, Chosen = Finish },
            CardWidth + 2 * MessageCard.ShadowRoom, activate: true,
            (area, size) => new AwAUI.Point((float)(area.X + (area.Width - size.Width) / 2), (float)(area.Y + (area.Height - size.Height) / 2)));
        window.Closed += _ => result.TrySetResult(cancel);
        if (window.Host is { } host)
            host.Root.Input.PreviewKeyDown += e =>
            {
                if (e.Key != "Escape") return;
                e.PreventDefault();
                Finish(cancel);
            };
        window.Activate();
        return result.Task;
    }
}

/// <summary>The message box's card.</summary>
public sealed partial class MessageCard : View
{
    /// <summary>Transparent margin around the card, room for its shadow.</summary>
    public const double ShadowRoom = 20;

    private readonly Ref<Element> _bar = new();

    /// <summary>The icon.</summary>
    public MessageBoxKind Kind { get; set; }

    /// <summary>The heading.</summary>
    public string Message { get; set; } = "";

    /// <summary>The text under it.</summary>
    public string? Detail { get; set; }

    /// <summary>The buttons.</summary>
    public IReadOnlyList<string> Buttons { get; set; } = [];

    /// <summary>The button Enter presses.</summary>
    public int DefaultIndex { get; set; }

    /// <summary>A button was pressed.</summary>
    public Action<int>? Chosen { get; set; }

    /// <inheritdoc />
    protected override void Attached() => Root?.RequestAfterLayout(() =>
    {
        // The default is the rightmost button.
        if (Root is { } root && _bar.Current is { } bar && root.FocusManager.GetTabOrder(bar) is { Count: > 0 } order) order[^1].Focus();
    });

    /// <inheritdoc />
    protected override Node Render()
    {
        var (glyph, ink) = Kind switch
        {
            MessageBoxKind.Error => (LucideIconKind.CircleAlert, Ink.Danger),
            MessageBoxKind.Warning => (LucideIconKind.TriangleAlert, Ink.Warning),
            _ => (LucideIconKind.Info, Ink.Accent),
        };
        var card = new Div
        {
            Role = Role.AlertDialog,
            AriaLabel = Message,
            Class = "flex flex-col gap-[18px] rounded-[16px] border border-border-strong bg-surface-raised px-[22px] pb-[18px] pt-[22px] shadow-[0_6px_14px_rgb(0_0_0/0.25)]",
            Children =
            [
                new Div
                {
                    Class = "flex flex-row items-start gap-3.5",
                    Children =
                    [
                        new Div { Class = "flex size-10 shrink-0 items-center justify-center rounded-[12px] bg-surface-muted", Children = [Ui.Icon(glyph, 22, ink)] },
                        new Div
                        {
                            Class = "flex min-w-0 flex-1 flex-col gap-2.5",
                            Children =
                            [
                                Ui.Text(Message, 14, weight: Weight.SemiBold, wrap: true),
                                string.IsNullOrWhiteSpace(Detail) ? null : new Div
                                {
                                    Class = "max-h-[280px] overflow-y-auto rounded-[10px] bg-surface-muted px-3 py-2.5",
                                    Attributes = { ["data-window-region"] = "client" },
                                    Children = [Ui.Selectable(Detail, 12.5, Ink.Secondary)],
                                },
                            ],
                        },
                    ],
                },
                new Div
                {
                    Ref = _bar,
                    Class = "flex flex-row justify-end gap-2",
                    // Electron (noLink: true) lays the buttons out right to left with the default first.
                    Children = [.. Enumerable.Range(0, Buttons.Count).Reverse().Select(i =>
                    {
                        var button = Ui.Button(Buttons[i], () => Chosen?.Invoke(i), i == DefaultIndex ? ButtonVariant.Primary : ButtonVariant.Secondary, size: ControlSize.Medium);
                        button.Key = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        return button;
                    })],
                },
            ],
        };
        // No title bar to drag: the card moves the window, except where a press selects text or hits a button.
        card.Attributes["data-window-region"] = "caption";
        return new Div { Class = "p-5 text-[13px] leading-[1.45] text-foreground", Children = [card] };
    }
}
