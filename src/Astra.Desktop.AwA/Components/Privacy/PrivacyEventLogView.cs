using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Requests;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Privacy;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Privacy;

/// <summary>
/// The interception log (web <c>PrivacyEventLogs</c>): every request the guard produced an outcome for — blocked, redacted, only detected or warned — with a
/// model search, four filters, a refresh button and pages of 50. The first page follows new events every 5 s. A row's model opens the request.
/// </summary>
public sealed partial class PrivacyEventLogView : View
{
    private readonly PrivacyEventFilters _filters = new();
    private string _model = "";
    private IDisposable? _debounce;
    private PageDto<PrivacyEventDto>? _shown;

    /// <summary>Replaces how a row opens its request (tests); null = the request-detail sheet over the log.</summary>
    public static Action<PageContext, string>? RequestOpener { get; set; }

    /// <summary>The app's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The queries and writes of the page.</summary>
    public PrivacyApi Api { get; set; } = null!;

    /// <inheritdoc />
    protected override void Detached() => _debounce?.Dispose();

    /// <inheritdoc />
    protected override Node Render()
    {
        var events = Api.Events(_filters);
        Use(events, _ => (events.Data, events.IsFetching));
        // The last page stays on screen while another one loads (react-query placeholderData).
        var page = events.Data ?? _shown;
        _shown = page;
        var pages = page is null ? 1 : PrivacyEventFilters.Pages(page.Total);
        return new Div
        {
            Class = "flex min-w-0 flex-col",
            Children =
            [
                Ui.Row(8,
                    Ui.TextBox(_model, Search, 208, Loc.T("requests.searchModel"), Loc.T("requests.searchModel"), size: ControlSize.Medium, icon: LucideIconKind.Search,
                        trailing: _model.Length == 0 ? null : Ui.IconButton(LucideIconKind.X, Loc.T("common.clearSearch"), () => Search(""), cls: "-mr-1.5 size-5")),
                    Ui.IconButton(LucideIconKind.RefreshCw, Loc.T("common.refresh"), () => _ = events.RefetchAsync(), loading: events.IsFetching && page is not null, size: ControlSize.Medium),
                    Ui.Button(Loc.T("privacy.logs.clear"), () => _ = ClearAsync(), ButtonVariant.Ghost, LucideIconKind.Trash2, size: ControlSize.Medium)),
                new Div { Class = "my-3", Children = [new PrivacyFilterBar { Filters = _filters, Clients = Clients(), Categories = PrivacyPolicyLogic.Categories(Use(Api.Policy).Data?.Rules ?? []), Changed = Refresh }] },
                // A failed refetch shows its error above the page it still has.
                events.Error is { } error ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), error.Message, cls: "mb-3") : null,
                page is null ? events.IsError ? null : new Div { Class = "py-6", Children = [Ui.Loading(4)] }
                    : page.Items.Count == 0 ? Ui.Empty(Loc.T("privacy.logs.empty"), Loc.T("privacy.logs.empty.detail"), LucideIconKind.ShieldOff)
                    : Ui.Stack(8, Ui.Text(Loc.T("privacy.logs.total", ("count", SettingsFormat.Count(page.Total))), 12, Ink.Secondary), Table(page)),
                pages <= 1 ? null : new Div
                {
                    Class = "mt-4 flex justify-center",
                    Role = Role.Group,
                    AriaLabel = Loc.T("requests.page", ("page", _filters.Page), ("pages", pages)),
                    Children = [new Pagination { Page = Math.Min(_filters.Page, pages), TotalPages = pages, PageChanged = p => { _filters.GoTo(p); Refresh(); } }],
                },
            ],
        };
    }

    private void Search(string text)
    {
        _model = text;
        Refresh();
        _debounce?.Dispose();
        _debounce = UiThread.After(TimeSpan.FromMilliseconds(250), () =>
        {
            if (_model == _filters.Model) return;
            _filters.SetModel(_model);
            Refresh();
        });
    }

    private async Task ClearAsync()
    {
        if (!await Overlays.ConfirmAsync(Loc.T("privacy.logs.clearConfirm"), Loc.T("privacy.logs.clearDetail"), Loc.T("privacy.logs.clear"), destructive: true)) return;
        var cleared = 0;
        if (!await GuardAsync(async () => cleared = await Api.ClearEventsAsync())) return;
        _filters.GoTo(1);
        Overlays.Toast(ToastTone.Success, Loc.T("privacy.logs.cleared", ("count", cleared.ToString("N0", CultureInfo.CurrentCulture))));
        Refresh();
    }

    private List<(string Kind, string Name)> Clients()
    {
        static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        return [.. (Use(Api.Clients).Data ?? []).OfType<JsonObject>().Select(c => (Kind: Text(c, "kind") ?? "", Name: Text(c, "name") ?? Text(c, "kind") ?? "")).Where(c => c.Kind != "")];
    }

    // Every column sorts the shown page only, as the web does.
    private Node Table(PageDto<PrivacyEventDto> page)
    {
        var now = Context.Clock.Now;
        return Ui.Table(Loc.T("privacy.tab.logs"), PrivacyEventRows.Rows(page.Items), r => r.Id,
        [
            new(Loc.T("requests.col.time"), "time", r => r.Time, r => SettingsFormat.Time(r.Time, now, Loc.Language), Width: "100px"),
            new(Loc.T("requests.col.model"), "model", r => r.Model, Cell: Model, Width: "172px"),
            new(Loc.T("privacy.logs.col.outcome"), "outcome", r => (int)r.Outcome, Cell: r =>
            {
                var (text, tone) = PrivacyEventRows.OutcomeBadge(r.Event);
                return Ui.Badge(text.Text, tone);
            }, Width: "130px"),
            new(Loc.T("privacy.logs.col.hits"), "hits", r => r.Hits, Cell: r => Hits(r.Event)),
            new(Loc.T("requests.col.client"), "client", r => r.Client, r => string.IsNullOrEmpty(r.Client) ? "—" : r.Client, Width: "110px"),
        ], Loc.T("privacy.logs.empty"));
    }

    private Node Model(PrivacyEventRow row)
    {
        var unnamed = string.IsNullOrEmpty(row.Model);
        return Ui.Pressable(
            Ui.Stack(0, Ui.Text(unnamed ? "—" : row.Model, 13, weight: Weight.Medium, cls: "leading-[18px]"), Ui.Text(row.Client, 11, Ink.Muted, cls: "leading-[14px]")),
            () => Open(row.Id), "min-w-0 rounded-control", Loc.T("privacy.logs.viewRequest", ("model", unnamed ? row.Id : row.Model)));
    }

    private void Open(string id)
    {
        if (RequestOpener is { } open) open(Context, id);
        else _ = Overlays.ShowAsync(() => new RequestDetailSheet { Context = Context, Id = id });
    }

    private static Node Hits(PrivacyEventDto e)
    {
        if (e.Hits.Count == 0) return Ui.Text("—", 13, Ink.Muted);
        var (shown, more) = PrivacyEventRows.HitsSummary(e);
        return Ui.Wrap(8, 2,
        [
            .. shown.Select(hit => (Node?)Ui.Row(4,
                PolicyView.ActionBadge(hit.Action),
                Ui.Text(PrivacyEventRows.HitText(hit), 11),
                hit.Samples.Count == 0 ? null : Ui.Text(PrivacyEventRows.Samples(hit, 2), 11, Ink.Muted, wrap: true, mono: true))),
            more > 0 ? Ui.Text(Loc.T("privacy.logs.moreHits", ("count", more)), 11, Ink.Muted) : null,
        ]);
    }
}

