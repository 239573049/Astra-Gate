using Astra.Desktop.Components.Kit;
using Astra.Desktop.Core.Overview;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TKCode.Arc.DesignTokens;

namespace Astra.Desktop.Components.Tokens;

/// <summary>
/// The overview's unified KPI band (web <c>OverviewPage</c> / <c>TokenDetailPage</c>): all 6 (or 5) metrics inside one Calm Flat
/// <see cref="CardPanel"/> separated by quiet hairlines, switching between 2 / 3 / wide columns at the web's 768 / 1280 breakpoints.
/// </summary>
public sealed class StatGrid : UserControl
{
    private readonly Grid _grid = new();
    private readonly List<Border> _cells = [];
    private readonly int _wide;
    private int _columns;

    /// <summary>A unified metric band of <paramref name="cards"/>; <paramref name="wideColumns"/> is the xl column count (6 on overview, 5 on token detail).</summary>
    public StatGrid(IReadOnlyList<StatCard> cards, int wideColumns)
    {
        _wide = wideColumns;
        foreach (var card in cards) _cells.Add(Cell(card));
        Content = new CardPanel(_grid);
        Layout(2);
    }

    /// <inheritdoc />
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Fit(TopLevel.GetTopLevel(this)?.ClientSize.Width ?? e.NewSize.Width);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Fit(TopLevel.GetTopLevel(this)?.ClientSize.Width ?? Bounds.Width);
    }

    private void Fit(double viewport)
    {
        var columns = viewport >= 1280 ? _wide : viewport >= 768 ? 3 : 2;
        if (_columns != columns) Layout(columns);
    }

    private void Layout(int columns)
    {
        _columns = columns;
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        var rows = (_cells.Count + columns - 1) / columns;
        for (var c = 0; c < columns; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        for (var r = 0; r < rows; r++) _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < _cells.Count; i++)
        {
            var col = i % columns;
            var row = i / columns;
            var cell = _cells[i];
            cell.BorderThickness = new Thickness(0, 0, col < columns - 1 ? 1 : 0, row < rows - 1 ? 1 : 0);
            Grid.SetColumn(cell, col);
            Grid.SetRow(cell, row);
            _grid.Children.Add(cell);
        }
    }

    /// <summary>One metric cell inside the unified band.</summary>
    private static Border Cell(StatCard card)
    {
        var label = KitStyle.Text(card.Label, ArcDesignTokenKind.TypeXS, ArcDesignTokenKind.TextSecondary);
        label.FontSize = KitStyle.Type12;
        var value = KitStyle.Text(card.Value, ArcDesignTokenKind.Type2XL, ArcDesignTokenKind.Foreground, FontWeight.SemiBold);
        value.FontSize = 21;
        value.Margin = new Thickness(0, 4, 0, 0);
        ToolTip.SetTip(value, card.Value);
        var context = KitStyle.Text(card.Context, ArcDesignTokenKind.TypeXS, ArcDesignTokenKind.TextMuted);
        context.FontSize = 11;
        context.Margin = new Thickness(0, 4, 0, 0);
        ToolTip.SetTip(context, card.Context);
        var cell = new Border
        {
            MinWidth = 0,
            Padding = new Thickness(16, 14),
            Child = new StackPanel { Children = { label, value, context } },
        };
        cell.Token(Border.BorderBrushProperty, ArcDesignTokenKind.Border);
        return cell;
    }

    /// <summary>One standalone stat tile (for callers outside <see cref="StatGrid"/>).</summary>
    public static Control Tile(StatCard card) => new CardPanel(Cell(card));
}
