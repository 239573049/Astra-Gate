using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.Platform;
using AwAUI.UI;

namespace Astra.Desktop.Components.Requests;

/// <summary>A column of the request log: its header, its share of the width (px at the least), what it sorts by and its cell.</summary>
internal sealed record RequestColumn(string Key, string LabelKey, int Width, bool Numeric, Func<RequestRowViewModel, object?> Sort, Func<RequestRowViewModel, RequestTableContext, Node> Cell);

/// <summary>
/// The request log's table (web <c>RequestTable</c> of RequestsPage.tsx): twelve columns that share the card's width in proportion and scroll sideways
/// below 1444 px, a header that sorts, rows of at least 52 px that open the request. A row is its own view keyed by the request's id, so a live update
/// redraws that row alone; only the rows near the window have cells (<see cref="Near"/>), so a long log costs what is on screen.
/// </summary>
public sealed partial class RequestTable : View
{
    /// <summary>The columns' widths added up: narrower than this the table scrolls sideways.</summary>
    internal const int MinWidth = 1444;

    /// <summary>How far outside the window rows are still drawn, px.</summary>
    private const double Near = 700;

    private readonly Ref<Element> _frame = new();
    private readonly Dictionary<string, Ref<Element>> _rowElements = new(StringComparer.Ordinal);
    private readonly ScrollController _sideways = new();
    private ScrollController? _page;
    private List<RequestRowViewModel> _ordered = [];
    private string? _sortKey;
    private bool _descending;
    private int _first;
    private int _last = 40;

    /// <summary>The rows, in the server's order.</summary>
    public IReadOnlyList<RequestRowViewModel> Rows { get; set; } = [];

    /// <summary>What the cells need besides their row.</summary>
    public RequestTableContext Context { get; set; } = null!;

    /// <summary>Changes when something the cells read from <see cref="Context"/> did (the provider list arrived): every row is drawn again.</summary>
    public object? Stamp { get; set; }

    /// <summary>A row was clicked or opened from the keyboard.</summary>
    public Action<string>? Opened { get; set; }

    /// <summary>The rows as shown (sorted).</summary>
    internal IReadOnlyList<RequestRowViewModel> Displayed => _ordered;

