using Astra.Desktop.Components.Requests;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.Pages.Requests;

/// <summary>
/// The request log page's body (web <c>RequestsPage</c>): the filter bar, then loading / error / empty / the table with its pager, and the detail sheet of
/// the open request. The numbers at the right of the toolbar are the total cost and the live rate.
/// </summary>
public sealed partial class RequestsView : PageView<RequestsPageViewModel>
{
    private readonly Ref<Element> _search = new();
    private Action? _closeSheet;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var page = Page;
        void FocusSearch() => _search.Current?.Focus(new FocusOptions { SelectText = true });
        page.StateChanged += Refresh;
        page.DetailChanged += SyncSheet;
        page.FocusSearchRequested += FocusSearch;
        OnDetach(() =>
        {
            page.StateChanged -= Refresh;
            page.DetailChanged -= SyncSheet;
            page.FocusSearchRequested -= FocusSearch;
            _closeSheet?.Invoke();
        });
        if (HostWindow is { } window)
        {
            // The web closes the live stream while its tab is hidden; the window being hidden or minimized is the desktop's equivalent.
            void SyncVisibility(Window w) => page.Visibility.Set(w.IsVisible && w.WindowState != AwAUI.Platform.WindowState.Minimized);
            window.StateChanged += SyncVisibility;
            window.Opened += SyncVisibility;
            window.Activated += SyncVisibility;
            OnDetach(() =>
            {
                window.StateChanged -= SyncVisibility;
                window.Opened -= SyncVisibility;
                window.Activated -= SyncVisibility;
            });
            SyncVisibility(window);
        }
        // A detail opened before the view existed (a link, a test) still shows.
        SyncSheet();
    }

    // The page's open request and the sheet follow each other.
    private void SyncSheet()
    {
        _closeSheet?.Invoke();
        _closeSheet = null;
        if (Page.Detail is { } detail) _ = ShowDetailAsync(detail);
    }

    private async Task ShowDetailAsync(RequestDetailViewModel detail)
    {
        var page = Page;
        await Overlays.ShowAsync(() => new RequestDetailSheet
        {
            Context = page.Context!, Id = detail.Id, Detail = detail, TimeZone = page.TableContext.TimeZone, Shown = close => _closeSheet = close,
        });
        if (ReferenceEquals(page.Detail, detail)) page.CloseDetail();
    }

    // ---- toolbar

    /// <inheritdoc />
    protected override Node HeaderActions() => new Fragment
    {
        Children =
        [
            Page.TotalCostNanoUsd is { } nanos
                ? Pill(Loc.T("requests.totalCost.hint"), Figure(Loc.T("requests.totalCost"), TraceFormat.Nanos(nanos)))
                : null,
            Page.Rate is { } rate
                ? Pill(Loc.T("requests.rate.hint", ("window", rate.WindowSeconds)),
                    Figure(Loc.T("requests.rate.rpm"), RequestFormat.RateText(rate.Rpm)),
                    Figure(Loc.T("requests.rate.tpm"), TraceFormat.Tokens(Math.Round(rate.Tpm, MidpointRounding.AwayFromZero), true)),
                    Figure(Loc.T("usage.hitRate"), TraceFormat.Percent(rate.CacheHitRate)))
                : null,
            new RequestRefreshButton { Page = Page },
        ],
    };

    private static Node Pill(string tip, params Node[] figures)
        => Ui.Tip(tip, new Div { Class = "flex h-[30px] flex-row items-center gap-3 rounded-full border border-border-strong px-3.5", Children = [.. figures] }, Side.Bottom);

    private static Node Figure(string label, string value) => new Div
    {
        Class = "flex flex-row items-baseline gap-1 whitespace-nowrap",
        Children = [new Span { Class = "text-[10.5px] text-muted", Children = [label] }, new Span { Class = "text-[12px] text-foreground tabular-nums", Children = [value] }],
    };

    // ---- body

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "flex min-w-0 flex-col",
        Children =
        [
            new RequestFilterBar
            {
                Model = Page.Model, Filters = Page.Filters, ShowOrigin = Page.ShowOrigin, Options = Options, SearchBox = _search,
                Stamp = (Page.ClientsQuery.Data, Page.Context!.Tokens.Tokens.Data, Page.ProvidersQuery.Data),
                ModelChanged = Page.SetModel, FilterChanged = Page.SetFilter, Cleared = Page.ClearFilters,
            },
            // A refetch after a failure keeps the message instead of adding the placeholder to it.
            Page.IsLoading && !Page.IsError ? new Div { Class = "my-6", Children = [Ui.Loading(4)] } : null,
            Page.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), Page.ErrorMessage, cls: "mb-3") : null,
            !Page.HasData ? null : Page.Items.Count == 0 ? Empty()
                : new RequestTable { Key = "table", Rows = Page.Items, Context = Page.TableContext, Stamp = Page.ProvidersQuery.Data, Opened = Page.Open },
            Page.HasData && Page.PageCount > 1 ? Pager() : null,
        ],
    };

    private IEnumerable<(string Value, string Label)> Options(RequestFilterId id) => id switch
    {
        RequestFilterId.Client => (Page.ClientsQuery.Data ?? []).Select(c => (c.Kind, c.Name)),
        RequestFilterId.Token => (Page.Context!.Tokens.Tokens.Data ?? []).Select(t => (t.Id, t.Name)),
        RequestFilterId.Provider => (Page.ProvidersQuery.Data ?? []).Select(p => (p.Id, p.Name)),
        RequestFilterId.Status => RequestFilterCatalog.Statuses.Select(s => (s, Loc.T("status." + s))),
        RequestFilterId.Origin => RequestFilterCatalog.Origins.Select(o => (o, Loc.T("requests.origin." + o))),
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    private Node Empty()
    {
        var filtered = Page.HasFilters;
        return Ui.Empty(Loc.T(filtered ? "requests.filteredEmpty" : "requests.empty"), Loc.T(filtered ? "requests.filteredEmpty.detail" : "requests.empty.detail"), LucideIconKind.ScrollText,
            filtered ? Ui.Button(Loc.T("requests.clearFilters"), Page.ClearFilters, size: ControlSize.Medium) : null);
    }

    private Node Pager() => new Div
    {
        Class = "mt-4 flex justify-center",
        Children = [new Pagination { Page = Page.Page, TotalPages = Page.PageCount, PageChanged = Page.GoToPage, Rest = Ui.Named(Loc.T("requests.page", ("page", Page.Page), ("pages", Page.PageCount))) }],
    };
}

/// <summary>The toolbar's refresh button: busy while the list is being fetched (the rest of the page does not care).</summary>
internal sealed partial class RequestRefreshButton : View
{
    public RequestsPageViewModel Page { get; set; } = null!;

    protected override void Attached()
    {
        base.Attached();
        var page = Page;
        page.FetchingChanged += Refresh;
        OnDetach(() => page.FetchingChanged -= Refresh);
    }

    protected override Node Render()
        => Ui.Tip(Loc.T("common.refresh"), new ArcButton
        {
            Variant = ButtonVariant.Ghost, Size = ControlSize.Medium, Class = "size-8 px-0", IsLoading = Page.IsFetching, OnClick = _ => Page.Refresh(),
            Children = [Page.IsFetching ? null : Ui.Icon(LucideIconKind.RefreshCw, 16)], Rest = Ui.Named(Loc.T("common.refresh")),
        }, Side.Bottom);
}
