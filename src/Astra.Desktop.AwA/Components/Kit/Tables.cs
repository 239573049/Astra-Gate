using System.Globalization;
using Astra.Desktop.Core.Overview;

namespace Astra.Desktop.Components.Kit;

/// <summary>
/// One column of <see cref="Ui.Table"/>: <paramref name="Value"/> is what it sorts by (a number sorts as a number, a time as a time);
/// <paramref name="Text"/> is what it shows (default: the value) unless <paramref name="Cell"/> draws the cell itself. <paramref name="Width"/> is a CSS width.
/// </summary>
public sealed record Column<T>(
    string Header, string Key, Func<T, object?> Value, Func<T, string?>? Text = null, Func<T, Node?>? Cell = null, string? Width = null, bool Numeric = false, bool Sortable = true);

public static partial class Ui
{
    /// <summary>
    /// A sortable table on a card (web <c>SortableDataTable</c>). <paramref name="rowKey"/> keeps a row's identity across refreshes; <paramref name="sortKey"/>
    /// sorts it at first; <paramref name="pressed"/> makes rows open something.
    /// </summary>
    public static Node Table<T>(
        string caption, IEnumerable<T> rows, Func<T, string> rowKey, IReadOnlyList<Column<T>> columns, string? empty = null, string? sortKey = null, bool descending = false,
        Action<T>? pressed = null, TableDensity density = TableDensity.Default, string? cls = null)
    {
        var items = rows.ToList();
        return new Table
        {
            Caption = caption,
            Columns = [.. columns.Select(c => new TableColumn(c.Header, c.Key, AlignRight: c.Numeric, Sortable: c.Sortable, Width: c.Width, IsNumeric: c.Numeric))],
            Rows =
            [
                .. items.Select(row => new TableRow(rowKey(row),
                    columns.ToDictionary(c => c.Key, c => SortText(c.Value(row))),
                    columns.ToDictionary(c => c.Key, c => c.Cell?.Invoke(row) ?? Text(c.Text is null ? SortText(c.Value(row)) : c.Text(row), 13, cls: c.Numeric ? "tabular-nums" : null)))),
            ],
            DefaultSortKey = sortKey,
            DefaultSortDirection = descending ? TableSortDirection.Descending : TableSortDirection.Ascending,
            EmptyText = empty ?? "",
            Density = density,
            Virtualize = false,
            SelectedIndexChanged = pressed is null ? null : i => pressed(items[i]),
            Class = cls,
        };
    }

    private static string SortText(object? value) => value switch
    {
        null => "",
        DateTimeOffset at => at.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>
    /// The metric band of the overview and the token page: every figure in one card, separated by hairlines, in 2 / 3 / <paramref name="wide"/> (5 or 6)
    /// columns at the web's breakpoints.
    /// </summary>
    public static Node Stats(IEnumerable<StatCard> cards, int wide = 6) => new Div
    {
        Class = CardClass,
        Children =
        [
            // The cells' own right and bottom lines overlap the card's edge at the end of a row, so no line is drawn twice.
            new Div
            {
                Class = Join("-mr-px -mb-px grid grid-cols-2 md:grid-cols-3", wide == 5 ? "xl:grid-cols-5" : "xl:grid-cols-6"),
                Children =
                [
                    .. cards.Select(card => new Div
                    {
                        Key = card.Label,
                        Class = "min-w-0 border-r border-b border-border px-4 py-3.5",
                        Children =
                        [
                            Text(card.Label, 12, Ink.Secondary),
                            // A tooltip's own wrapper is inline: the lines need a block each.
                            new Div { Class = "mt-1 flex min-w-0", Children = [Tip(card.Value, Text(card.Value, 21, weight: Weight.SemiBold, cls: "tabular-nums"))] },
                            new Div { Class = "mt-1 flex min-w-0", Children = [Tip(card.Context, Text(card.Context, 11, Ink.Muted))] },
                        ],
                    }),
                ],
            },
        ],
    };
}
