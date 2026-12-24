using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Requests;

/// <summary>The request log route (<c>/requests</c>); the parameter carries the web's address filters.</summary>
public sealed class RequestsModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages) => pages.Add(AppRoute.Requests, (ctx, param) => new RequestsPageViewModel(ctx, param), page => new RequestsView { Page = page });
}
