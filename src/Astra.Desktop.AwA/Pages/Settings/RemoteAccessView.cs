using Astra.Api.Contracts;
using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// Settings › Remote access (web <c>RemoteAccessSettings</c>): a Cloudflare Tunnel Astra runs (cloudflared as a child process). The switch with its state,
/// address and anything blocking it; how it connects (a temporary address or the user's own tunnel); what remote requests reach; where cloudflared comes
/// from; and cloudflared's own output. The status is polled (1.5 s while it comes up, 15 s while it runs); what is typed survives the polls.
/// </summary>
public sealed partial class RemoteAccessView : SettingsPart
{
    private TunnelStatusDto? _seen;
    private string _token = "", _hostname = "", _baseUrl = "", _path = "";
    // The download source picked but not saved yet: "custom" shows the address field first, they are saved together.
    private string? _pickedSource;
    private bool _toggling, _updating, _choosing, _detecting;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>Whether the "anyone with the address can reach your gateway" warning was accepted.</summary>
    public RemoteAckStore Acknowledged { get; set; } = RemoteAckStore.Shared;

    // This page itself was opened through the tunnel.
    private bool Remote => Api.Auth.Data?.Remote == true;

    /// <inheritdoc />
    protected override Node Render()
    {
        var query = Use(Api.Tunnel);
        Use(Api.Auth);
        if (query.Data is not { } s) return query.IsError ? Ui.ErrorText(ErrorText(query.Error!)) : Waiting();
        if (!s.Supported) return Ui.Alert(AlertTone.Info, Loc.T("settings.remote.unsupported"), Loc.T("settings.remote.unsupportedDetail"));
        // Fields take the server's value only when it changed there; what is typed stays.
        if (_seen?.Hostname != s.Hostname) _hostname = s.Hostname ?? "";
        if (_seen?.Download.DownloadBaseUrl != s.Download.DownloadBaseUrl) _baseUrl = s.Download.DownloadBaseUrl ?? "";
        _seen = s;
        return new Fragment { Children = [Status(s), Mode(s), Scope(s), Cloudflared(s), Log(s)] };
    }

    private void Set(Action change)
    {
        change();
        Refresh();
    }

    // ---- status

    private Node Status(TunnelStatusDto s)
    {
        var why = TunnelLogic.BlockerText(s);
        var state = TunnelLogic.StateText(s, Context.Clock.Now, Loc.Language).Text + (TunnelLogic.ProgressPercent(s) is { } percent ? $" {percent}%" : "");
        var url = s.Enabled && !string.IsNullOrEmpty(s.PublicUrl) ? s.PublicUrl : null;
        return RowBuilder.Group(Loc.T("settings.remote.status"), Loc.T("settings.remote.statusFooter"),
            new SettingsRow
            {
                Label = Loc.T("settings.remote.enable"),
                DetailNode = new Div
                {
                    Class = "flex",
                    Children = [Ui.Tip(s.ConnectedAt is { } at ? SettingsFormat.DateTime(at, Loc.Language) : null, Ui.Row(6, Ui.Dot(TunnelLogic.Tone(s)), Ui.Text(state, 11, Ink.Secondary)))],
                },
                Trailing = [Ui.Toggle(s.Enabled, on => Toggle(on), Loc.T("settings.remote.enable"), !_toggling && (s.Enabled || why is null))],
            },
            s.Enabled ? null
                : why is not null ? RowBuilder.NoteLine(why, Ink.Warning)
                : TunnelLogic.CloudflaredNote(s) is { } note ? RowBuilder.NoteLine(note.Text) : null,
            url is null ? null : new SettingsRow
            {
                Label = Loc.T("settings.remote.publicUrl"),
                DetailNode = Ui.Selectable($"{url}/v1", 11, Ink.Secondary, mono: true, wrap: false),
                Trailing =
                [
                    Ui.Menu(Loc.T("settings.remote.copyMenu"), LucideIconKind.Copy, TunnelLogic.CopyChoices(url).Select(c =>
                        new MenuItem(Loc.T(c.LabelKey), null, () => Copy(c.Value), SeparatorBefore: c.LabelKey.EndsWith(".key", StringComparison.Ordinal)))),
                    Ui.IconButton(LucideIconKind.ExternalLink, Loc.T("settings.remote.openPage"), () => OpenUrl(url)),
                ],
            },
            url is null ? null : RowBuilder.NoteLine(Loc.T("settings.remote.publicUrlHint"), size: 11),
            TunnelLogic.ShownError(s) is { } raw
                ? RowBuilder.AlertLine(TunnelLogic.ErrorIsWarning(s) ? AlertTone.Warning : AlertTone.Danger, TunnelLogic.FriendlyError(raw, s.OriginUrl).Text, raw)
                : null);
    }

