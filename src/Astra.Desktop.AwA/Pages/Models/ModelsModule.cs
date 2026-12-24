using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Models;

/// <summary>The model catalog (<c>/models</c>) and a model's detail page (its route parameter is the model id).</summary>
public sealed class ModelsModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
    {
        pages.Add(AppRoute.Models, (ctx, param) => new ModelsPage(ctx, param), page => new ModelsView { Page = page });
        pages.Add(AppRoute.ModelDetail, (ctx, param) => new ModelDetailPage(ctx, param), page => new ModelDetailView { Page = page });
    }
}
