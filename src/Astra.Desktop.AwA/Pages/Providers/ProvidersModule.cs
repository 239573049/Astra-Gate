using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;

namespace Astra.Desktop.Pages.Providers;

/// <summary>
/// The Providers list route (web <c>/providers</c>, ProvidersPage.tsx): the overview, provider cards or table, the add-provider wizard, the import and the
/// backup sheets.
/// </summary>
/// <param name="openTest">
/// What a card's test button opens over the page (<c>ProviderTestDialog.Opener</c>, of the provider detail package); null: the provider's detail
/// page, where testing also lives.
/// </param>
public sealed class ProvidersModule(Action<Overlays, PageContext, ProviderDto>? openTest = null) : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.Providers, (ctx, param) => new ProvidersViewModel(ctx, param, openTest), page => new ProvidersView { Page = page });
}

/// <summary>
/// The <see cref="ProvidersPrefs.Key"/> entry of the shell's prefs file: the list view and the charts switch are remembered in desktop-prefs.json (web:
/// localStorage). The app hands it to <see cref="ProvidersPrefs.Use"/> at startup; without it the choice lasts the session.
/// </summary>
public sealed class DesktopProvidersPrefs(DesktopPrefs prefs) : IProvidersPrefsStore
{
    /// <inheritdoc />
    public JsonNode? Get(string key) => prefs.GetExtra(key);

    /// <inheritdoc />
    public void Set(string key, JsonNode? value) => prefs.SetExtra(key, value);
}
