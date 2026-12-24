using System.ComponentModel;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Models;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Models;

/// <summary>
/// The model catalog page (web <c>ModelsPage</c>): a searchable, vendor-filterable list of the system models. The list is a server-side filtered query
/// whose search text is debounced by 250 ms; while a new filter loads the previous rows stay (react-query <c>placeholderData: prev</c>).
/// </summary>
public sealed class ModelsPage : PageViewModel
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly PageContext _ctx;
    private readonly Query<List<ModelDto>> _all;
    private Query<List<ModelDto>> _list;
    private IDisposable? _listToken;
    private ITimer? _timer;
    private bool _active;
    private string _search = "";
    private string _debounced = "";
    private string _vendor = "";

    /// <summary>Builds the page over the app context.</summary>
    public ModelsPage(PageContext context, string? param) : base(AppRoute.Models, param, context)
    {
        _ctx = context;
        _all = _list = ModelQueries.ListQuery(context.Queries, context.Api, null, null);
        Models = _all.Data;
        Observe(_all);
    }

    /// <summary>Raised when the menu's Find asks for the search box.</summary>
    public event Action? FindRequested;

    /// <summary>The search box's text (not yet debounced).</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (!SetProperty(ref _search, value)) return;
            _timer?.Dispose();
            _timer = _ctx.Queries.Time.CreateTimer(_ => _ctx.Queries.Dispatcher.Post(() => ApplyFilter(_search, _vendor)), null, Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The vendor filter ("" = all).</summary>
    public string Vendor
    {
        get => _vendor;
        set
        {
            if (SetProperty(ref _vendor, value)) ApplyFilter(_debounced, value);
        }
    }

    /// <summary>The rows to show: the current filter's, or the previous filter's while the new one loads; null before the first answer.</summary>
    public List<ModelDto>? Models { get; private set; }

    /// <summary>The list failed to load and there is nothing to show.</summary>
    public bool IsError => Models is null && _list.IsError;

    /// <summary>The failure's message.</summary>
    public string? ErrorText => _list.Error?.Message;

    /// <summary>Every vendor of the unfiltered catalog.</summary>
    public List<string> Vendors => ModelCatalog.Vendors(_all.Data);

    /// <summary>What was typed into "new model": kept while the page lives, except the id and name of a model that was created.</summary>
    public CreateModelDraft Draft { get; } = new();

    /// <summary>The catalog sync's preview and ticks: closing the sheet does not lose them.</summary>
    public SyncSession Sync { get; } = new();

    /// <inheritdoc />
    public override string? Subtitle => Models is { } m ? Loc.T("models.count", ("count", m.Count)) : null;

    /// <summary>The detail page of a model.</summary>
    public void Open(string id) => _ctx.Navigator.Navigate("ModelDetail", id);

    /// <inheritdoc />
    public override bool OnMenuCommand(string command)
    {
        if (command != MenuCommands.Find) return false;
        FindRequested?.Invoke();
        return true;
    }

    /// <inheritdoc />
    protected override void OnActivated()
    {
        // The shared queries outlive the page: listen only while it is shown, and catch up with what arrived meanwhile.
        _active = true;
        _all.PropertyChanged += OnAllChanged;
        Listen();
    }

    /// <inheritdoc />
    protected override void OnDeactivated()
    {
        _active = false;
        _all.PropertyChanged -= OnAllChanged;
        Unlisten();
        _timer?.Dispose();
        _timer = null;
    }

    private void ApplyFilter(string search, string vendor)
    {
        _debounced = search;
        var next = ModelQueries.ListQuery(_ctx.Queries, _ctx.Api, search, vendor);
        if (ReferenceEquals(next, _list)) return;
        Unlisten();
        _list = next;
        if (_active) Listen();
    }

    private void Listen()
    {
        _list.PropertyChanged += OnListChanged;
        _listToken ??= _list.Activate();
        OnListChanged(null, null);
    }

    private void Unlisten()
    {
        _list.PropertyChanged -= OnListChanged;
        _listToken?.Dispose();
        _listToken = null;
    }

    private void OnListChanged(object? sender, PropertyChangedEventArgs? e)
    {
        if (_list.HasData) Models = _list.Data;
        OnPropertyChanged(nameof(Models));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(Subtitle));
    }

    private void OnAllChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Query<List<ModelDto>>.Data)) OnPropertyChanged(nameof(Vendors));
    }
}
