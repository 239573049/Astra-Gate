using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Settings;

/// <summary>The Settings area (web SettingsPage, route /settings[/:tab]).</summary>
public sealed class SettingsModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.Settings,
            (ctx, param) => new SettingsPageViewModel(ctx, param, new AppAppearance(ctx.Host, AppServices.Current.Theme, AppServices.Current.Prefs)),
            page => new SettingsView { Page = page });
}
