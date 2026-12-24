using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Overview;

/// <summary>
/// The dashboard (web <c>OverviewPage</c>): a client filter, a token filter and a range selector over an activity heatmap, six number cards, a usage trend and
/// a breakdown table of recent requests, providers, models and tokens. The page owns the filters; every section reads the query of the current filters,
/// so changing a filter swaps queries instead of refilling data. The data shaping lives in <c>Astra.Desktop.Core.Overview</c>.
/// </summary>
public sealed class OverviewPage : PageViewModel
{
    /// <summary>The recent-requests table shows this many rows (web <c>pageSize: 20</c>).</summary>
    public const int RecentRows = 20;

    /// <summary>The heatmap's own window in days, whatever the range selector says (web <c>ACTIVITY_DAYS</c>).</summary>
    public const int ActivityDays = 365;

    private readonly PageContext _ctx;
    private readonly StatsQueries _stats;
    private readonly Dictionary<QueryBase, Func<bool>> _statsQueries = [];
    private string _range = StatsRange.Today;
    private string? _client;
    private string _token = "";
    private TrendMeasure _measure = TrendMeasure.Requests;
    private string _section = "requests";
    private Query<DailyBillDto>? _bill;

    /// <summary>Creates the page over the app context.</summary>
    public OverviewPage(PageContext context, string? param) : base(AppRoute.Overview, param, context)
    {
        _ctx = context;
        _stats = new StatsQueries(context.Api, context.Queries, Now.OffsetMinutes);
        Observe(context.Tokens.Tokens);
        Observe(context.Settings.Settings);
        Clients = new ListQueries(context.Api, context.Queries).Clients();
        Observe(Clients);
    }

    /// <summary>Toasts (the bill sheet's copy / save outcome).</summary>
    public IFeedback Feedback => _ctx.Feedback;

    /// <summary>The page's wall clock in the user's zone (the page clock; the visual tests freeze it).</summary>
    public LocalTime Now => LocalTime.Of(_ctx.Clock);

    /// <summary>The clients (the filter offers the installed ones).</summary>
    public Query<List<ClientInfoDto>> Clients { get; }

    /// <summary>The tokens (the token filter's options).</summary>
    public Query<List<TokenDto>> Tokens => _ctx.Tokens.Tokens;

    /// <summary>The server settings (the gateway address shown in the "no requests yet" state).</summary>
    public Query<SettingsDto> Settings => _ctx.Settings.Settings;

    /// <summary>today | 7d | 30d | 90d.</summary>
    public string Range
    {
        get => _range;
        set => SetProperty(ref _range, value);
    }

    /// <summary>The selected client kind, null for all.</summary>
    public string? ClientKind
    {
        get => _client;
        set => SetProperty(ref _client, value);
    }

    /// <summary>The selected token id, "" for all.</summary>
    public string Token
    {
        get => _token;
        set => SetProperty(ref _token, value);
    }

    /// <summary>The token id as the API takes it: null for all.</summary>
    public string? TokenId => _token.Length == 0 ? null : _token;

    /// <summary>The plotted measure.</summary>
    public TrendMeasure Measure
    {
        get => _measure;
        set => SetProperty(ref _measure, value);
    }

    /// <summary>The breakdown tab: requests | providers | models | tokens.</summary>
    public string Section
    {
        get => _section;
        set => SetProperty(ref _section, value);
    }

    /// <summary>The name of the selected token for the empty state (falls back to its id).</summary>
    public string TokenName => Tokens.Data?.FirstOrDefault(t => t.Id == TokenId)?.Name ?? TokenId ?? "";

    /// <summary>The refresh button / menu command: stats and request lists are fetched again (web <c>invalidateQueries</c> ['stats'] and ['requests']).</summary>
    public void Refresh()
    {
        _ctx.Queries.Invalidate("stats");
        _ctx.Queries.Invalidate("requests");
    }

    /// <summary>Opens the request log (the "view all" link).</summary>
    public void OpenRequests() => _ctx.Navigator.Navigate(nameof(AppRoute.Requests));

    /// <summary>The bill sheet was asked for.</summary>
    public event Action? BillRequested;

