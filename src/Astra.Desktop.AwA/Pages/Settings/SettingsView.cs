using Astra.Desktop.Core.I18n;
using Astra.Desktop.Views;
using RefElement = AwAUI.UI.Ref<AwAUI.UI.Element>;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// The Settings body in the compact layout: a category list on the left under a gliding selection pill (arrow keys move between categories), the selected
/// category in its own scroll area on the right, and one column with a row of pills when the page is narrow. Rows use the dense metrics
/// (<see cref="Density"/>). Only the selected category is in the tree, so only its queries are observed.
/// </summary>
public sealed partial class SettingsView : PageView<SettingsPageViewModel>
{
    private readonly Dictionary<SettingsTab, RefElement> _items = [];

    // The categories in navigation order.
    private IReadOnlyList<(SettingsTab Tab, LucideIconKind Icon, string Label)> Entries()
    {
        var entries = new List<(SettingsTab, LucideIconKind, string)>
        {
            (SettingsTab.General, LucideIconKind.SlidersHorizontal, Loc.T("settings.tab.general")),
            (SettingsTab.Gateway, LucideIconKind.Network, Loc.T("settings.gateway")),
            (SettingsTab.Models, LucideIconKind.Boxes, Loc.T("settings.tab.models")),
            (SettingsTab.Network, LucideIconKind.Globe, Loc.T("settings.tab.network")),
            (SettingsTab.Usage, LucideIconKind.Gauge, Loc.T("settings.tab.usage")),
            (SettingsTab.Logging, LucideIconKind.ScrollText, Loc.T("settings.logging")),
            (SettingsTab.Notifications, LucideIconKind.Bell, Loc.T("settings.tab.notifications")),
            (SettingsTab.Remote, LucideIconKind.Earth, Loc.T("settings.tab.remote")),
            (SettingsTab.Backup, LucideIconKind.Archive, Loc.T("settings.tab.backup")),
        };
        if (Page.TrayAvailable) entries.Add((SettingsTab.Tray, LucideIconKind.PanelTop, Loc.T("settings.tab.tray")));
        entries.Add((SettingsTab.About, LucideIconKind.Info, Loc.T("settings.about")));
        return entries;
    }

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "@container flex min-h-0 min-w-0 flex-1 flex-col",
        Children =
        [
            new Div
            {
                Class = "flex min-h-0 min-w-0 flex-1 flex-row @max-[720px]:flex-col",
                Children =
                [
                    Navigation(),
                    new Div
                    {
                        // The top padding of the page belongs to this scroll area, so content fades out under the toolbar like on other pages.
                        Key = "content:" + Page.Tab,
                        Class = "scroll-edge -mt-3 min-h-0 min-w-0 flex-1 overflow-x-hidden overflow-y-auto pt-3 pr-3 pb-10 pl-6 @max-[720px]:mt-0 @max-[720px]:pt-4 @max-[720px]:pl-0",
                        Role = Role.TabPanel,
                        Children = [Provide(new Density(true), new Div { Class = Page.Tab == SettingsTab.Tray ? "min-w-0 max-w-[1120px]" : "min-w-0 max-w-[680px]", Children = [Section(Page.Tab)] })],
                    },
                ],
            },
        ],
    };

    private Div Navigation()
    {
        var entries = Entries();
        var selected = entries.Select(e => e.Tab).ToList().IndexOf(Page.Tab);
        var list = new Div
        {
            Class = "relative flex flex-col gap-0.5 @max-[720px]:flex-row",
            Role = Role.TabList,
            AriaLabel = Loc.T("nav.settings"),
            Children =
            [
                // One pill that glides between the items (36 px apart); the narrow row fills the selected item instead.
                new Div
                {
                    Key = "pill",
                    Class = "hairline pointer-events-none absolute inset-x-0 top-0 h-[34px] rounded-control border-[0.5px] border-nav-edge bg-nav-active shadow-nav transition-transform duration-200 ease-out @max-[720px]:hidden",
                    Style = $"transform:translateY({KitStyle.Px(selected * 36)})",
                },
                .. entries.Select((e, i) => Item(entries, i, e.Tab == Page.Tab)),
            ],
        };
        return new Div
        {
            Class = "-mt-1 w-[188px] shrink-0 overflow-y-auto border-r border-border pt-1 pr-3.5 pb-3 @max-[720px]:w-full @max-[720px]:overflow-x-auto @max-[720px]:border-r-0 @max-[720px]:pr-0",
            Children = [list],
        };
    }

    private Node Item(IReadOnlyList<(SettingsTab Tab, LucideIconKind Icon, string Label)> entries, int index, bool selected)
    {
        var (tab, icon, label) = entries[index];
        if (!_items.TryGetValue(tab, out var element)) _items[tab] = element = new RefElement();
        void Move(int to)
        {
            var next = entries[(to + entries.Count) % entries.Count].Tab;
            Page.Tab = next;
            _items[next].Current?.Focus();
        }
        var item = new Div
        {
            Key = tab.ToString(),
            Ref = element,
            Class = Ui.Join(
                "relative flex h-[34px] shrink-0 cursor-pointer flex-row items-center gap-2.5 rounded-control px-2.5 outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring",
                selected ? "@max-[720px]:bg-nav-active @max-[720px]:shadow-nav" : "hover:bg-foreground/[0.045]"),
            Role = Role.Tab,
            AriaLabel = label,
            TabIndex = selected ? 0 : -1,
            OnClick = _ => Page.Tab = tab,
            OnKeyDown = e =>
            {
                int? to = e.Key switch
                {
                    "ArrowDown" or "ArrowRight" => index + 1,
                    "ArrowUp" or "ArrowLeft" => index - 1,
                    "Home" => 0,
                    "End" => entries.Count - 1,
                    "Enter" or " " => index,
                    _ => null,
                };
                if (to is not { } target) return;
                e.PreventDefault();
                Move(target);
            },
            Children = [Ui.Icon(icon, 16, selected ? Ink.Foreground : Ink.Secondary), Ui.Text(label, 13, selected ? Ink.Foreground : Ink.Secondary, selected ? Weight.Medium : Weight.Normal)],
        };
        item.Attributes["aria-selected"] = selected ? "true" : "false";
        return item;
    }

    private Node Section(SettingsTab tab)
    {
        var context = Page.Context!;
        return tab switch
        {
            SettingsTab.General => new GeneralSettingsView { Context = context, Page = Page },
            SettingsTab.Gateway => new GatewaySettingsView { Context = context, Api = Page.Api },
            SettingsTab.Models => new ModelSettingsView { Context = context, Api = Page.Api },
            SettingsTab.Network => new NetworkSettingsView { Context = context, Api = Page.Api },
            SettingsTab.Usage => new UsageSettingsView { Context = context, Api = Page.Api },
            SettingsTab.Logging => new LoggingSettingsView { Context = context, Api = Page.Api },
            SettingsTab.Notifications => new NotificationSettingsView { Context = context, Api = Page.Api },
            SettingsTab.Remote => new RemoteAccessView { Context = context, Api = Page.Api },
            SettingsTab.Backup => new BackupSyncView { Context = context },
            SettingsTab.Tray => new TraySettingsView { Context = context },
            SettingsTab.About => new AboutSettingsView { Context = context, Api = Page.Api },
            _ => throw new ArgumentOutOfRangeException(nameof(tab)),
        };
    }
}