    private async void Toggle(bool on)
    {
        if (on && !Acknowledged.Acknowledged)
        {
            if (!await ConfirmAsync(Loc.T("settings.remote.enableConfirm"), Loc.T("settings.remote.enableDetail"), Loc.T("settings.remote.enableAction"))) return;
            Acknowledged.Acknowledge();
        }
        if (!on && Remote && !await ConfirmAsync(Loc.T("settings.remote.disableSelfConfirm"), Loc.T("settings.remote.disableSelfDetail"), Loc.T("settings.remote.disableAction"), true)) return;
        Set(() => _toggling = true);
        await TryAsync(() => Api.ToggleTunnelAsync(on));
        Set(() => _toggling = false);
    }

    // ---- mode

    private Node Mode(TunnelStatusDto s)
    {
        var named = s.Mode == "named";
        var modeRow = RowBuilder.Row(Loc.T("settings.remote.modeLabel"), Loc.T($"settings.remote.mode.{s.Mode}.hint"),
            Ui.Segmented([("quick", Loc.T("settings.remote.mode.quick")), ("named", Loc.T("settings.remote.mode.named"))], s.Mode, m => ChangeMode(s, m), Loc.T("settings.remote.modeLabel")));
        if (!named) return RowBuilder.Group(Loc.T("settings.remote.mode"), null, modeRow, RowBuilder.AlertLine(AlertTone.Warning, Loc.T("settings.remote.quickWarning")));
        return RowBuilder.Group(Loc.T("settings.remote.mode"), Loc.T("settings.remote.namedFooter"),
            modeRow,
            RowBuilder.Row(Loc.T("settings.remote.token"), Loc.T(s.HasToken ? "settings.remote.tokenSaved" : "settings.remote.tokenHint"),
                Ui.Secret(_token, t => Set(() => _token = t), 256, Loc.T("settings.remote.token"), s.HasToken ? "••••••••" : "eyJhIjoi…", mono: true)),
            RowBuilder.Hinted(Loc.T("settings.remote.hostname"), Loc.T("settings.remote.hostnameHint"),
                Ui.TextBox(_hostname, t => Set(() => _hostname = t), 256, Loc.T("settings.remote.hostname"), "astra.example.com", mono: true)),
            RowBuilder.Hinted(Loc.T("settings.remote.origin"), Loc.T("settings.remote.originHint"), Ui.Text(s.OriginUrl, 11, mono: true), CopyIcon(s.OriginUrl)),
            new Div
            {
                Class = "px-4 py-2",
                Children =
                [
                    Ui.Split(new Div { Class = "flex", Children = [Ui.Button(Loc.T("settings.remote.guide"), () => OpenUrl(TunnelLogic.GuideUrl), ButtonVariant.Ghost, LucideIconKind.BookOpen)] },
                        Ui.AsyncButton(Loc.T("common.save"), SaveNamedAsync, enabled: TunnelLogic.ModeFormDirty(s, _token, _hostname) && !_updating)),
                ],
            });
    }