/// <summary>
/// The log's filters on a card: one chip per filter that is set (press it for another value, ✕ to drop it), "add filter" and "clear". The add menu
/// lists the fields, then the values of the one picked.
/// </summary>
internal sealed partial class PrivacyFilterBar : View
{
    private bool _adding;
    private PrivacyFilter? _field;

    public PrivacyEventFilters Filters { get; set; } = null!;

    public IReadOnlyList<(string Kind, string Name)> Clients { get; set; } = [];

    public IReadOnlyList<string> Categories { get; set; } = [];

    /// <summary>A filter was set, changed or dropped.</summary>
    public Action? Changed { get; set; }

    protected override Node Render()
    {
        var all = Enum.GetValues<PrivacyFilter>();
        var chips = all.Where(f => Filters[f] != "").ToList();
        return new Div
        {
            Class = Ui.Join(Ui.CardClass, "flex min-h-[60px] flex-row items-center gap-2 px-4 py-3"),
            Role = Role.Group,
            AriaLabel = Loc.T("requests.filters"),
            Children =
            [
                Ui.Grow(chips.Count == 0
                    ? Ui.Text(Loc.T("requests.noFilters"), 13, Ink.Muted)
                    : Ui.Wrap(8, 8, [.. chips.Select(f => (Node?)Chip(f))])),
                Filters.Any ? Ui.Button(Loc.T("requests.clearFilters"), () => { Filters.ClearAll(); Done(); }, ButtonVariant.Ghost) : null,
                AddMenu(all),
            ],
        };
    }

