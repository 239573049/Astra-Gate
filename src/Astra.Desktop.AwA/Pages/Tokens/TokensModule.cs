using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Tokens;

/// <summary>The Tokens route (web <c>TokensPage</c>) and a token's detail page (<c>/tokens/:id</c>).</summary>
public sealed class TokensModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
    {
        pages.Add(AppRoute.Tokens, (ctx, param) => new TokensPage(ctx, param), page => new TokensView { Page = page });
        pages.Add(AppRoute.TokenDetail, (ctx, param) => new TokenDetailPage(ctx, param), page => new TokenDetailView { Page = page });
    }
}