    /// <summary>The column the table is sorted by, or null.</summary>
    internal RequestColumn? Sorted => RequestCells.Columns.FirstOrDefault(c => c.Key == _sortKey);

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        if (Root is not { } root) return;
        void Laid(UIRoot _) => FindNear();
        root.LayoutCompleted += Laid;
        OnDetach(() => root.LayoutCompleted -= Laid);
        OnDetach(() =>
        {
            if (_page is not null) _page.Scrolled -= OnPageScroll;
            _page = null;
        });
    }

    private void OnPageScroll(ScrollEvent e) => FindNear();

    // Which rows are within reach of the window.
    private void FindNear()
    {
        if (_frame.Current is not { IsAttached: true } frame) return;
        if (_page is null && frame.GetScrollContainer() is { } page)
        {
            _page = page;
            page.Scrolled += OnPageScroll;
        }
        var first = FirstBelow(-Near);
        var last = FirstBelow((Root?.ViewportSize.Height ?? 900) + Near);
        // In steps, so that scrolling a few pixels rebuilds nothing.
        first = first / 8 * 8;
        last = (last / 8 + 1) * 8;
        if (first == _first && last == _last) return;
        (_first, _last) = (first, last);
        Refresh();
    }

    // The first row that ends below y in the window: every row has its element (drawn or not), in order from top to bottom.
    private int FirstBelow(double y)
    {
        var (low, high) = (0, _ordered.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_rowElements.GetValueOrDefault(_ordered[middle].Id)?.Current is not { IsAttached: true } row || row.GetBoundingClientRect().Bottom >= y) high = middle;
            else low = middle + 1;
        }
        return low;
    }

    private void Sort(string key)
    {
        _descending = _sortKey == key && !_descending;
        _sortKey = key;
        Refresh();
    }

    /// <summary>A row's data changed: a sorted table may have to move it.</summary>
    internal void RowChanged()
    {
        if (Sorted is { } column && !TableSort.Order(Rows, column.Sort, _descending).SequenceEqual(_ordered)) Refresh();
    }

    /// <summary>Moves the keyboard focus to another row.</summary>
    internal void Focus(RequestRowViewModel from, int by, bool absolute = false)
    {
        if (_ordered.Count == 0) return;
        var index = Math.Clamp(absolute ? by : _ordered.IndexOf(from) + by, 0, _ordered.Count - 1);
        _rowElements.GetValueOrDefault(_ordered[index].Id)?.Current?.Focus(new FocusOptions { FocusVisible = true });
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        _ordered = TableSort.Order(Rows, Sorted?.Sort, _descending);
        foreach (var gone in _rowElements.Keys.Except(_ordered.Select(r => r.Id)).ToList()) _rowElements.Remove(gone);
        var table = new Div
        {
            Role = Role.Grid,
            AriaLabel = Loc.T("nav.requests"),
            Class = "relative w-full min-w-[1444px]",
            Children = [Band(), Header()],
        };
        for (var i = 0; i < _ordered.Count; i++)
        {
            var row = _ordered[i];
            if (!_rowElements.TryGetValue(row.Id, out var element)) _rowElements[row.Id] = element = new Ref<Element>();
            table.Children.Add(new RequestRowView
            {
                Key = row.Id, Row = row, Table = this, Context = Context, Stamp = Stamp, Element = element, IsLast = i == _ordered.Count - 1, IsNear = i >= _first && i < _last, Opened = Opened,
            });
        }
        if (_ordered.Count == 0) table.Children.Add(new Div { Class = "flex h-[120px] items-center justify-center text-[13px] text-muted", Children = [Loc.T("requests.empty")] });
        return new Div
        {
            Ref = _frame,
            Class = "min-w-0",
            Children =
            [
                new Div { Class = Ui.CardClass, Children = [new Div { Class = "overflow-x-auto overflow-y-hidden [scrollbar-width:none]", ScrollController = _sideways, Children = [table] }] },
                // Issue #19: the table's own bar would sit under the last row, a page below the window's edge; this one stays on screen.
                new SidewaysBar { Controller = _sideways },
            ],
        };
    }

    // Web .band: a still tint under the sorted column, header included.
    private Node? Band()
    {
        if (Sorted is not { } column) return null;
        var before = RequestCells.Columns.TakeWhile(c => c != column).Sum(c => c.Width);
        return new Div
        {
            Class = "pointer-events-none absolute inset-y-0 bg-surface-muted",
            Style = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"left:{100d * before / MinWidth:0.####}%;width:{100d * column.Width / MinWidth:0.####}%"),
        };
    }

    private Node Header()
    {
        var row = new Div { Role = Role.Row, Class = "relative grid h-[44px] border-b border-border", Style = RequestCells.Grid };
        foreach (var column in RequestCells.Columns)
        {
            var active = column.Key == _sortKey;
            var label = new Span { Class = "whitespace-nowrap", Children = [Loc.T(column.LabelKey)] };
            var arrow = new Div
            {
                Class = Ui.Join("flex shrink-0", active ? "text-foreground" : "opacity-0 group-hover:opacity-60 group-focus-visible:opacity-60", active && _descending ? "rotate-180" : null),
                Children = [Ui.Icon(LucideIconKind.ArrowUp, 16)],
            };
            var cell = new Button
            {
                Key = column.Key,
                AriaLabel = Loc.T(column.LabelKey),
                Class = Ui.Join(
                    "group flex min-w-0 cursor-pointer flex-row items-center gap-1.5 border-0 bg-transparent px-4 text-[13px] font-medium outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-focus-ring focus-visible:ring-inset",
                    active ? "text-foreground" : "text-muted", column.Numeric ? "justify-end" : "justify-start"),
                OnClick = _ => Sort(column.Key),
                // A right-aligned column leads with the arrow so that its label lines up with the digits below.
                Children = column.Numeric ? [arrow, label] : [label, arrow],
            };
            cell.Attributes["type"] = "button";
            cell.Attributes["aria-sort"] = !active ? "none" : _descending ? "descending" : "ascending";
            row.Children.Add(cell);
        }
        return row;
    }
}