    private async void ChangeMode(TunnelStatusDto s, string mode)
    {
        if (s.Enabled)
        {
            // Running: the tunnel restarts (a quick address changes), or stops when the named tunnel isn't filled in yet.
            var stops = TunnelLogic.ModeSwitchStops(s, mode);
            if (!await ConfirmAsync(Loc.T("settings.remote.modeSwitchConfirm"), Loc.T(stops ? "settings.remote.modeSwitchStopDetail" : "settings.remote.modeSwitchDetail"),
                    Loc.T("settings.remote.modeSwitchAction"), stops)) return;
        }
        await TryAsync(() => Api.PutTunnelAsync(new TunnelConfigRequest(mode, null, null, null)));
    }

    private async Task<TunnelStatusDto?> PutAsync(TunnelConfigRequest request)
    {
        Set(() => _updating = true);
        var next = await TryAsync(() => Api.PutTunnelAsync(request));
        Set(() => _updating = false);
        return next;
    }

    private async Task SaveNamedAsync()
    {
        if (await PutAsync(TunnelLogic.ModeFormRequest(_token, _hostname)) is not { } next) return;
        Success(Loc.T(next.Enabled ? "settings.remote.savedRestart" : "settings.remote.saved"));
        Set(() => _token = "");
    }

    // ---- scope

    private Node Scope(TunnelStatusDto s) => RowBuilder.Group(Loc.T("settings.remote.scope"), Loc.T("settings.remote.scopeFooter"),
        RowBuilder.Hinted(Loc.T("settings.remote.scope.gateway"), Loc.T("settings.remote.scope.gatewayHint"), Ui.Badge(Loc.T("settings.remote.scope.gatewayBadge"), Tone.Green)),
        RowBuilder.Row(Loc.T("settings.remote.scope.admin"), Loc.T(s.Checks.PasswordSet ? "settings.remote.scope.adminHint" : "settings.remote.block.password"),
            Ui.Toggle(s.AllowAdmin, AllowAdmin, Loc.T("settings.remote.scope.admin"), !_updating && (s.AllowAdmin || s.Checks.PasswordSet))),
        new PasswordRows { Context = Context, Api = Api, PasswordSet = s.Checks.PasswordSet, HideChange = Api.Auth.Data?.Required == true });

    private async void AllowAdmin(bool allow)
    {
        if (allow && !await ConfirmAsync(Loc.T("settings.remote.adminConfirm"), Loc.T("settings.remote.adminDetail"), Loc.T("settings.remote.adminAction"), true)) return;
        if (!allow && Remote && !await ConfirmAsync(Loc.T("settings.remote.adminOffSelfConfirm"), Loc.T("settings.remote.adminOffSelfDetail"), Loc.T("settings.remote.disableAction"), true)) return;
        await PutAsync(new TunnelConfigRequest(null, null, null, allow));
    }

    // ---- cloudflared

