using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;

namespace Astra.Desktop.Components.Plugins;

/// <summary>
/// The "installed" tab (web <c>InstalledList</c>): the magpie import banner, then the plugins in the user's order in one card (or the empty state
/// with a way to the market), then the hint that the order is the middleware chain's.
/// </summary>
internal sealed partial class InstalledTabView : View
{
    /// <summary>The page model.</summary>
    public PluginsPageModel Model { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var q = Use(Model.Api.Plugins);
        var error = q.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), PluginsPageModel.ErrorText(q.Error)) : null;
        // The error and the last good list are both shown when a refetch fails.
        return q.Data is { } data ? Ui.Stack(16, [error, .. List(data)]) : error ?? Ui.Loading(4);
    }

    private IEnumerable<Node?> List(PluginsDto data)
    {
        // Fetched only while a plugin runs in it, or on the runtime tab: the page model enables the query.
        var host = Use(Model.Api.Host).Data;
        // v2 plugins are listed by their own section above (PluginsV2Section).
        var plugins = data.Plugins.Where(p => !p.Kinds.Contains("v2")).ToList();
        if (PluginRows.ImportableCount(Use(Model.Api.MagpiePreview).Data) is { } count)
            yield return Ui.Card(Ui.Split(Ui.Text(Loc.T("plugins.magpie.banner", ("count", count)), wrap: true),
                Ui.Button(Loc.T("plugins.magpie.import"), () => Model.Importing = true, icon: LucideIconKind.Download), 12), 16);
        if (plugins.Count == 0)
        {
            yield return Ui.Card(Ui.Empty(Loc.T("plugins.empty"), Loc.T("plugins.emptyDetail"), LucideIconKind.Puzzle,
                Ui.Button(Loc.T("plugins.browseMarket"), Model.BrowseMarket, ButtonVariant.Primary, size: ControlSize.Medium)), 24);
            yield break;
        }
        yield return Ui.Card(Ui.Divided(plugins.Select((p, i) => PluginRowView.Create(PluginRows.Build(p, host, data.Preferences), Model, i, plugins.Count))));
        if (PluginRows.ShowsOrderHint(plugins)) yield return Ui.Note(Loc.T("plugins.orderHint"), cls: "ml-1");
    }
}
