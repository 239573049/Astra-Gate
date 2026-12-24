using System.ComponentModel;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;

namespace Astra.Desktop.Components.Kit;

/// <summary>
/// The base of the app's views: a component drawn from view models and queries rather than from its own signals. It rebuilds when something it
/// watches changes (<see cref="Watch(INotifyPropertyChanged, string[])"/>, <see cref="Use{T}(Query{T}, Func{T, object}?)"/>), when the language changes, and when
/// it asks to (<see cref="Refresh"/>); several changes before the next frame are one rebuild. Everything watched is released when it leaves the tree.
/// <para>Inputs are public settable properties and the class is <c>partial</c>: the generator then carries a parent's new values over to the
/// mounted instance. Give a view a <c>Key</c> when a different input means a different view.</para>
/// </summary>
public abstract partial class View : Component
{
    private readonly List<Action> _cleanup = [];
    private QueryObserver? _queries;
    private SheetEntry? _sheet;
    private bool _mounted;

    /// <summary>The view is in the tree: subscribe here (<see cref="Watch(INotifyPropertyChanged, string[])"/>, <see cref="OnDetach"/>).</summary>
    protected virtual void Attached() { }

    /// <summary>The view left the tree.</summary>
    protected virtual void Detached() { }

    /// <summary>What the view shows. Reads queries through <see cref="Use{T}(Query{T}, Func{T, object}?)"/>; changes no state.</summary>
    protected abstract Node Render();

    /// <summary>Rebuilds on the next frame; from any thread.</summary>
    public void Refresh()
    {
        if (UiThread.IsCurrent) Invalidate();
        else UiThread.Post(Invalidate);
    }

    /// <summary>What floats over this view's window: sheets, toasts, confirmations. Only while mounted.</summary>
    protected Overlays Overlays => Overlays.Of(Root ?? throw new InvalidOperationException("The view is not in a window."));

    /// <summary>Closes the sheet this view is in, with a result (null = dismissed).</summary>
    protected void CloseSheet(object? result = null) => _sheet?.Close(result);

    /// <summary>Runs an action the user asked for: a refusal of the server is shown as an error toast with its message. True when it succeeded.</summary>
    protected async Task<bool> GuardAsync(Func<Task> action, string? failure = null)
    {
        var overlays = Overlays;
        try
        {
            await action();
            return true;
        }
        catch (ApiException e)
        {
            overlays.Error(failure ?? Loc.T("common.error"), e.Message);
            return false;
        }
    }

    /// <summary><see cref="GuardAsync"/> for an event handler: started and not awaited.</summary>
    protected void Guard(Func<Task> action, string? failure = null) => _ = GuardAsync(action, failure);

    /// <summary>Opens a web address in the browser (or a file / folder address in its app).</summary>
    protected void OpenUrl(string url)
    {
        if (Platform.Launcher is { } launcher && Uri.TryCreate(url, UriKind.Absolute, out var uri)) _ = launcher.LaunchUriAsync(uri);
    }

    /// <summary>Rebuilds when <paramref name="source"/> reports one of <paramref name="names"/> (none = any property).</summary>
    protected void Watch(INotifyPropertyChanged source, params string[] names)
    {
        void Changed(object? sender, PropertyChangedEventArgs e)
        {
            if (names.Length == 0 || string.IsNullOrEmpty(e.PropertyName) || names.Contains(e.PropertyName)) Refresh();
        }
        source.PropertyChanged += Changed;
        _cleanup.Add(() => source.PropertyChanged -= Changed);
    }

    /// <summary>Runs <paramref name="cleanup"/> when the view leaves the tree.</summary>
    protected void OnDetach(Action cleanup) => _cleanup.Add(cleanup);

    /// <summary>
    /// Reads <paramref name="query"/> in this build (React's <c>useQuery</c>): while the view is shown the query is observed — fetched, polled — and a
    /// change of what was read rebuilds it. <paramref name="select"/> names the part of the data the view shows (compared by value); without it the
    /// data instance is compared. A query a build no longer reads is released.
    /// </summary>
    protected Query<T> Use<T>(Query<T> query, Func<T?, object?>? select = null)
    {
        _queries ??= new QueryObserver(Refresh) { Attached = _mounted };
        return _queries.Use(query, select);
    }