/// <summary>One request of the table: redrawn when its view model takes a fresher copy.</summary>
public sealed partial class RequestRowView : View
{
    private double _height = 52;
    private RequestRowViewModel? _watched;

    /// <summary>The request.</summary>
    public RequestRowViewModel Row { get; set; } = null!;

    /// <summary>The table the row is in.</summary>
    public RequestTable Table { get; set; } = null!;

    /// <summary>What the cells need besides the row.</summary>
    public RequestTableContext Context { get; set; } = null!;

    /// <summary>See <see cref="RequestTable.Stamp"/>.</summary>
    public object? Stamp { get; set; }

    /// <summary>Where the table finds the row to focus it.</summary>
    public Ref<Element> Element { get; set; } = null!;

    /// <summary>No line under the last row.</summary>
    public bool IsLast { get; set; }

    /// <summary>Near the window: with cells. A row far from it only keeps its height.</summary>
    public bool IsNear { get; set; }

    /// <summary>Opens the request.</summary>
    public Action<string>? Opened { get; set; }

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        Follow(Row);
        OnDetach(() => Follow(null));
    }

    private void Follow(RequestRowViewModel? row)
    {
        if (_watched is not null) _watched.PropertyChanged -= RowChanged;
        _watched = row;
        if (row is not null) row.PropertyChanged += RowChanged;
    }

    private void RowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        Refresh();
        Table.RowChanged();
    }

    private void OnKey(KeyEvent e)
    {
        if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
        switch (e.Key)
        {
            case "Enter" or " ": Opened?.Invoke(Row.Id); break;
            case "ArrowDown": Table.Focus(Row, 1); break;
            case "ArrowUp": Table.Focus(Row, -1); break;
            case "Home": Table.Focus(Row, 0, absolute: true); break;
            case "End": Table.Focus(Row, int.MaxValue, absolute: true); break;
            default: return;
        }
        e.PreventDefault();
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        // The page made a new row for the same request (it left the list and came back).
        if (_watched is not null && !ReferenceEquals(_watched, Row)) Follow(Row);
        if (!IsNear && Element.Current is { IsAttached: true } shown && shown.ChildCount > 0) _height = shown.GetBoundingClientRect().Height;
        var line = new Div
        {
            Ref = Element,
            Role = Role.Row,
            TabIndex = 0,
            AriaLabel = Row.Model,
            Class = Ui.Join(
                "relative grid min-h-[52px] cursor-pointer items-center outline-none hover:bg-foreground/[0.03] focus-visible:ring-2 focus-visible:ring-focus-ring focus-visible:ring-inset",
                IsLast ? "border-b border-transparent" : "border-b border-border-subtle"),
            Style = IsNear ? RequestCells.Grid : $"{RequestCells.Grid};height:{KitStyle.Px(_height)}",
            OnClick = _ => Opened?.Invoke(Row.Id),
            OnKeyDown = OnKey,
        };
        if (!IsNear) return line;
        foreach (var column in RequestCells.Columns)
            line.Children.Add(new Div
            {
                Role = Role.Cell,
                // Text cells are cut inside their slot; numbers never wrap and spill to the left when wider (web: "316.2 tok/s").
                Class = column.Numeric ? "flex min-w-0 flex-row justify-end px-4 whitespace-nowrap" : "min-w-0 px-4",
                Children = [column.Cell(Row, Context)],
            });
        return line;
    }
}

