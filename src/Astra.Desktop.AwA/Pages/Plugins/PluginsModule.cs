using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Plugins;

/// <summary>The Plugins route (<c>/plugins[/:tab]</c>): installed, market and runtime tabs.</summary>
public sealed class PluginsModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.Plugins, (ctx, param) => new PluginsPage(ctx, param), page => new PluginsView { Page = page });
}
