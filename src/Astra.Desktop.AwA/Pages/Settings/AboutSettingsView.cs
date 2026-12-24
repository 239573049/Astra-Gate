using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Pages.Settings;

/// <summary>Settings › About: server and desktop versions, the update rows (auto check, preview channel, check / apply), logs and sign-out.</summary>
public sealed partial class AboutSettingsView : SettingsPart
{
    private bool _checking, _applying, _savingChannel;
    private string? _checkError;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        // The host's own check, when no surface has run one yet (the tray's background check normally has).
        if (Context.Host.LastUpdateCheck is null) _ = CheckHostAsync();
    }

    private async Task CheckHostAsync()
    {
        await Context.Host.CheckForUpdateAsync();
        Refresh();
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var version = Use(Api.Version).Data;
        var settings = Use(Api.Settings).Data;
        var status = Use(Api.Update).Data;
        var signedIn = Use(Api.Auth).Data?.Required == true;
        var host = Context.Host.LastUpdateCheck;
        var channel = UpdateLogic.Channel(settings, status);
        var autoCheck = Loc.T("settings.autoCheck");
        var preview = Loc.T("settings.previewUpdates");
        return RowBuilder.Group(Loc.T("settings.about"), null,
            RowBuilder.Row(Loc.T("settings.serverVersion"), version is null ? "—" : $"{version.Version} · API {version.ApiVersion}"),
            RowBuilder.Row(Loc.T("settings.desktopVersion"), UpdateLogic.DesktopVersionDetail(Context.Host.Version, version?.Version)),
            RowBuilder.Row(autoCheck, UpdateLogic.AutoCheckDetail(status)?.Text, Ui.Toggle(settings?.UpdateAutoCheck ?? status?.AutoCheck ?? true,
                on => _ = TryAsync(() => Api.PatchSettingsAsync(JsonPatch.Of(("updateAutoCheck", on)))), autoCheck)),
            RowBuilder.Hinted(preview, Loc.T("settings.previewUpdatesHint"), Ui.Toggle(channel == "preview", ChangeChannel, preview, channel is not null && !_savingChannel)),
            RowBuilder.Row(Loc.T("settings.checkUpdates"), UpdateLogic.CheckDetail(status, _checkError, canApply: true, Loc.Language, host),
                Ui.IconButton(LucideIconKind.RefreshCw, Loc.T("settings.checkUpdates"), () => _ = CheckAsync(), !_checking, loading: _checking),
                UpdateLogic.AvailableVersion(status, host) is null ? null
                    : Ui.IconButton(LucideIconKind.Download, Loc.T("settings.updateApply"), Apply, !_applying, loading: _applying)),
            new SettingsRow { Label = Loc.T("settings.logs"), Trailing = [Ui.Icon(LucideIconKind.FolderOpen, 16, Ink.Secondary)], OnPress = () => _ = Context.Host.RevealLogsAsync() },
            signedIn ? new SettingsRow { Label = Loc.T("settings.logout"), Trailing = [Ui.Icon(LucideIconKind.LogOut, 16, Ink.Secondary)], OnPress = () => _ = TryAsync(() => Api.LogoutAsync()) } : null);
    }

    private async void ChangeChannel(bool preview)
    {
        _savingChannel = true;
        Refresh();
        var saved = await TryAsync(() => Api.PatchSettingsAsync(JsonPatch.Of(("updateChannel", UpdateLogic.ChannelFor(preview)))));
        _savingChannel = false;
        Refresh();
        // Flips as soon as the setting is saved; the check for the new channel runs behind it (the check row shows its spinner).
        if (saved is not null) await CheckAsync();
    }

    private async Task CheckAsync()
    {
        _checking = true;
        _checkError = null;
        Refresh();
        try
        {
            var status = await Api.CheckUpdateAsync();
            // Then the host's own check: on a packaged app it is the app (with its server) that updates, not the server alone.
            await Context.Host.CheckForUpdateAsync();
            Toast(UpdateLogic.CheckToast(status, Context.Host.LastUpdateCheck));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _checkError = ErrorText(e);
            Error(_checkError);
        }
        finally
        {
            _checking = false;
            Refresh();
        }
    }

    private async void Apply()
    {
        if (_applying) return;
        _applying = true;
        Refresh();
        try
        {
            var outcome = await Context.Host.ApplyUpdateAsync();
            // The desktop's update card shows the progress and says "updated" / "restarting" itself.
            if (!UpdateLogic.ApplyShownByHost(outcome, Context.Host.ShowsUpdateProgress)) Success(UpdateLogic.ApplyToast(outcome).Text);
            if (UpdateLogic.ApplyRefreshes(outcome))
            {
                Context.Queries.Invalidate("version");
                Context.Queries.Invalidate("update");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The card shows the failure (with a retry) when the host has one.
            if (!Context.Host.ShowsUpdateProgress) Error(ErrorText(e));
        }
        finally
        {
            _applying = false;
            Refresh();
        }
    }
}
