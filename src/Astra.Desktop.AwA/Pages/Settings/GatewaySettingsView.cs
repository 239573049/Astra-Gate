using Astra.Api.Contracts;
using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// Settings › Gateway: the addresses (gateway URL, the tunnel's public URL, listen scope and LAN addresses, admin password, data folder), then how requests
/// are handled (access key, stream idle timeout, upstream compression, keeping the system awake, failover).
/// </summary>
public sealed partial class GatewaySettingsView : SettingsSectionView
{
    /// <inheritdoc />
    protected override Node Groups(SettingsDto s)
    {
        var remote = GeneralLogic.RemoteUrl(Use(Api.Tunnel, GeneralLogic.RemoteUrl).Data);
        return new Fragment
        {
            Children =
            [
                RowBuilder.HintedGroup(Loc.T("settings.gateway"), Loc.T("settings.gatewayFooter"),
                    RowBuilder.Row(Loc.T("settings.gatewayUrl"), $"{s.GatewayBaseUrl}/v1", CopyIcon($"{s.GatewayBaseUrl}/v1")),
                    remote is null ? null : RowBuilder.Row(Loc.T("settings.remote.publicUrl"), remote, CopyIcon(remote)),
                    new ListenRows { Context = Context, Api = Api },
                    RowBuilder.Row(Loc.T("settings.dataDir"), s.DataDir, Ui.IconButton(LucideIconKind.FolderOpen, Loc.T("settings.openFolder"), () => _ = Context.Host.OpenPathAsync(s.DataDir)))),
                RowBuilder.Group(null, null,
                    // The access key is a security switch: when it is off the row says so on a line of its own instead of only in the tooltip.
                    new SettingsRow
                    {
                        Label = Loc.T("settings.requireKey"),
                        Hint = Loc.T("settings.requireKeyHint"),
                        DetailNode = s.RequireGatewayKey ? null : Ui.Note(Loc.T("settings.requireKeyOffNote"), Ink.Warning, 11),
                        Trailing = [Ui.Toggle(s.RequireGatewayKey, RequireKey, Loc.T("settings.requireKey"))],
                    },
                    NumberRow(Loc.T("settings.streamIdle"), Loc.T("settings.streamIdleHint"), s.StreamIdleTimeoutSec, v => Patch(JsonPatch.Of(("streamIdleTimeoutSec", (int)v))), "s"),
                    NumberRow(Loc.T("settings.maxBody"), Loc.T("settings.maxBodyHint"), s.MaxRequestBodyMb, v => Patch(JsonPatch.Of(("maxRequestBodyMb", (int)v))), "MiB"),
                    RowBuilder.Hinted(Loc.T("settings.requestCompression"), Loc.T("settings.requestCompressionHint"),
                        Ui.Choice(GeneralLogic.Compressions.Select(c => (c, GeneralLogic.CompressionLabel(c))), s.RequestCompression, v => Patch(JsonPatch.Of(("requestCompression", v))), 160, Loc.T("settings.requestCompression"))),
                    SwitchRow(Loc.T("settings.preventSleep"), Loc.T("settings.preventSleepHint"), s.PreventSleep, on => Patch(JsonPatch.Of(("preventSleep", on)))),
                    // Clients bound to several providers fall back along their bindings (issue #28).
                    SwitchRow(Loc.T("settings.clientFailover"), Loc.T("settings.clientFailoverHint"), s.ClientProviderFailover, on => Patch(JsonPatch.Of(("clientProviderFailover", on)))),
                    SwitchRow(Loc.T("settings.stripStaleReasoning"), Loc.T("settings.stripStaleReasoningHint"), s.StripStaleReasoning, on => Patch(JsonPatch.Of(("stripStaleReasoning", on))))),
            ],
        };
    }

    private async void RequireKey(bool on)
    {
        if (!on && !await ConfirmAsync(Loc.T("settings.requireKeyOffConfirm"), Loc.T("settings.requireKeyOffDetail"), Loc.T("settings.requireKeyOff"), true)) return;
        Patch(JsonPatch.Of(("requireGatewayKey", on)));
    }
}