    /// <inheritdoc />
    protected sealed override Node Build()
    {
        _sheet = TryUse<SheetEntry>(out var sheet) ? sheet : null;
        _queries?.BeginPass();
        var node = Render();
        _queries?.EndPass();
        return node;
    }

    /// <inheritdoc />
    protected override void OnMount()
    {
        _mounted = true;
        Loc.LanguageChanged += Refresh;
        Attached();
        if (_queries is not null) _queries.Attached = true;
    }

    /// <inheritdoc />
    protected override void OnUnmount()
    {
        _mounted = false;
        Loc.LanguageChanged -= Refresh;
        if (_queries is not null) _queries.Attached = false;
        foreach (var cleanup in _cleanup) cleanup();
        _cleanup.Clear();
        Detached();
    }
}

/// <summary>A piece of a view that rebuilds alone when one query changes (web: a component with its own <c>useQuery</c>).</summary>
public sealed partial class QueryHost<T> : View
{
    /// <summary>The query.</summary>
    public Query<T>? Query { get; set; }

    /// <summary>Draws the query's current state (loading, data, error).</summary>
    public Func<Query<T>, Node?>? Content { get; set; }

    // A delegate compares equal by method and target, so content that reads the parent's fields would keep its old picture: a parent's rebuild always rebuilds it.
    /// <inheritdoc />
    protected override bool PropsEqual(Component other) => false;

    /// <inheritdoc />
    protected override Node Render() => Query is { } query && Content?.Invoke(Use(query, _ => (query.Data, query.IsFetching))) is { } node ? node : new Fragment();
}

/// <summary>The queries one view reads: observed while read, released when a build stops reading them (see <see cref="View"/>).</summary>
internal sealed class QueryObserver(Action changed)
{
    private readonly Dictionary<QueryBase, IDisposable> _active = [];
    private readonly Dictionary<QueryBase, (Func<IDisposable> Activate, Func<Reading> Now, Reading Read)> _read = [];
    private readonly HashSet<QueryBase> _used = [];
    private bool _attached;

    /// <summary>Whether the view is in the tree. A build before that only notes what it read; attaching starts observing it.</summary>
    public bool Attached
    {
        get => _attached;
        set
        {
            _attached = value;
            if (value)
            {
                foreach (var query in _read.Keys.ToList()) Observe(query);
            }
            else
            {
                foreach (var query in _active.Keys.ToList()) Release(query);
                _read.Clear();
            }
        }
    }

    public void BeginPass() => _used.Clear();

    public Query<T> Use<T>(Query<T> query, Func<T?, object?>? select)
    {
        _used.Add(query);
        Reading Now() => new(query.HasData, query.IsError, select is null ? query.Data : select(query.Data));
        _read[query] = (query.Activate, Now, Now());
        if (_attached) Observe(query);
        return query;
    }

    public void EndPass()
    {
        foreach (var query in _read.Keys.Where(q => !_used.Contains(q)).ToList())
        {
            _read.Remove(query);
            if (_active.ContainsKey(query)) Release(query);
        }
    }

    private void Observe(QueryBase query)
    {
        if (_active.ContainsKey(query)) return;
        query.PropertyChanged += OnChanged;
        _active[query] = _read[query].Activate();
    }

    private void Release(QueryBase query)
    {
        query.PropertyChanged -= OnChanged;
        _active[query].Dispose();
        _active.Remove(query);
    }

    // A poll that brings the same answer, or one that only changes what the view does not show, rebuilds nothing (issue #16).
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is QueryBase query && _read.TryGetValue(query, out var read) && read.Now().Equals(read.Read)) return;
        changed();
    }

    private readonly record struct Reading(bool HasData, bool IsError, object? Data);
}
