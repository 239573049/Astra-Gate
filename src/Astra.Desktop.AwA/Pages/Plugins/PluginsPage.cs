using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Plugins;

/// <summary>
/// The Plugins page (web <c>PluginsPage</c>): a <see cref="PluginsPageModel"/> that owns the tab, the queries and the actions. Magpie-compatible
/// plugins (<c>.plan/plugins.md</c>): what is installed, the market, and the runtime (Bun and the plugin host).
/// </summary>
public sealed class PluginsPage : PageViewModel
{
    /// <summary>Creates the page over the app context; <paramref name="param"/> is the tab (and a link's <c>?install=</c>).</summary>
    public PluginsPage(PageContext context, string? param) : base(AppRoute.Plugins, param, context)
    {
        Model = new PluginsPageModel(new PluginsApi(context.Api, context.Queries), context.Feedback, context.Navigator, context.Queries, PluginRoute.Parse(param), context.Host.OpenPathAsync);
        OnDispose(Model.Dispose);
    }

    /// <summary>What the page does apart from drawing.</summary>
    public PluginsPageModel Model { get; }

    /// <inheritdoc />
    public override string? Subtitle => Loc.T("plugins.subtitle");

    /// <inheritdoc />
    protected override void OnActivated() => Model.Activate();

    /// <inheritdoc />
    protected override void OnDeactivated() => Model.Deactivate();
}
