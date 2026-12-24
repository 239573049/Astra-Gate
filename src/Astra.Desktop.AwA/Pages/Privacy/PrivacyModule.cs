using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Privacy;

/// <summary>The privacy guard (<c>/privacy[/:tab]</c>).</summary>
public sealed class PrivacyModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.Privacy, (ctx, param) => new PrivacyPageViewModel(ctx, param), page => new PrivacyView { Page = page });
}
