using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using AwAUI.UI;

namespace Astra.Desktop.Components.Requests;

/// <summary>
/// The request-log filter bar (web <c>RequestFilters</c>): the model keyword search plus one multi-select per list filter, and a "clear filters" button
/// while any is set. The origin filter shows only once remote access has been used. The items share a line and wrap at the window's width.
/// </summary>
public sealed partial class RequestFilterBar : View
{
    /// <summary>The keyword.</summary>
    public string Model { get; set; } = "";

    /// <summary>The picks.</summary>
    public RequestFilterValues Filters { get; set; } = RequestFilterValues.Empty;

    /// <summary>Whether the origin filter is offered.</summary>
    public bool ShowOrigin { get; set; }

    /// <summary>What a filter offers (value, label).</summary>
    public Func<RequestFilterId, IEnumerable<(string Value, string Label)>> Options { get; set; } = _ => [];

    /// <summary>Changes when what <see cref="Options"/> answers did (the clients, tokens or providers arrived).</summary>
    public object? Stamp { get; set; }

    /// <summary>The keyword box, for the page's <c>find</c> command.</summary>
    public Ref<Element>? SearchBox { get; set; }

    /// <summary>The keyword changed (not debounced; the page debounces).</summary>
    public Action<string>? ModelChanged { get; set; }

    /// <summary>One filter's picks changed.</summary>
    public Action<RequestFilterId, IReadOnlyList<string>>? FilterChanged { get; set; }

    /// <summary>The "clear filters" button was pressed.</summary>
    public Action? Cleared { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var bar = new Div { Role = Role.Group, AriaLabel = Loc.T("requests.filters"), Class = "mb-3 flex flex-row flex-wrap items-center gap-2", Children = [Search()] };
        foreach (var id in RequestFilterCatalog.VisibleFields(RequestFilterCatalog.ShowOrigin(ShowOrigin, false, Filters))) bar.Children.Add(Pick(id));
        if (RequestFilterCatalog.HasFilters(Model, Filters))
            bar.Children.Add(Ui.Button(Loc.T("requests.clearFilters"), Cleared, ButtonVariant.Ghost, LucideIconKind.X, size: ControlSize.Medium));
        return bar;
    }

    private Node Search() => new Div
    {
        Class = "min-w-[220px] grow-[2] basis-[240px]",
        Children =
        [
            new ArcInput
            {
                Ref = SearchBox,
                Value = Model,
                ValueChanged = text => ModelChanged?.Invoke(text),
                Size = ControlSize.Medium,
                Placeholder = Loc.T("requests.searchModel"),
                Leading = Ui.Icon(LucideIconKind.Search, 16, Ink.Muted),
                Trailing = Model.Length == 0 ? null : Ui.IconButton(LucideIconKind.X, Loc.T("common.clearSearch"), () => ModelChanged?.Invoke(""), cls: "size-5"),
                Rest = Ui.Named(Loc.T("requests.searchModel")),
            },
        ],
    };

    private Node Pick(RequestFilterId id)
    {
        var options = Options(id).ToList();
        var picked = Filters.Get(id);
        return new Div
        {
            Key = id.ToString(),
            Class = "min-w-[144px] grow basis-[144px]",
            Children =
            [
                new MultiSelect
                {
                    Options = [.. options.Select(o => new SelectOption(o.Value, o.Label))],
                    // Picks the list does not offer (a link carried a token id that no longer exists) cannot be shown as chips; they still filter.
                    Values = [.. picked.Where(value => options.Any(o => o.Value == value))],
                    ValuesChanged = values => FilterChanged?.Invoke(id, values),
                    Placeholder = Loc.T(RequestFilterCatalog.PlaceholderKey(id)),
                    EmptyText = Loc.T("common.noResults"),
                    MaxVisibleChips = 2,
                    Rest = Ui.Named(Loc.T(RequestFilterCatalog.LabelKey(id))),
                },
            ],
        };
    }
}
