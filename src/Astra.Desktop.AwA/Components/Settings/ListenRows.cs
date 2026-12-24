using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Components.Settings;

/// <summary>
/// Settings › Gateway › Listen (web <c>ListenRows</c>), the rows of one group: listen on this machine only (127.0.0.1) or on the LAN (0.0.0.0). The address
/// goes to config.json and applies at the next start, so a pending change offers a restart of the service. LAN access needs an admin password: without
/// one, choosing it asks for the password first; only this machine may change it.
/// </summary>
public sealed partial class ListenRows : SettingsPart
{
    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var query = Use(Api.Listen);
        var auth = Use(Api.Auth);
        var label = Loc.T("settings.listen");
        if (query.Data is not { } s) return RowBuilder.Row(label, query.IsError ? ErrorText(query.Error!) : null, query.IsError ? null : Ui.Spinner());

        var fromOtherDevice = auth.Data?.Required == true;
        var controls = ListenLogic.ControlsVisible(s, fromOtherDevice);
        return Ui.Divided(
        [
            RowBuilder.Row(label, ListenLogic.DetailText(s, fromOtherDevice, isDesktop: true),
                controls && ListenLogic.RestartVisible(s, isDesktop: true) ? Ui.AsyncButton(Loc.T("settings.listen.restart"), RestartAsync) : null,
                controls ? Ui.Segmented([("local", Loc.T("settings.listen.local")), ("lan", Loc.T("settings.listen.lan"))], ListenLogic.ScopeOf(s.ConfiguredHost) == ListenScope.Local ? "local" : "lan",
                    v => Choose(s, v == "lan" ? ListenScope.Lan : ListenScope.Local), label) : null),
            .. s.NetworkUrls.Select(url => new SettingsRow { Key = url, Label = Loc.T("settings.listen.networkUrl"), Detail = $"{url}/v1", Trailing = [CopyIcon($"{url}/v1")] }),
            ListenLogic.PasswordRowVisible(s) ? new PasswordRows { Context = Context, Api = Api, PasswordSet = s.PasswordSet, HideChange = fromOtherDevice } : null,
        ]);
    }

    private async void Choose(ListenDto s, ListenScope next)
    {
        switch (ListenLogic.Choose(s, next))
        {
            case ListenLogic.Step.None:
                return;
            case ListenLogic.Step.AskPassword:
                if (await Overlays.ShowAsync(() => new ListenPasswordSheet { Context = Context, Api = Api }) is not true) return;
                break;
            case ListenLogic.Step.ConfirmLan:
                if (!await ConfirmAsync(Loc.T("settings.listen.lanConfirm"), Loc.T("settings.listen.lanDetail"), Loc.T("settings.listen.lanAction"))) return;
                break;
            case ListenLogic.Step.Save:
                break;
        }
        if (await TryAsync(() => Api.PutListenAsync(ListenLogic.HostFor(next))) is { } saved && ListenLogic.SavedNeedsRestartToast(saved)) Success(Loc.T("settings.listen.saved"));
    }

    private async Task RestartAsync()
    {
        var result = await Context.Host.RestartServiceAsync();
        if (!result.Ok)
        {
            Error(result.Error ?? Loc.T("common.error"));
            return;
        }
        Success(Loc.T("settings.listen.restarted"));
        Context.Queries.Invalidate();
    }
}

/// <summary>
/// Asked before LAN access when no admin password exists yet: sets it (twice, at least 8 characters; web <c>PasswordSheet</c>). Closes with true once the
/// password is stored; the caller then switches.
/// </summary>
public sealed partial class ListenPasswordSheet : SettingsPart
{
    private string _password = "";
    private string _repeat = "";
    private bool _saving;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var mismatch = ListenLogic.PasswordMismatch(_password, _repeat);
        return new Sheet
        {
            Title = Loc.T("settings.listen.passwordTitle"),
            Description = Loc.T("settings.listen.passwordDetail"),
            Width = 420,
            Body = Ui.Stack(12,
                Ui.Field(Loc.T("settings.remote.passwordNew"), new TextInput { Name = Loc.T("settings.remote.passwordNew"), Masked = true, AutoFocus = true, Submit = Submit, Changed = t => Type(ref _password, t) }),
                Ui.Field(Loc.T("settings.listen.passwordRepeat"), new TextInput { Name = Loc.T("settings.listen.passwordRepeat"), Masked = true, Invalid = mismatch, Submit = Submit, Changed = t => Type(ref _repeat, t) }),
                mismatch ? Ui.Note(Loc.T("settings.listen.passwordMismatch"), Ink.Danger) : null,
                Ui.Note(Loc.T("settings.listen.lanDetail"), Ink.Secondary)),
            Footer =
            [
                Ui.CancelButton(),
                Ui.Button(Loc.T("settings.listen.passwordAction"), Submit, ButtonVariant.Primary, loading: _saving, enabled: ListenLogic.PasswordValid(_password, _repeat), size: ControlSize.Medium),
            ],
        };
    }

    private void Type(ref string field, string text)
    {
        field = text;
        Refresh();
    }

    private async void Submit()
    {
        if (_saving || !ListenLogic.PasswordValid(_password, _repeat)) return;
        _saving = true;
        Refresh();
        var ok = await TryAsync(() => Api.SetAdminPasswordAsync(_password));
        _saving = false;
        Refresh();
        if (!ok) return;
        Success(Loc.T("settings.remote.passwordSaved"));
        CloseSheet(true);
    }
}
