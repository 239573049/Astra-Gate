using System.ComponentModel;
using Astra.Api.Contracts;
using Astra.Desktop.Components.ProviderDetail;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.ProviderDetail;

/// <summary>
/// One provider's page (web <c>ProviderDetailPage</c>, route <c>/providers/:id</c>): the models tab, the accounts / API-key tab and the settings tab, with
/// "test connection" and the "more" menu (duplicate, template update, template switch, delete) in the header. The route parameter is the provider id.
/// </summary>
public sealed class ProviderDetailPage : PageViewModel
{
    private readonly PageContext _ctx;
    private ProviderTab _tab = ProviderTab.Models;

    /// <summary>Builds the page for the provider id in <paramref name="param"/>.</summary>
    public ProviderDetailPage(PageContext context, string? param) : base(AppRoute.ProviderDetail, param, context)
    {
        _ctx = context;
        Id = param ?? "";
        Api = new ProviderDetailApi(context.Queries, context.Api, Id);
        Observe(Api.Provider);
        Observe(Api.Models);
        Subscribe(Api.Provider, OnProvider);
    }

    /// <summary>The provider id.</summary>
    public string Id { get; }

    /// <summary>The settings tab holds edits that are not saved (it says so).</summary>
    internal bool SettingsDirty { get; set; }

    /// <inheritdoc />
    public override bool HoldsUnsavedWork => SettingsDirty;

    /// <summary>The page's queries and writes.</summary>
    public ProviderDetailApi Api { get; }

    /// <summary>The app context.</summary>
    public PageContext Ctx => _ctx;

    /// <summary>The selected tab.</summary>
    public ProviderTab Tab
    {
        get => _tab;
        set => SetProperty(ref _tab, value);
    }

    /// <summary>The provider once loaded.</summary>
    public ProviderDto? Provider => Api.Provider.Data;

    /// <inheritdoc />
    /// <remarks>The web shows an empty title while loading; the list's title stands in so the header always has one.</remarks>
    public override string Title => Api.Provider.HasData && !Api.Provider.IsError ? Api.Provider.Data!.Name : Loc.T("nav.providers");

    /// <inheritdoc />
    public override string? Subtitle => Api.Provider.HasData && !Api.Provider.IsError ? ProviderDetailLogic.Subtitle(Api.Provider.Data!) : null;

    /// <summary>web <c>navigate('/providers')</c>.</summary>
    public void Back() => _ctx.Navigator.Navigate("Providers");

    /// <summary>Duplicates the provider and opens the copy.</summary>
    public async Task DuplicateAsync()
    {
        ProviderDto? copy = null;
        if (await PdRun.TryAsync(_ctx, async () => copy = await Api.DuplicateAsync()) && copy is not null) _ctx.Navigator.Navigate("ProviderDetail", copy.Id);
    }

    /// <summary>
    /// Asks (naming the clients the server will unbind), then deletes the provider and returns to the list; a 409 (a client bound in the meantime) names
    /// the bound clients.
    /// </summary>
    public async Task DeleteAsync()
    {
        if (Provider is not { } p) return;
        if (!await _ctx.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("providers.deleteConfirm", ("name", p.Name)), ProviderDetailLogic.DeleteDetail(p), Loc.T("common.delete"), null, true))) return;
        try
        {
            await Api.DeleteAsync();
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            _ctx.Feedback.Error(ProviderDetailLogic.DeleteError(e));
            return;
        }
        _ctx.Feedback.Success(Loc.T("providers.deleted"));
        _ctx.Navigator.Navigate("Providers");
    }

    /// <inheritdoc />
    public override async Task WhenSettledAsync(CancellationToken ct = default)
    {
        // tabs and sheets start their own queries once they are shown: give them a few rounds
        for (var i = 0; i < 4; i++)
        {
            await _ctx.Queries.WhenIdleAsync(ct: ct);
            await Task.Delay(40, ct);
        }
    }

    private void OnProvider(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(Provider));
    }
}
