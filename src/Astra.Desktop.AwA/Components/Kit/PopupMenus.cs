using System.Runtime.CompilerServices;
using AwAUI;
using AwAUI.UI;

namespace Astra.Desktop.Components.Kit;

/// <summary>One line of a <see cref="PopupMenus"/> menu.</summary>
/// <param name="Label">The text.</param>
/// <param name="OnSelect">What a click does; null for a heading or a line with a submenu.</param>
/// <param name="Enabled">Whether it takes clicks.</param>
/// <param name="Checked">A check mark (true) or room for one (false); null = not a checkable line.</param>
/// <param name="Sublabel">Muted text behind the label.</param>
/// <param name="Submenu">Lines that open under this one.</param>
/// <param name="IsSeparator">A hairline instead of a line.</param>
public sealed record PopupMenuLine(string Label = "", Action? OnSelect = null, bool Enabled = true, bool? Checked = null, string? Sublabel = null,
    IReadOnlyList<PopupMenuLine>? Submenu = null, bool IsSeparator = false)
{
    /// <summary>A hairline.</summary>
    public static PopupMenuLine Separator { get; } = new(IsSeparator: true);
}

/// <summary>
/// Menus opened from code where the pointer is, one at a time per window (the tray panel's client switch and its "more" button on Windows and Linux, where
/// a tray icon's own menu cannot be opened by the app; macOS uses a native <c>NSMenu</c>). The window's root holds a <see cref="PopupMenuHost"/>.
/// </summary>
public sealed class PopupMenus
{
    private static readonly ConditionalWeakTable<UIRoot, PopupMenus> Roots = [];

    /// <summary>The menus of the window <paramref name="root"/> draws.</summary>
    public static PopupMenus Of(UIRoot root) => Roots.GetValue(root, _ => new PopupMenus());

    internal State<OpenMenu?> Current { get; } = new((OpenMenu?)null);

    internal Point LastPress { get; set; }

    /// <summary>Opens a menu at the last press and completes when it is closed (after the chosen line ran).</summary>
    public Task ShowAsync(IReadOnlyList<PopupMenuLine> lines)
    {
        Close();
        var menu = new OpenMenu(lines, LastPress);
        Current.Value = menu;
        return menu.Closed.Task;
    }

    /// <summary>Closes the open menu, if any.</summary>
    public void Close()
    {
        if (Current.Peek() is not { } menu) return;
        Current.Value = null;
        menu.Closed.TrySetResult();
    }

    internal sealed record OpenMenu(IReadOnlyList<PopupMenuLine> Lines, Point At)
    {
        public TaskCompletionSource Closed { get; } = new();
    }
}

/// <summary>Draws a window's <see cref="PopupMenus"/>.</summary>
public sealed partial class PopupMenuHost : Component
{
    private const double Width = 232;
    private const double Edge = 8;
    private readonly HashSet<string> _open = [];
    private readonly Ref<Element> _panel = new();
    private object? _shown;

    /// <inheritdoc />
    protected override void OnMount()
    {
        if (Root is { } root) root.Input.PreviewPointerDown += Remember;
    }

    /// <inheritdoc />
    protected override void OnUnmount()
    {
        if (Root is not { } root) return;
        root.Input.PreviewPointerDown -= Remember;
        PopupMenus.Of(root).Close();
    }

    private void Remember(PointerEvent e)
    {
        if (Root is { } root) PopupMenus.Of(root).LastPress = e.Position;
    }

