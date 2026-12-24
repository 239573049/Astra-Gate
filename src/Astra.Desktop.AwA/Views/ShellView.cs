using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Platform;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Views;

/// <summary>The window's content (web AppShell): the sidebar, and to its right the connection banners over the current page.</summary>
public sealed partial class ShellView : View
{
    /// <summary>The shell.</summary>
    public ShellViewModel Shell { get; set; } = null!;

    private PluginV2Api? _plugins;
    private int _page;
    private PageViewModel? _shown;

    /// <inheritdoc />
    protected override void Attached()
    {
        Shell.Navigator.Changed += Refresh;
        Loc.LanguageChanged += Shell.OnLanguageChanged;
        Shell.PaletteRequested += OpenPalette;
        // The v2 plugins' pages in the sidebar, kept current with the plugin list (polled while the app runs).
        _plugins = new PluginV2Api(Shell.Context.Api, Shell.Context.Queries, () => Loc.Language.StartsWith("zh", StringComparison.Ordinal) ? "zh" : "en");
        var root = Root;
        var attached = PluginShell.Attach(() => root is null ? null : Overlays.Of(root), _plugins, Shell.Context);
        Refresh();
        OnDetach(() =>
        {
            attached.Dispose();
            _plugins = null;
            Shell.PaletteRequested -= OpenPalette;
            Shell.Navigator.Changed -= Refresh;
            Loc.LanguageChanged -= Shell.OnLanguageChanged;
        });
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        // Children mount before Attached runs, and the first page may already need the plugins' API (a slot, a plugin page): nothing until it is there.
        if (_plugins is null) return new Div { Class = "h-full w-full bg-background" };
        var current = Shell.Navigator.Current;
        if (!ReferenceEquals(_shown, current))
        {
            _shown = current;
            _page++;
        }
        // Keyed by the page object: another page is another view, also when it is the same route with another parameter.
        var page = Shell.Navigator.CreateView(current);
        page.Key = _page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var pluginPages = Use(_plugins.List, list => list is null ? null : string.Join('|', list.Contributions.Pages)).Data?.Contributions.Pages ?? [];
        return Provide(Shell, new Div
        {
            Class = "flex h-full w-full flex-row overflow-hidden bg-background text-[13px] leading-[1.45] text-foreground",
            Children =
            [
                new Sidebar
                {
                    Shell = Shell,
                    PluginEntries = [.. pluginPages.Select(p => new NavEntry(AppRoute.PluginPage, $"plugin:{p.Plugin}/{p.Id}", "nav.plugins", PluginShell.IconKind(p.Icon), $"{p.Plugin}/{p.Id}", p.Title))],
                },
                new Div { Class = "flex min-h-0 min-w-0 flex-1 flex-col", Children = [new ShellBannersView { Shell = Shell }, page] },
                new OverlayHost(),
            ],
            OnKeyDown = e =>
            {
                if (!CommandPaletteView.IsShortcut(e))
                {
                    CommandPaletteView.RunKeybinding(e, Overlays);
                    return;
                }
                e.PreventDefault();
                OpenPalette();
            },
        });
    }

    private void OpenPalette()
    {
        if (!Overlays.HasSheet) _ = Overlays.ShowAsync(() => new CommandPaletteView { Navigator = Shell.Navigator });
    }
}

/// <summary>The banners over the page (web ConnectionBanner): service down, version mismatch, login required, outdated clients.</summary>
public sealed partial class ShellBannersView : View
{
    /// <summary>The shell.</summary>
    public ShellViewModel Shell { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        Watch(Shell, nameof(ShellViewModel.IsSidebarCollapsed));
        Watch(Shell.Connection);
        Watch(Shell.Status);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var connection = Shell.Connection;
        var status = Shell.Status;
        var banners = new Div { Class = "flex shrink-0 flex-col" };
        void Add(Node banner) => banners.Children.Add(new Div { Class = "mt-2", Children = [banner] });
        if (connection.IsDown)
            Add(Ui.Alert(AlertTone.Danger, connection.DownTitle, content: Ui.Row(0, Ui.Tip(connection.Failure,
                Ui.Button(connection.StartServiceText, () => connection.StartServiceCommand.Execute(null), ButtonVariant.Primary, loading: connection.IsStarting)))));
        if (connection.ApiVersionMismatch) Add(Ui.Alert(AlertTone.Warning, connection.MismatchTitle));
        if (connection.LoginRequired) Add(Ui.Alert(AlertTone.Danger, connection.LoginRequiredTitle));
        if (status.HasOutdatedClients)
            Add(Ui.Alert(AlertTone.Warning, status.OutdatedTitle, content: Ui.Row(0,
                Ui.Button(status.UpdateClientsText, () => status.UpdateClientsCommand.Execute(null), ButtonVariant.Primary, loading: status.IsUpdatingClients))));
        var left = !Shell.IsSidebarCollapsed ? 12 : WindowChrome.HasTrafficLights(HostWindow) ? 86 : 20;
        banners.Style = $"margin:0 20px 0 {KitStyle.Px(left)}";
        return banners;
    }
}