/// <summary>Live "time since the request arrived" for a request still waiting on its first token (web <c>Elapsed</c>: a 200 ms clock).</summary>
public sealed partial class ElapsedText : View
{
    private IDisposable? _tick;

    /// <summary>When the request arrived.</summary>
    public DateTimeOffset Since { get; set; }

    /// <summary>The page's clock.</summary>
    public Core.Shell.IClock Clock { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        Tick();
        OnDetach(() => _tick?.Dispose());
    }

    private void Tick() => _tick = Root?.Clock?.Schedule(TimeSpan.FromMilliseconds(200), () =>
    {
        Refresh();
        Tick();
    });

    /// <inheritdoc />
    protected override Node Render() => Ui.Tip(Loc.T("requests.elapsed"), Ui.Text(RequestPresentation.Elapsed(Since, Clock.Now), 13, cls: "tabular-nums"));
}

/// <summary>
/// The sideways scroll bar of something taller than the window: always shown while its content is wider than its box, and kept at the bottom of the
/// visible page. Drag the thumb, or press beside it to jump there.
/// </summary>
public sealed partial class SidewaysBar : View
{
    private readonly Ref<Element> _track = new();
    private (double Left, double Width) _thumb;
    private double _grab = -1;

    /// <summary>The scrolling box.</summary>
    public ScrollController Controller { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var controller = Controller;
        void Scrolled(ScrollEvent e) => Follow();
        controller.Scrolled += Scrolled;
        OnDetach(() => controller.Scrolled -= Scrolled);
        if (Root is not { } root) return;
        void Laid(UIRoot _) => Follow();
        root.LayoutCompleted += Laid;
        OnDetach(() => root.LayoutCompleted -= Laid);
    }

    private void Follow()
    {
        var content = Controller.ContentSize.Width;
        var viewport = Controller.ViewportSize.Width;
        var thumb = content > viewport + 0.5 && content > 0 ? (Math.Round(100d * Controller.OffsetX / content, 2), Math.Round(100d * viewport / content, 2)) : default;
        if (thumb == _thumb) return;
        _thumb = thumb;
        Refresh();
    }

    private void Move(PointerEvent e)
    {
        if (_track.Current?.GetBoundingClientRect() is not { Width: > 0 } track) return;
        var share = (e.Position.X - track.Left) / track.Width;
        Controller.JumpTo(Math.Clamp((share - _grab) * Controller.ContentSize.Width, 0, Controller.MaxOffset.X), 0);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (_thumb.Width <= 0) return new Fragment();
        var bar = new Div
        {
            // Zero height in the page: the bar lies over the table's last pixels, like an overlay scroll bar.
            Class = "sticky bottom-3 z-10 mx-[3px] -mt-[13px] mb-[2px] h-[11px]",
            Ref = _track,
            OnPointerDown = e =>
            {
                var left = _thumb.Left / 100;
                var width = _thumb.Width / 100;
                var at = _track.Current?.GetBoundingClientRect() is { Width: > 0 } r ? (e.Position.X - r.Left) / r.Width : 0;
                _grab = at >= left && at <= left + width ? at - left : width / 2;
                e.CurrentTarget?.SetPointerCapture(e.PointerId);
                e.PreventDefault();
                Move(e);
            },
            OnPointerMove = e =>
            {
                if (_grab >= 0) Move(e);
            },
            OnPointerUp = e => _grab = -1,
            OnPointerCancel = _ => _grab = -1,
            Children =
            [
                new Div
                {
                    Class = "pointer-events-none absolute top-[3px] h-[5px] rounded-full bg-foreground/30",
                    Style = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"left:{_thumb.Left:0.##}%;width:{_thumb.Width:0.##}%"),
                },
            ],
        };
        bar.Attributes["data-slot"] = "sideways-bar";
        return bar;
    }
}
