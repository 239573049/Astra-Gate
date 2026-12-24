using System.Globalization;
using AwAUI.UI;

namespace Astra.Desktop.Components.Clients;

/// <summary>One row of a <see cref="ReorderRows"/>: its key, what its grip is called, and the row, which is handed the grip to place.</summary>
public sealed record ReorderRow(string Id, string GripLabel, Func<Node, Node> Content);

/// <summary>
/// Rows inside a grouped card that reorder by dragging a grip (web: dnd-kit in <c>ProviderBindings</c>). Arc's <c>ReorderableList</c> draws every row as its own
/// floating card with a large handle and move buttons, which is not this look (rows separated by hairlines inside one card, a small grip glyph), so this does the
/// drag itself: pressing a row's grip and moving at least 4 px lifts the row (surface fill, shadow, follows the pointer) while the others slide out of its way;
/// releasing calls <see cref="Reordered"/> with the old and new index. With the grip focused, Up / Down move the row by one.
/// </summary>
public sealed partial class ReorderRows : View
{
    private const double ActivationDistance = 4;

    private readonly Dictionary<string, Ref<Element>> _refs = new(StringComparer.Ordinal);
    // The rows' places when the drag began: they move while it goes on.
    private readonly List<(double Center, double Height)> _places = [];
    private int _from = -1;
    private int _target = -1;
    private double _start;
    private double _offset;
    private bool _lifted;

    /// <summary>The rows, top to bottom.</summary>
    public IReadOnlyList<ReorderRow> Rows { get; set; } = [];

    /// <summary>When false the grips do nothing (a save is in flight, the client is not offered yet).</summary>
    public bool CanReorder { get; set; } = true;

    /// <summary>A row was dropped at another place: (from, to).</summary>
    public Action<int, int>? Reordered { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (_from >= Rows.Count) Reset();
        var list = new Div { Class = "flex min-w-0 flex-col" };
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            if (!_refs.TryGetValue(row.Id, out var element)) _refs[row.Id] = element = new Ref<Element>();
            var lifted = _lifted && i == _from;
            var shift = Shift(i);
            list.Children.Add(new Div
            {
                Key = row.Id,
                Ref = element,
                Class = Ui.Join("min-w-0 border-border", i > 0 ? "border-t" : null, lifted ? "relative z-10 bg-surface shadow-floating" : null),
                Style = shift == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"transform:translateY({shift:0.##}px)"),
                Children = [row.Content(Grip(i, row.GripLabel))],
            });
        }
        return list;
    }

    private Node Grip(int index, string label) => Ui.Tip(label, new Div
    {
        Class = CanReorder ? "flex cursor-ns-resize items-center rounded-[4px] py-1 outline-none focus-visible:ring-2 focus-visible:ring-focus-ring" : "flex items-center py-1 opacity-50",
        Style = "touch-action:none",
        TabIndex = 0,
        Role = Role.Button,
        AriaLabel = label,
        OnPointerDown = e => Press(index, e),
        OnPointerMove = Move,
        OnPointerUp = Release,
        OnPointerCancel = _ => Reset(),
        OnKeyDown = e =>
        {
            if (!CanReorder || e.Key is not ("ArrowUp" or "ArrowDown")) return;
            var to = e.Key == "ArrowUp" ? index - 1 : index + 1;
            if (to < 0 || to >= Rows.Count) return;
            e.PreventDefault();
            Reordered?.Invoke(index, to);
        },
        Children = [Ui.Icon(LucideIconKind.GripVertical, 14, Ink.Muted)],
    });

    // How far row i is moved: the lifted one follows the pointer, those between the old and the new slot make room.
    private double Shift(int i)
    {
        if (!_lifted) return 0;
        if (i == _from) return _offset;
        var height = _places[_from].Height;
        if (_target > _from && i > _from && i <= _target) return -height;
        return _target < _from && i >= _target && i < _from ? height : 0;
    }

    private void Press(int index, PointerEvent e)
    {
        if (!CanReorder || e.Button != AwAUI.Platform.PointerButtons.Left) return;
        _places.Clear();
        foreach (var row in Rows)
        {
            var box = _refs[row.Id].Current?.GetBoundingClientRect() ?? default;
            _places.Add((box.Y + box.Height / 2, box.Height));
        }
        (_from, _target, _start, _offset, _lifted) = (index, index, e.Position.Y, 0, false);
        e.CurrentTarget?.SetPointerCapture(e.PointerId);
    }

    private void Move(PointerEvent e)
    {
        if (_from < 0) return;
        _offset = e.Position.Y - _start;
        if (!_lifted && Math.Abs(_offset) < ActivationDistance) return;
        _lifted = true;
        // The drop slot: where the lifted row's centre lies among the other rows' centres.
        var center = _places[_from].Center + _offset;
        _target = _places.Where((p, i) => i != _from && p.Center < center).Count();
        Refresh();
    }

    private void Release(PointerEvent e)
    {
        var (from, to, lifted) = (_from, _target, _lifted);
        if (from < 0) return;
        e.CurrentTarget?.ReleasePointerCapture(e.PointerId);
        Reset();
        if (lifted && from != to) Reordered?.Invoke(from, to);
    }

    private void Reset()
    {
        (_from, _target, _lifted) = (-1, -1, false);
        Refresh();
    }
}
