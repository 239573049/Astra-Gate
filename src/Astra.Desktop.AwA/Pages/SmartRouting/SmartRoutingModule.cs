using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.SmartRouting;

/// <summary>Smart routing (<c>/smart-routing</c>): the judge, the grades and the rules.</summary>
public sealed class SmartRoutingModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.SmartRouting, (ctx, param) => new SmartRoutingPage(ctx, param), page => new SmartRoutingView { Page = page });
}
