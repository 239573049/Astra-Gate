using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.ProviderDetail;

/// <summary>The provider detail route (web <c>/providers/:id</c>); the Providers list opens it with <c>Navigator.Push("ProviderDetail", id)</c>.</summary>
public sealed class ProviderDetailModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.ProviderDetail, (ctx, param) => new ProviderDetailPage(ctx, param), page => new ProviderDetailView { Page = page });
}
