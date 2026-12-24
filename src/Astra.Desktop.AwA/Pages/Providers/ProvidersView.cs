using Astra.Api.Contracts;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Platform;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Providers;

/// <summary>
/// The Providers page: a toolbar (range, batch, charts, cards / table), the overview, then the card grid or the table (at most 1100 px, centered) with the
/// loading / error / empty branches, and the three sheets it opens.
/// </summary>
public sealed partial class ProvidersView : PageView<ProvidersViewModel>
{
    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        Page.AddRequested += OpenAdd;
        Page.ImportRequested += OpenImport;
        Page.BackupRequested += OpenBackup;
        OnDetach(() =>
        {
            Page.AddRequested -= OpenAdd;
            Page.ImportRequested -= OpenImport;
            Page.BackupRequested -= OpenBackup;
        });
        if (!Page.OpenAddOnShow) return;
        Page.OpenAddOnShow = false;
        UiThread.Post(OpenAdd);
    }

    private void OpenAdd() => Show(() => new AddProviderSheet { Host = Page });

    private void OpenImport() => Show(() => new ImportProvidersSheet { Host = Page });

    private void OpenBackup() => Show(() => new ProviderBackupSheet { Host = Page });

    private void Show(Func<Node> sheet)
    {
        if (Root is not null) _ = Overlays.ShowAsync(sheet);
    }

    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Row(8,
        Ui.Button(Loc.T("providers.backup"), Page.RequestBackup, icon: LucideIconKind.Archive, size: ControlSize.Medium),
        Ui.Button(Loc.T("providers.import"), Page.RequestImport, icon: LucideIconKind.Download, size: ControlSize.Medium),
        Ui.Button(Loc.T("providers.add"), Page.RequestAdd, ButtonVariant.Primary, LucideIconKind.Plus, size: ControlSize.Medium));

    /// <inheritdoc />
    protected override Node Body()
    {
        var list = Use(Page.ProviderList);
        return new Div
        {
            Class = "mx-auto flex w-full max-w-[1100px] min-w-0 flex-col gap-3",
            Children =
            [
                !list.HasData && !list.IsError ? Ui.Loading(4) : null,
                list.IsError ? ProviderUi.Failure(list.Error?.Message) : null,
                list.HasData ? Page.Items.Count == 0 ? EmptyCard() : new Fragment { Children = [.. Content(Page.Items)] } : null,
            ],
        };
    }

    private Node EmptyCard() => Ui.Card(Ui.Empty(Loc.T("providers.empty"), Loc.T("providers.emptyDetail"), LucideIconKind.Server,
        Ui.Button(Loc.T("providers.add"), Page.RequestAdd, ButtonVariant.Primary, LucideIconKind.Plus, size: ControlSize.Medium),
        Ui.Button(Loc.T("providers.import"), Page.RequestImport, icon: LucideIconKind.Download, size: ControlSize.Medium)));

    private IEnumerable<Node?> Content(IReadOnlyList<ProviderDto> items)
    {
        var week = (Use(Page.WeekStats).Data ?? []).ToDictionary(x => x.ProviderId, StringComparer.Ordinal);
        yield return Toolbar();
        yield return ProviderOverviewView.Create(
            ProviderOverviewData.Build(items, Use(Page.RangedStats).Data ?? [], week, Loc.T("providers.overview.others")), Page.Range, Page.ChartsOpen);
        if (Page.Selecting) yield return BatchBar(items);
        yield return List(items, week);
    }

    // web: the row above the overview — range on the left; batch toggle, charts switch and cards / table choice on the right.
    private Node Toolbar() => Ui.Split(
        Ui.Row(0, Ui.Segmented(ProvidersViewModel.Ranges.Select(r => (r, Loc.T("range." + r))), Page.Range, Page.SetRange, Loc.T("providers.overview.range"))),
        Ui.Row(8,
            Ui.Button(Loc.T(Page.Selecting ? "providers.batch.done" : "providers.batch.toggle"), Page.ToggleSelecting, Page.Selecting ? ButtonVariant.Primary : ButtonVariant.Ghost, LucideIconKind.CheckSquare),
            Ui.Button(Loc.T(Page.ChartsOpen ? "providers.overview.hideCharts" : "providers.overview.showCharts"), () => Page.SetChartsOpen(!Page.ChartsOpen), ButtonVariant.Ghost,
                Page.ChartsOpen ? LucideIconKind.ChevronUp : LucideIconKind.ChartColumn),
            Ui.Segmented([(ProvidersPrefs.GridView, Loc.T("providers.view.grid")), (ProvidersPrefs.TableView, Loc.T("providers.view.table"))], Page.View, Page.SetView, Loc.T("providers.view.label"))));

    private Node BatchBar(IReadOnlyList<ProviderDto> items)
    {
        var count = Page.SelectedIds.Count;
        var able = count > 0 && !Page.BatchBusy;
        return Ui.Card(Ui.Pad(Ui.Split(
            Ui.Row(8,
                Ui.Text(Loc.T("providers.batch.selected", ("count", count)), 13, weight: Weight.Medium),
                Ui.Button(Loc.T(count == items.Count ? "providers.batch.clear" : "providers.batch.selectAll"), Page.ToggleSelectAll, ButtonVariant.Ghost)),
            Ui.Row(8,
                Ui.Button(Loc.T("providers.batch.enable"), () => _ = Page.BatchSetEnabledAsync(true), enabled: able),
                Ui.Button(Loc.T("providers.batch.disable"), () => _ = Page.BatchSetEnabledAsync(false), enabled: able),
                Ui.Button(Loc.T("providers.batch.delete"), () => _ = Page.BatchDeleteAsync(), ButtonVariant.Danger, LucideIconKind.Trash2, enabled: able))), 12, 8));
    }

    private Node List(IReadOnlyList<ProviderDto> items, Dictionary<string, ProviderStatDto> week)
    {
        var days = ProviderFormat.LastDays(Page.Now, ProviderUsageBuckets.Days);
        var labels = days.Select(d => d[5..]).ToList();
        var usage = ProviderUsageBuckets.Build(Use(Page.Queries.Series).Data, days);
        // One scale for every card and row, so bar heights compare across providers.
        var max = usage.Values.SelectMany(u => u.Requests).DefaultIfEmpty(0).Max();
        var services = new ProviderCardServices(Page.Queries, Page.Feedback, Page.Open, p => Page.Test(Overlays, p), Page.Selecting, Page.IsSelected, Page.ToggleSelected);
        if (Page.View == ProvidersPrefs.TableView)
            return ProvidersTableView.Create(
                [.. items.Select(p => ProviderTableRow.From(p, week.GetValueOrDefault(p.Id), usage.TryGetValue(p.Name, out var u) ? u.Requests : new int[days.Count]))], max, labels, services);
        return new Div
        {
            // Wider than the web's 260: there the name row left a card about 60 px for the provider's name ("Zhi…").
            Class = "grid grid-cols-[repeat(auto-fill,minmax(300px,1fr))] gap-3",
            Children = [.. items.Select(p => ProviderCardView.Create(ProviderCardModel.From(p, usage.GetValueOrDefault(p.Name)), week.GetValueOrDefault(p.Id), labels, max, services))],
        };
    }
}