    private Node AddMenu(IEnumerable<PrivacyFilter> all) => new Popover
    {
        Open = _adding,
        OpenChanged = open => { (_adding, _field) = (open, null); Refresh(); },
        Children =
        [
            new PopoverTrigger { Children = [Ui.Button(Loc.T("requests.addFilter"), null, icon: LucideIconKind.Plus)] },
            new PopoverContent
            {
                Align = PopperAlign.End,
                Class = "w-56 p-1",
                Children =
                [
                    new Div
                    {
                        Key = _field?.ToString() ?? "fields",
                        Role = Role.Menu,
                        AriaLabel = Loc.T("requests.addFilter"),
                        Class = "flex max-h-72 flex-col gap-0.5 overflow-y-auto",
                        Children = _field is { } field
                            ?
                            [
                                Entry("back", PrivacyEventFilters.Label(field).Text, LucideIconKind.ChevronLeft, null, () => { _field = null; Refresh(); }),
                                Ui.Divider("my-1"),
                                .. PrivacyEventFilters.Options(field, Clients, Categories).Where(o => o.Value != "")
                                    .Select(o => (Node?)Entry(o.Value, o.Label, null, Filters[field] == o.Value ? LucideIconKind.Check : null, () => { Filters.Set(field, o.Value); Done(); })),
                            ]
                            : [.. all.Select(f => (Node?)Entry(f.ToString(), PrivacyEventFilters.Label(f).Text, null, LucideIconKind.ChevronRight, () => { _field = f; Refresh(); }))],
                    },
                ],
            },
        ],
    };

    private static Div Entry(string key, string label, LucideIconKind? before, LucideIconKind? after, Action chosen) => new()
    {
        Key = key,
        Children =
        [
            Ui.Pressable(Ui.Row(8, before is { } b ? Ui.Icon(b, 14, Ink.Muted) : null, Ui.Grow(Ui.Text(label)), after is { } a ? Ui.Icon(a, 14, Ink.Muted) : null), chosen,
                "rounded-control px-2.5 py-1.5 hover:bg-surface-muted", label),
        ],
    };

    private Node Chip(PrivacyFilter filter)
    {
        var label = PrivacyEventFilters.Label(filter).Text;
        var value = Filters[filter];
        var options = PrivacyEventFilters.Options(filter, Clients, Categories);
        var shown = options.FirstOrDefault(o => o.Value == value).Label ?? value;
        return new Div
        {
            Key = filter.ToString(),
            Class = "flex max-w-full flex-row items-center rounded-control border border-border bg-surface-muted",
            Children =
            [
                new DropdownMenu
                {
                    Trigger = new ArcButton { Variant = ButtonVariant.Ghost, Size = ControlSize.Small, Children = [Ui.Text(label, 12, Ink.Secondary), Ui.Text(shown, 12, weight: Weight.Medium)] },
                    Items = [.. options.Where(o => o.Value != "").Select(o => new ArcMenuItem(Id: o.Value, Label: o.Label, Icon: o.Value == value ? Lucide.Document(LucideIconKind.Check) : null, OnClick: () => { Filters.Set(filter, o.Value); Done(); }))],
                },
                Ui.IconButton(LucideIconKind.X, $"{Loc.T("common.delete")} {label}", () => { Filters.Set(filter, ""); Done(); }, cls: "size-6"),
            ],
        };
    }

    private void Done()
    {
        (_adding, _field) = (false, null);
        Refresh();
        Changed?.Invoke();
    }
}
