using System.Text.Json.Nodes;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Core.Shell;
using AwAUI.Platform;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// The command palette (⌘K / Ctrl+K, design/plugin-v2 05 §8): the app's pages, v2 plugin pages and the commands plugins add to <c>command.palette</c>.
/// Type to filter, ↑/↓ to choose, Enter to run. Also runs the plugins' keybindings.
/// </summary>
public sealed partial class CommandPaletteView : View
{
    private readonly AwAUI.UI.Ref<Element> _active = new();
    private string _query = "";
    private int _at;

    /// <summary>Opens what is picked.</summary>
    public Astra.Desktop.Shell.Navigator Navigator { get; set; } = null!;

    /// <summary>Whether <paramref name="e"/> is the palette's shortcut.</summary>
    public static bool IsShortcut(KeyEvent e) => e.Key is "k" or "K" && e.HasPrimaryModifier;

    /// <summary>A key press as the plugins' chords see it; null for keys no chord can name.</summary>
    internal static KeyChord? ChordOf(KeyEvent e)
    {
        var code = e.PhysicalKey.ToString();
        return code is "Comma" || (code.Length == 4 && code.StartsWith("Key", StringComparison.Ordinal)) || (code.Length == 6 && code.StartsWith("Digit", StringComparison.Ordinal))
            ? new KeyChord(code, e.Modifiers)
            : null;
    }

    /// <summary>Runs the plugin command whose keybinding <paramref name="e"/> is, unless the app itself uses the chord (the host wins, 05 §8).</summary>
    public static void RunKeybinding(KeyEvent e, Overlays overlays)
    {
        if (e.DefaultPrevented || e.IsRepeat || ChordOf(e) is not { IsAppShortcut: false } chord || chord.Command(PluginShell.Api?.List.Data?.Contributions) is not { } command) return;
        e.PreventDefault();
        _ = RunCommandAsync(command.Title, command.Plugin, command.Id, overlays);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var pages = MenuCommandRouter.NavRoutes.Select(kv => (kv.Value, Loc.T("nav." + kv.Key)));
        var shown = CommandPalette.Filter(CommandPalette.Items(PluginShell.Api?.List.Data?.Contributions, pages), _query);
        _at = Math.Clamp(_at, 0, Math.Max(0, shown.Count - 1));
        return new Sheet
        {
            Title = Loc.T("palette.title"),
            Body = new Div
            {
                Class = "flex min-w-0 flex-col gap-2.5",
                OnKeyDown = e =>
                {
                    if (e.IsComposing) return;
                    if (e.Key == "ArrowDown") Move(Math.Min(_at + 1, shown.Count - 1));
                    else if (e.Key == "ArrowUp") Move(_at - 1);
                    else if (e.Key == "Enter" && shown.Count > 0) Choose(shown[_at]);
                    else return;
                    e.PreventDefault();
                },
                Children =
                [
                    Ui.TextBox(_query, text =>
                    {
                        (_query, _at) = (text, 0);
                        Refresh();
                    }, name: Loc.T("palette.placeholder"), placeholder: Loc.T("palette.placeholder"), autoFocus: true),
                    new Div
                    {
                        Class = "flex max-h-[420px] min-w-0 flex-col gap-0.5 overflow-y-auto", Role = Role.ListBox, AriaLabel = Loc.T("palette.title"),
                        Children = shown.Count == 0 ? [Ui.Note(Loc.T("palette.empty"))] : [.. shown.Select((item, i) => Row(item, i == _at))],
                    },
                ],
            },
        };
    }

    private Node Row(PaletteItem item, bool active) => new Div
    {
        Key = item.Id, Ref = active ? _active : null, Role = Role.Option, AriaLabel = item.Label, Attributes = { ["aria-selected"] = active ? "true" : "false" },
        Class = Ui.Join("flex min-w-0 shrink-0 cursor-pointer flex-row items-center gap-2 rounded-[6px] px-2.5 py-1.5", active ? "bg-surface-muted" : "hover:bg-surface-muted"),
        OnClick = _ => Choose(item),
        Children =
        [
            item.Group == "astra" ? null : Ui.Icon(LucideIconKind.Puzzle, 13),
            Ui.Grow(Ui.Text(item.Label, 13)),
            item.Group == "astra" ? null : Ui.Text(item.Group, 11, Ink.Muted),
            item.Keybinding is { } key ? Ui.Text(CommandPalette.Label(key, OperatingSystem.IsMacOS()), 11, Ink.Muted) : null,
        ],
    };

    private void Move(int to)
    {
        _at = Math.Max(0, to);
        Refresh();
        Root?.RequestAfterLayout(() =>
        {
            if (_active.Current is { } row) row.GetScrollContainer()?.ScrollIntoView(row);
        });
    }

    private void Choose(PaletteItem item)
    {
        // The sheet is gone by the time a command answers.
        var overlays = Overlays;
        CloseSheet(null);
        switch (item.Target)
        {
            case PaletteTarget.Navigate to:
                Navigator.Navigate(to.Route, to.Param);
                break;
            case PaletteTarget.RunCommand run:
                _ = RunCommandAsync(item.Label, run.Plugin, run.Command, overlays);
                break;
        }
    }

    private static async Task RunCommandAsync(string label, string plugin, string command, Overlays overlays)
    {
        if (PluginShell.Api is not { } api) return;
        try
        {
            var result = await api.RunCommandAsync(plugin, command, null);
            overlays.Toast(ToastTone.Success, result is JsonValue v && v.TryGetValue<string>(out var said) && said.Length > 0 ? said : Loc.T("pluginUi.commandRan", ("name", label)));
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException)
        {
            overlays.Error(label, e.Message);
        }
    }

    /// <summary>A pressed key with its modifiers, as DOM code.</summary>
    internal sealed record KeyChord(string Code, KeyModifiers Modifiers)
    {
        private static readonly bool Mac = OperatingSystem.IsMacOS();

        private bool Ctrl => Modifiers.HasFlag(KeyModifiers.Control);

        private bool Alt => Modifiers.HasFlag(KeyModifiers.Alt);

        private bool Shift => Modifiers.HasFlag(KeyModifiers.Shift);

        private bool Meta => Modifiers.HasFlag(KeyModifiers.Meta);

        /// <summary>One of the app's own: Ctrl on Windows / Linux, ⌘ in the macOS menu.</summary>
        public bool IsAppShortcut => ShortcutMap.CommandFor(Code, Mac ? Meta : Ctrl, Alt, Shift, Mac ? Ctrl : Meta) is not null;

        /// <summary>Whether it is <paramref name="chord"/>.</summary>
        public bool Matches(Chord chord) => CommandPalette.Matches(chord, Code, Ctrl, Alt, Shift, Meta, Mac);

        /// <summary>The plugin command it is the keybinding of.</summary>
        public Api.Contracts.PluginV2CommandDto? Command(Api.Contracts.PluginV2ContributionsDto? contributions) => CommandPalette.CommandFor(contributions, Code, Ctrl, Alt, Shift, Meta, Mac);
    }
}