    private Node Cloudflared(TunnelStatusDto s)
    {
        var cf = s.Cloudflared;
        var installed = string.IsNullOrEmpty(s.Download.CloudflaredPath) ? null : s.Download.CloudflaredPath;
        var source = _pickedSource ?? s.Download.DownloadSource;
        var picksSource = installed is null && !cf.FromEnvironment;
        return RowBuilder.Group("cloudflared", Loc.T("settings.remote.cf.footer"),
            new SettingsRow
            {
                Label = Loc.T("settings.remote.cf.program"),
                DetailNode = new Div { Class = "flex", Children = [Ui.Tip(cf.Path, Ui.Text(TunnelLogic.Program(cf).Text, 11, Ink.Secondary))] },
                Trailing = [Ui.Dot(TunnelLogic.ProgramTone(cf))],
            },
            picksSource
                ? RowBuilder.Row(Loc.T("settings.remote.cf.source"), Loc.T($"settings.remote.cf.source.{source}.hint"),
                    Ui.Choice(TunnelLogic.DownloadSources.Select(v => (v, Loc.T("settings.remote.cf.source." + v))), source, v => ChangeSource(s, v), 176, Loc.T("settings.remote.cf.source")))
                : null,
            picksSource && source == "custom"
                ? RowBuilder.Hinted(Loc.T("settings.remote.cf.baseUrl"), Loc.T("settings.remote.cf.baseUrlHint"),
                    Ui.TextBox(_baseUrl, t => Set(() => _baseUrl = t), 256, Loc.T("settings.remote.cf.baseUrl"), "https://…/cloudflare/cloudflared/releases/download", mono: true),
                    Ui.Button(Loc.T("common.save"), SaveBaseUrl, enabled: TunnelLogic.CustomSourceSavable(s, _baseUrl, _updating)))
                : null,
            Remote || cf.FromEnvironment ? null : new SettingsRow
            {
                Label = Loc.T("settings.remote.cf.installed"),
                DetailNode = installed is null ? null : Ui.Text(installed, 11, Ink.Secondary, mono: true),
                Detail = Loc.T("settings.remote.cf.installedHint"),
                Trailing =
                [
                    installed is not null ? Ui.Button(Loc.T("settings.remote.cf.useDownloaded"), () => _ = SaveCloudflaredAsync(new TunnelConfigRequest(null, null, null, null, CloudflaredPath: "")), enabled: !_updating)
                        : _choosing ? null : Ui.Button(Loc.T("settings.remote.cf.choose"), () =>
                        {
                            _choosing = true;
                            Detect();
                        }),
                ],
            },
            _choosing && installed is null
                ? RowBuilder.ButtonBar(
                    Ui.TextBox(_path, t => Set(() => _path = t), 288, Loc.T("settings.remote.cf.installedPath"), Loc.T("settings.remote.cf.installedPath"), mono: true, autoFocus: true),
                    Ui.Button(Loc.T("settings.remote.cf.detect"), Detect, ButtonVariant.Ghost, loading: _detecting),
                    Ui.Button(Loc.T("common.cancel"), () => Set(() => _choosing = false), ButtonVariant.Ghost),
                    Ui.Button(Loc.T("settings.remote.cf.use"), UsePath, ButtonVariant.Primary, loading: _updating, enabled: _path.Trim() != ""))
                : null);
    }

    private async void ChangeSource(TunnelStatusDto s, string next)
    {
        Set(() => _pickedSource = next);
        if (next == "custom" && string.IsNullOrEmpty(s.Download.DownloadBaseUrl)) return;
        await SaveCloudflaredAsync(new TunnelConfigRequest(null, null, null, null, DownloadSource: next));
        Set(() => _pickedSource = null);
    }

    private async void SaveBaseUrl()
    {
        if (await SaveCloudflaredAsync(new TunnelConfigRequest(null, null, null, null, DownloadSource: "custom", DownloadBaseUrl: _baseUrl.Trim()))) Set(() => _pickedSource = null);
    }

    private async void UsePath()
    {
        if (await SaveCloudflaredAsync(new TunnelConfigRequest(null, null, null, null, CloudflaredPath: _path.Trim()))) Set(() => _choosing = false);
    }

    private async Task<bool> SaveCloudflaredAsync(TunnelConfigRequest request)
    {
        if (await PutAsync(request) is null) return false;
        Success(Loc.T("settings.remote.cf.saved"));
        return true;
    }

    private async void Detect()
    {
        Set(() => _detecting = true);
        var found = await TryAsync(() => Api.DetectCloudflaredAsync());
        if (found is { Path.Length: > 0 }) _path = found.Path;
        else if (found is not null) Success(Loc.T("settings.remote.cf.detectNone"));
        Set(() => _detecting = false);
    }

    // ---- log

    private static Node Log(TunnelStatusDto s) => new Accordion
    {
        Children =
        [
            new AccordionItem
            {
                Value = "log",
                Title = TunnelLogic.LogTitle(s).Text,
                Children =
                [
                    s.Log.Count == 0
                        ? Ui.Text(Loc.T("settings.remote.logEmpty"), 11, Ink.Muted)
                        : new Div { Class = "max-h-72 overflow-auto", Children = [Ui.Selectable(string.Join('\n', s.Log), 10.5, Ink.Secondary, mono: true)] },
                ],
            },
        ],
    };
}
