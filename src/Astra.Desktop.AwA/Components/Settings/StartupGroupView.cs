using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;

namespace Astra.Desktop.Components.Settings;

/// <summary>
/// Settings › General › Start at login (web <c>StartupSettings</c>). The service row adds or removes the login entry <c>astra autostart</c> manages — a
/// LaunchAgent, a systemd user unit or a Run key value, written by the server — so the gateway comes up at login with no window; only the computer
/// running Astra may change it. The app row is the desktop's own login item: opened at login in the tray, it brings the service up too.
/// </summary>
public sealed partial class StartupGroupView : SettingsPart
{
    private LoginItemState? _login;
    private bool _busy;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var host = Context.Host;
        void Changed(LoginItemState state) => UiThread.Post(() => Show(state));
        host.LoginItemChanged += Changed;
        OnDetach(() => host.LoginItemChanged -= Changed);
        _ = LoadAsync();
        async Task LoadAsync() => Changed(await host.GetLoginItemAsync());
    }

    private void Show(LoginItemState state)
    {
        _login = state;
        Refresh();
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var query = Use(Api.Autostart);
        var service = query.Data;
        var app = Loc.T("settings.startup.app");
        var name = Loc.T("settings.startup.service");
        return RowBuilder.Group(Loc.T("settings.startup"),
            StartupLogic.MacFooter(service, hasLoginItem: _login is not null, isMac: Context.Host.Platform == "darwin") ? Loc.T("settings.startup.macFooter") : null,
            RowBuilder.Row(app, StartupLogic.AppDetail(_login).Text, _login is { } login ? Ui.Toggle(login.Enabled, ChangeApp, app, login.Supported && !_busy) : Ui.Spinner()),
            service is null
                ? RowBuilder.Row(name, query.IsError ? ErrorText(query.Error!) : null, query.IsError ? null : Ui.Spinner())
                : RowBuilder.Row(name, StartupLogic.ServiceDetail(service).Text, service.Supported ? Ui.Toggle(service.Enabled, ChangeService, name, service.CanChange && !_busy) : null));
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Refresh();
    }

    private async void ChangeApp(bool enabled)
    {
        SetBusy(true);
        await TryAsync(async () =>
        {
            _login = await Context.Host.SetLoginItemAsync(enabled);
            if (!StartupLogic.AppChangeSucceeded(_login, enabled)) Error(Loc.T("settings.startup.failed"));
        });
        SetBusy(false);
    }

    private async void ChangeService(bool enabled)
    {
        SetBusy(true);
        var saved = await TryAsync(() => Api.PutAutostartAsync(enabled));
        SetBusy(false);
        if (saved is { Enabled: true }) Success(Loc.T("settings.startup.saved"));
    }
}
