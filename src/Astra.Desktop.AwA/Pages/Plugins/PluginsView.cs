using System.Globalization;
using Astra.Desktop.Components.Plugins;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Plugins;

/// <summary>
/// The body of the Plugins page: the "plugins are off" warning, the three tabs (installed with its count, market, runtime) and the page's sheets,
/// which the page model's flags open and close. The page model decides which queries each tab keeps alive.
/// </summary>
public sealed partial class PluginsView : PageView<PluginsPage>
{
    private readonly HashSet<string> _sheets = [];

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var model = Page.Model;
        Watch(model, nameof(PluginsPageModel.Tab));
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => SyncSheets(model);
        model.PropertyChanged += Changed;
        SyncSheets(model);
        OnDetach(() =>
        {
            model.PropertyChanged -= Changed;
            (model.Adding, model.Importing, model.JobId, model.Editing) = (false, false, null, null);
        });
    }

    /// <inheritdoc />
    protected override Node? HeaderActions() => Ui.Row(8,
        Ui.Button(Loc.T("plugins.updateAll"), () => _ = Page.Model.UpdateAllAsync(), icon: LucideIconKind.RefreshCw, enabled: Page.Model.Installed.Count > 0, size: ControlSize.Medium),
        Ui.Button(Loc.T("plugins.add"), () => Page.Model.Adding = true, ButtonVariant.Primary, LucideIconKind.Plus, size: ControlSize.Medium));

    /// <inheritdoc />
    protected override Node Body()
    {
        var model = Page.Model;
        var data = Use(model.Api.Plugins).Data;
        var count = data?.Plugins.Count ?? 0;
        return new Div
        {
            Class = "mx-auto flex w-full max-w-[1100px] min-w-0 flex-col",
            Children =
            [
                data?.Off == true ? Ui.Alert(AlertTone.Warning, Loc.T("plugins.off"), Loc.T("plugins.offDetail"), cls: "mb-4") : null,
                new Tabs
                {
                    Value = model.Tab.ToString(),
                    ValueChanged = tab => model.Tab = Enum.Parse<PluginTab>(tab),
                    Class = "gap-5",
                    Children =
                    [
                        new TabsList
                        {
                            Class = "self-start",
                            Rest = new AttributeDictionary { ["aria-label"] = Loc.T("nav.plugins") },
                            Children =
                            [
                                Trigger(PluginTab.Installed, Loc.T("plugins.tab.installed"),
                                    count > 0 ? new Span { Class = "ml-1.5 tabular-nums opacity-60", Children = [count.ToString(CultureInfo.InvariantCulture)] } : null),
                                Trigger(PluginTab.Market, Loc.T("plugins.tab.market")),
                                Trigger(PluginTab.Runtime, Loc.T("plugins.tab.runtime")),
                            ],
                        },
                        model.Tab switch
                        {
                            PluginTab.Installed => new Div
                            {
                                Key = "installed",
                                Class = "flex min-w-0 flex-col gap-4",
                                Children = [new PluginsV2Section { Context = Page.Context! }, new InstalledTabView { Model = model }],
                            },
                            PluginTab.Market => new MarketTabView { Key = "market", Model = model },
                            PluginTab.Runtime => new RuntimeTabView { Key = "runtime", Model = model },
                            _ => throw new InvalidOperationException($"No tab {model.Tab}."),
                        },
                    ],
                },
            ],
        };
    }

    private static TabsTrigger Trigger(PluginTab tab, string text, Node? count = null)
        => new() { Value = tab.ToString(), Children = [count is null ? text : new Div { Class = "flex flex-row items-center", Children = [text, count] }] };

    // A flag opens its sheet; the sheet closes itself when the flag goes (a finished install), and closing it resets the flag.
    private void SyncSheets(PluginsPageModel model)
    {
        if (model.Adding) Show("add", () => new AddPluginSheet { Model = model }, () => model.Adding = false);
        if (model.Importing) Show("import", () => new ImportMagpieSheet { Model = model }, () => model.Importing = false);
        if (model.JobId is not null) Show("job", () => new PluginJobSheet { Model = model }, () => model.JobId = null);
        if (model.Editing is { } plugin) Show("options", () => new PluginOptionsSheet { Model = model, Plugin = plugin }, () => model.Editing = null);
    }

    private async void Show(string id, Func<Node> sheet, Action closed)
    {
        if (!_sheets.Add(id)) return;
        await Overlays.ShowAsync(sheet);
        _sheets.Remove(id);
        closed();
    }
}
