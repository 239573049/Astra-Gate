using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.PluginUi;

/// <summary>A v2 plugin's page (ui.pages): route <see cref="AppRoute.PluginPage"/>, param "plugin/page[/rest][?query]".</summary>
public sealed class PluginPageModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.PluginPage, (ctx, param) => new PluginPage(ctx, param), page => new PluginPageView { Page = page });
}

/// <summary>Which page and route a plugin page's param names, and the page's title.</summary>
public sealed class PluginPage : PageViewModel
{
    /// <summary>Reads <paramref name="param"/>.</summary>
    public PluginPage(PageContext context, string? param) : base(AppRoute.PluginPage, param, context)
    {
        var parts = (param ?? "").Split('?', 2);
        var segments = parts[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        Plugin = segments.Length > 0 ? segments[0] : "";
        PageId = segments.Length > 1 ? segments[1] : "";
        Rest = string.Join('/', segments.Skip(2));
        foreach (var pair in parts.Length > 1 ? parts[1].Split('&', StringSplitOptions.RemoveEmptyEntries) : [])
        {
            var kv = pair.Split('=', 2);
            Query[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
        }
    }

    /// <summary>The plugin's id.</summary>
    public string Plugin { get; }

    /// <summary>The page's id in its manifest.</summary>
    public string PageId { get; }

    /// <summary>The rest of the path, matched against the page's routes.</summary>
    public string Rest { get; }

    /// <summary>The query, handed to the view.</summary>
    public JsonObject Query { get; } = [];

    /// <summary>The page's own title once the plugin list is in; before that (or for a page that went away) its id, then "plugin pages".</summary>
    public override string Title => Contribution?.Title ?? (PageId.Length > 0 ? PageId : Loc.T("pluginUi.pages"));

    /// <inheritdoc />
    public override string? Subtitle => Plugin;

    private Api.Contracts.PluginV2PageDto? Contribution => PluginShell.Api?.List.Data?.Contributions.Pages.FirstOrDefault(p => p.Plugin == Plugin && p.Id == PageId);

    /// <summary>The view and its params: the first route whose pattern matches the rest of the path.</summary>
    public (string View, JsonObject Params)? ResolveView()
    {
        foreach (var route in Contribution?.Routes ?? [])
            if (Match(route.Path, Rest) is { } bound)
            {
                bound["path"] = Rest;
                return (route.View, bound);
            }
        return null;
    }

    /// <summary>"rules/:id" against "rules/42" → { id: "42" }; null when it doesn't match.</summary>
    public static JsonObject? Match(string pattern, string rest)
    {
        var want = pattern.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var have = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (want.Length != have.Length) return null;
        var bound = new JsonObject();
        for (var i = 0; i < want.Length; i++)
        {
            if (want[i].StartsWith(':')) bound[want[i][1..]] = Uri.UnescapeDataString(have[i]);
            else if (want[i] != have[i]) return null;
        }
        return bound;
    }
}

/// <summary>The page's view, once the plugin list says which one the route is. It keeps its session when the list is read again.</summary>
public sealed partial class PluginPageView : PageView<PluginPage>
{
    private (string View, JsonObject Params)? _route;

    /// <inheritdoc />
    protected override Node Body()
    {
        if (PluginShell.Api is not { } api) return Ui.Spinner();
        var ready = Use(api.List).Data is not null;
        _route ??= ready ? Page.ResolveView() : null;
        if (_route is not { } route) return ready ? Ui.Note(Loc.T("pluginUi.notFound")) : Ui.Spinner();
        return new PluginViewHost { Target = new ViewTarget(Page.Plugin, route.View, route.Params, Page.Query), Closed = _ => Page.Context?.Navigator.GoBack() };
    }
}