    /// <inheritdoc />
    protected override Node Build()
    {
        if (Root is not { } root) return new Fragment();
        var menus = PopupMenus.Of(root);
        if (menus.Current.Value is not { } menu)
        {
            _shown = null;
            return new Fragment();
        }
        if (!ReferenceEquals(_shown, menu))
        {
            _shown = menu;
            _open.Clear();
            root.RequestAfterLayout(() => _panel.Current?.Focus());
        }
        var view = root.ViewportSize;
        var left = Math.Clamp(menu.At.X, Edge, Math.Max(Edge, view.Width - Width - Edge));
        var room = view.Height - 2 * Edge;
        var top = Math.Clamp(menu.At.Y, Edge, Math.Max(Edge, view.Height - Math.Min(room, HeightOf(menu.Lines, "")) - Edge));
        return new Portal
        {
            ZOrder = OverlayZOrder.Toast,
            Children =
            [
                // The layer under the menu: a press beside the menu only closes it.
                new Div { Class = "fixed inset-0 z-[80]", OnPointerDown = e => { e.PreventDefault(); menus.Close(); } },
                new Div
                {
                    Ref = _panel,
                    Role = Role.Menu,
                    TabIndex = -1,
                    Class = "fixed z-[81] flex flex-col gap-px overflow-y-auto rounded-[10px] border border-[var(--kit-menu-edge)] bg-[var(--kit-menu)] p-1 text-[13px] text-foreground shadow-floating outline-none",
                    Style = $"left:{KitStyle.Px(left)};top:{KitStyle.Px(top)};width:{KitStyle.Px(Width)};max-height:{KitStyle.Px(room)}",
                    OnKeyDown = e => OnKey(e, root, menus),
                    Children = [.. Lines(menu.Lines, "", 0, menus)],
                },
            ],
        };
    }

    private double HeightOf(IReadOnlyList<PopupMenuLine> lines, string path)
        => 10 + lines.Select((l, i) => l.IsSeparator ? 9 : 29 + (l.Submenu is { } sub && _open.Contains($"{path}/{i}") ? HeightOf(sub, $"{path}/{i}") - 10 : 0)).Sum();

    private static void OnKey(KeyEvent e, UIRoot root, PopupMenus menus)
    {
        switch (e.Key)
        {
            case "Escape":
                e.PreventDefault();
                e.StopPropagation();
                menus.Close();
                break;
            case "ArrowDown" or "ArrowUp":
                e.PreventDefault();
                root.FocusManager.MoveFocus(e.Key == "ArrowDown");
                break;
        }
    }

    private IEnumerable<Node?> Lines(IReadOnlyList<PopupMenuLine> lines, string path, int depth, PopupMenus menus)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var id = $"{path}/{i}";
            if (line.IsSeparator)
            {
                yield return new Div { Key = id, Class = "mx-2 my-1 h-px shrink-0 bg-border" };
                continue;
            }
            var open = _open.Contains(id);
            yield return new Button
            {
                Key = id,
                Role = Role.MenuItem,
                Disabled = !line.Enabled,
                AriaLabel = line.Label,
                Class = Ui.Join(
                    "m-0 flex h-7 shrink-0 cursor-default flex-row items-center gap-2 rounded-[6px] border-0 bg-transparent py-0 pr-2 text-left text-[13px] text-inherit outline-none hover:bg-[var(--kit-menu-hover)] focus-visible:bg-[var(--kit-menu-hover)]",
                    line.Enabled ? null : "opacity-40"),
                Style = $"padding-left:{KitStyle.Px(8 + depth * 14)}",
                OnClick = _ => Pick(line, id, menus),
                Children =
                [
                    line.Checked is { } on ? new Div { Class = "flex w-3.5 shrink-0", Children = [on ? Ui.Icon(LucideIconKind.Check, 14) : null] } : null,
                    Ui.Text(line.Label, 13, Ink.Inherit, cls: "min-w-0 flex-1"),
                    line.Sublabel is { } sub ? Ui.Text(sub, 12, Ink.Muted, cls: "max-w-[96px]") : null,
                    line.Submenu is null ? null : Ui.Icon(open ? LucideIconKind.ChevronDown : LucideIconKind.ChevronRight, 14, Ink.Muted),
                ],
            };
            if (!open || line.Submenu is not { } submenu) continue;
            foreach (var child in Lines(submenu, id, depth + 1, menus)) yield return child;
        }
    }

    private void Pick(PopupMenuLine line, string id, PopupMenus menus)
    {
        if (line.Submenu is not null)
        {
            if (!_open.Remove(id)) _open.Add(id);
            Invalidate();
            return;
        }
        line.OnSelect?.Invoke();
        menus.Close();
    }
}
