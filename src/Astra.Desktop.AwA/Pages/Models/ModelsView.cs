using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Models;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.Pages.Models;

/// <summary>The model catalog's body (web <c>ModelsPage</c>): the sortable table or its loading, error and empty states; search, vendor filter, sync and "new model" in the toolbar.</summary>
public sealed partial class ModelsView : PageView<ModelsPage>
{
    private readonly Ref<Element> _search = new();

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        Page.FindRequested += FocusSearch;
        OnDetach(() => Page.FindRequested -= FocusSearch);
    }

    private void FocusSearch()
    {
        static Element? Box(Element? e) => e is null ? null : e.Tag == "input" ? e : e.Children.Select(Box).FirstOrDefault(b => b is not null);
        Box(_search.Current)?.Focus();
    }

    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Row(8,
        new Div
        {
            Ref = _search,
            Children =
            [
                Ui.TextBox(Page.Search, v => Page.Search = v, 208, Loc.T("models.search"), Loc.T("models.search"), size: ControlSize.Medium, icon: LucideIconKind.Search,
                    trailing: Page.Search.Length == 0 ? null : Ui.IconButton(LucideIconKind.X, Loc.T("common.clearSearch"), () => Page.Search = "", cls: "-mr-1.5 size-5")),
            ],
        },
        PricingUi.Choice([("", Loc.T("models.allVendors")), .. Page.Vendors.Select(v => (v, v))], Page.Vendors.Contains(Page.Vendor) ? Page.Vendor : "", v => Page.Vendor = v, 108, Loc.T("models.allVendors")),
        Ui.Button(Loc.T("models.sync"), () => _ = Overlays.ShowAsync(() => new SyncSheet { Context = Page.Context!, Session = Page.Sync }), icon: LucideIconKind.CloudDownload, size: ControlSize.Medium),
        Ui.Button(Loc.T("models.new"), Create, ButtonVariant.Primary, LucideIconKind.Plus, size: ControlSize.Medium));

    private async void Create()
    {
        if (await Overlays.ShowAsync<string>(() => new CreateModelSheet { Context = Page.Context!, Draft = Page.Draft }) is { } id) Page.Open(id);
    }

    /// <inheritdoc />
    protected override Node Body()
    {
        if (Page.IsError) return Ui.Alert(AlertTone.Danger, Loc.T("common.error"), Page.ErrorText);
        if (Page.Models is not { } models) return Ui.Loading(5);
        if (models.Count == 0) return Ui.Empty(Loc.T("models.empty"), icon: LucideIconKind.Boxes);
        return Ui.Table(Loc.T("nav.models"), ModelRow.From(models), r => r.Id,
        [
            new(Loc.T("models.col.model"), "name", r => r.Name, Cell: NameCell),
            new(Loc.T("models.col.vendor"), "vendor", r => r.Vendor, Width: "120px"),
            new(Loc.T("models.col.context"), "context", r => r.Context, r => r.ContextText, Width: "96px", Numeric: true),
            new(Loc.T("models.col.price"), "input", r => r.Input, r => r.PriceText, Width: "150px", Numeric: true),
            new(Loc.T("models.col.providerPrices"), "providerPrices", r => r.ProviderPrices, r => r.ProviderPricesText, Width: "130px", Numeric: true),
        ]);
    }

    // Web: the first cell is a button that opens the model; the rest of the row is inert.
    private Node NameCell(ModelRow row) => Ui.Pressable(
        Ui.Stack(0,
            Ui.Row(8,
                Ui.Text(row.Name, 13, row.IsDisabled ? Ink.Muted : Ink.Foreground, Weight.Medium, cls: "leading-[18px] group-hover:text-accent"),
                row.IsUserModel ? Ui.Badge(Loc.T("models.source.user"), Tone.Accent) : null,
                row.IsModified ? Ui.Badge(Loc.T("models.modified"), Tone.Orange) : null),
            Ui.Text(row.Id, 11, Ink.Muted, mono: true, cls: "leading-[14px]")),
        () => Page.Open(row.Id), "group min-w-0 rounded-control", row.Name);
}