    /// <summary>
    /// Opens today's bill (web <c>DailyBillSheet</c>): the bill is fetched again (web <c>staleTime: 0</c>); <paramref name="style"/> picks a style first, else
    /// the remembered one shows.
    /// </summary>
    public void OpenBill(string? style = null)
    {
        if (style is not null) BillPrefs.Style = style;
        Bill().Invalidate();
        BillRequested?.Invoke();
    }

    /// <summary>A request's detail was asked for.</summary>
    public event Action<string>? RequestRequested;

    /// <summary>
    /// A recent-requests row: the request's detail opens in a sheet over the dashboard (web <c>RequestDetailSheet</c> inside <c>Breakdown</c>), not in the
    /// request log.
    /// </summary>
    public void OpenRequest(string id) => RequestRequested?.Invoke(id);

    /// <summary>Whether a stats query is fetching (web <c>useIsFetching(['stats'])</c>: the refresh icon turns).</summary>
    public bool IsFetching { get; private set; }

    /// <summary><see cref="IsFetching"/> changed. Not a property change: only the refresh button follows it, not the whole page.</summary>
    public event Action? FetchingChanged;

    /// <summary>Today's bill in the user's zone; a stats query, so the refresh button refetches it and its icon turns while it loads.</summary>
    public Query<DailyBillDto> Bill() => _bill ??= Track(_stats.DailyBill());

    /// <summary>The summary of the current filters.</summary>
    public Query<StatsSummaryDto> Summary() => Track(_stats.Summary(_range, _client, TokenId));

    /// <summary>The per-provider series (the chart sums it; the provider tab reuses it).</summary>
    public Query<List<TimeseriesPointDto>> ByProvider() => Track(_stats.Timeseries(_range, StatsRange.GroupBy(_range), "provider", _client, TokenId));

    /// <summary>The per-token series of the tokens tab.</summary>
    public Query<List<TimeseriesPointDto>> ByToken() => Track(_stats.Timeseries(_range, StatsRange.GroupBy(_range), "token", _client, TokenId));

    /// <summary>The heatmap's year of daily counts.</summary>
    public Query<List<DailyActivityDto>> Activity() => Track(_stats.Activity(ActivityDays, _client, TokenId));

    /// <summary>The top models.</summary>
    public Query<List<TopModelDto>> TopModels() => Track(_stats.TopModels(_range, _client, 20, TokenId));

    /// <summary>The latest requests of the current filters (<c>from</c> = the range's start).</summary>
    public Query<RequestPageDto> Requests()
    {
        var now = Now;
        // The range's local midnight as an instant (web: rangeStart(range)?.toISOString()).
        var from = StatsMath.RangeStart(_range, now) is { } start
            ? new DateTimeOffset(start, TimeSpan.FromMinutes(now.OffsetMinutes)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)
            : null;
        return _stats.Requests(new RequestListQuery(_client, TokenId, from, 1, RecentRows));
    }

    /// <inheritdoc />
    public override async Task WhenSettledAsync(CancellationToken ct = default)
    {
        // Sections create their dependent queries as data arrives: wait until a quiet moment survives a couple of turns.
        for (var i = 0; i < 3; i++)
        {
            await _ctx.Queries.WhenIdleAsync(ct: ct);
            await Task.Delay(40, ct);
        }
    }

    /// <summary>Follows a stats query's fetching state for the refresh icon; the page's stats queries are the web's ['stats'] prefix.</summary>
    private Query<T> Track<T>(Query<T> query)
    {
        if (!_statsQueries.TryAdd(query, () => query.IsFetching)) return query;
        Subscribe(query, (_, e) =>
        {
            if (e.PropertyName == nameof(Query<T>.IsFetching)) UiThread.Post(UpdateFetching);
        });
        // Later, not now: a query is first asked for while a view is being built.
        UiThread.Post(UpdateFetching);
        return query;
    }

    private void UpdateFetching()
    {
        var fetching = _statsQueries.Values.Any(f => f());
        if (fetching == IsFetching) return;
        IsFetching = fetching;
        FetchingChanged?.Invoke();
    }
}
