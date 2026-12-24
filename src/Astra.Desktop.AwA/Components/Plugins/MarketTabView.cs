using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;

namespace Astra.Desktop.Components.Plugins;

/// <summary>
/// The market tab (web <c>MarketTab</c>): a search box and a kind filter over a grid of plugin cards — the community registry, or what a search of
/// the registry, npm and GitHub found — each with an Install button (which asks first) or the mark that it is installed.
/// </summary>
internal sealed partial class MarketTabView : View
{
    /// <summary>The page model.</summary>
    public PluginsPageModel Model { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached() => Watch(Model, nameof(PluginsPageModel.DebouncedQuery), nameof(PluginsPageModel.Kind));

    /// <inheritdoc />
    protected override Node Render()
    {
        Use(Model.Api.Plugins);
        var market = Use(Model.Api.Market);
        return Ui.Stack(16,
            new Div
            {
                Class = "flex min-w-0 flex-row flex-wrap items-center gap-3",
                Children =
                [
                    new Div
                    {
                        Class = "min-w-[220px] flex-1",
                        Children = [Ui.TextBox(Model.SearchText, v => Model.SearchText = v, name: Loc.T("plugins.searchPlaceholder"), placeholder: Loc.T("plugins.searchPlaceholder"), icon: LucideIconKind.Search, size: ControlSize.Medium)],
                    },
                    Model.Searching
                        ? null
                        : Ui.Segmented(PluginMarketLogic.Filters.Select(f => (f.ToString(), PluginMarketLogic.FilterText(market.Data, f))), Model.Kind.ToString(), v => Model.Kind = Enum.Parse<KindFilter>(v),
                            Loc.T("plugins.kindFilter")),
                ],
            },
            Model.Searching ? Search() : Registry(market.Data, market.IsError, market.Error),
            Ui.Note(Loc.T(Model.Searching ? "plugins.searchNote" : "plugins.marketNote"), cls: "ml-1"));
    }

    private Node Search()
    {
        var q = Use(Model.Api.Search(Model.DebouncedQuery));
        return q.Data switch
        {
            { Count: 0 } => Ui.Card(Ui.Empty(Loc.T("plugins.noResults"), icon: LucideIconKind.Puzzle), 24),
            { } found => Cards(found.Select(r => PluginMarketLogic.CardOf(r, Model.Installed))),
            null when q.IsError => Error(q.Error),
            null => Ui.Loading(3),
        };
    }

    private Node Registry(List<MarketListingDto>? market, bool failed, Exception? error)
    {
        if (market is null) return failed ? Error(error) : Ui.Loading(4);
        return Ui.Stack(16, failed ? Error(error) : null, Cards(PluginMarketLogic.Filter(market, Model.Kind).Select(l => PluginMarketLogic.CardOf(l, Loc.Language, Model.Installed))));
    }

    private static Node Error(Exception? error) => Ui.Alert(AlertTone.Danger, Loc.T("common.error"), PluginsPageModel.ErrorText(error));

    private Node Cards(IEnumerable<ListingCardModel> cards)
        => new Div { Class = "grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3", Children = [.. cards.Select(Card)] };

    private Node Card(ListingCardModel c) => new Div
    {
        Key = c.Key,
        Class = Ui.Join(Ui.CardClass, "flex min-w-0 flex-col gap-3 p-4"),
        Children =
        [
            new Div
            {
                Class = "flex min-w-0 flex-row gap-3",
                Children =
                [
                    PluginIconView.Create(c.Title, c.Icon, c.Kind),
                    new Div
                    {
                        Class = "flex min-w-0 flex-1 flex-col justify-center",
                        Children =
                        [
                            Ui.Tip(c.Title, Ui.Text(c.Title, 14, weight: Weight.Medium, cls: "leading-5")),
                            Ui.Tip(c.Subtitle, Ui.Text(c.Subtitle, 11, Ink.Muted, mono: true, cls: "leading-4")),
                        ],
                    },
                ],
            },
            new Div { Class = "line-clamp-2 min-h-[39px] text-[12px] leading-[19.5px] text-secondary", Children = [c.Detail ?? ""] },
            new Div
            {
                Class = "flex min-h-7 min-w-0 flex-row items-center gap-2",
                Children =
                [
                    new Div
                    {
                        Class = "flex min-w-0 flex-1 flex-row items-center gap-1 overflow-hidden",
                        Children = [.. c.Tags.Select(tag => new Div { Key = tag, Class = "shrink-0", Children = [Ui.Badge(tag)] })],
                    },
                    c.Installed
                        ? Ui.Row(4, Ui.Icon(LucideIconKind.Check, 14, Ink.Success), Ui.Text(Loc.T("plugins.installed"), 12, Ink.Success, cls: "shrink-0"))
                        : Ui.Button(Loc.T("plugins.install"), () => _ = Model.InstallAsync(c.InstallSpec, c.InstallSource), ButtonVariant.Primary),
                ],
            },
        ],
    };
}
