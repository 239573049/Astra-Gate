using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// The Claude Code panel for the Astra launcher's direct mode (web/src/components/ClaudeDirectPanel.tsx): the mode selector, the subscription accounts the
/// launcher may use, the terminal command that starts one, and the opt-in statistics of the selected account. The accounts are the ones already signed in
/// under the Claude subscription provider — nothing is created or signed in here. While <see cref="GatewayEnabled"/> (the client's own take-over switch) is
/// on, direct cannot take effect, and the warning says so.
/// </summary>
public sealed partial class ClaudeDirectPanel : View
{
    private bool _busy;
    private bool _copied;

    /// <summary>The client endpoints.</summary>
    public ClientsApi Api { get; set; } = null!;

    /// <summary>Where a refusal and "copied" are said.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>Opens the providers page.</summary>
    public INavigator Navigator { get; set; } = null!;

    /// <summary>The zone the request times are shown in.</summary>
    public TimeSpan Zone { get; set; }

    /// <summary>The client's gateway take-over is on (the warning, and direct cannot take effect).</summary>
    public bool GatewayEnabled { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var state = Use(Api.ClaudeDirect());
        var data = state.HasData ? state.Data : null;
        var direct = ClaudeDirectLogic.Mode(data) == "direct";
        var selected = ClaudeDirectLogic.Selected(data);
        return new Div
        {
            Class = "flex min-w-0 flex-col",
            Children =
            [
                RowBuilder.Group(Loc.T("clients.claudeDirect.modeTitle"), Loc.T("clients.claudeDirect.modeFooter"),
                    RowBuilder.Row(Loc.T("clients.claudeDirect.mode"), Loc.T(direct ? "clients.claudeDirect.directDetail" : "clients.claudeDirect.gatewayDetail"),
                        Ui.Segmented([("gateway", Loc.T("clients.claudeDirect.gateway")), ("direct", Loc.T("clients.claudeDirect.direct"))], ClaudeDirectLogic.Mode(data),
                            next => SwitchMode(data, next), Loc.T("clients.claudeDirect.mode"))),
                    RowBuilder.NoteLine(Loc.T("clients.claudeDirect.modeNote"), size: 11)),
                state.IsLoading ? new Div { Class = "mb-5", Children = [Ui.Loading(3)] } : null,
                // The endpoint is loopback-only: a 403 means this console is not on the machine running astra-server.
                state.IsError && !state.HasData ? Ui.Alert(AlertTone.Danger, Loc.T("clients.claudeDirect.loadFailed"), state.Error?.Message, cls: "mb-5") : null,
                ClaudeDirectLogic.Warned(GatewayEnabled, data) ? Ui.Alert(AlertTone.Warning, Loc.T("clients.claudeDirect.gatewayOnTitle"), Loc.T("clients.claudeDirect.gatewayOnDetail"), cls: "mb-5") : null,
                data is null ? null : Accounts(data),
                direct && selected is not null ? Launcher() : null,
                direct && selected is not null ? Statistics(data!, selected) : null,
            ],
        };
    }

    private SettingsGroup Accounts(ClaudeDirectStateDto data) => RowBuilder.Group(Loc.T("clients.claudeDirect.accountsTitle"), Loc.T("clients.claudeDirect.accountsFooter"),
        data.Accounts.Count == 0
            ? Ui.Empty(Loc.T("clients.claudeDirect.noAccount"), Loc.T("clients.claudeDirect.noAccountDetail"),
                actions: Ui.Button(Loc.T("clients.claudeDirect.goProviders"), () => Navigator.Navigate("Providers"), ButtonVariant.Primary, size: ControlSize.Medium))
            : RowBuilder.Row(Loc.T("clients.claudeDirect.account"), null, new Div { Class = "min-w-0 max-w-[300px]", Children = [Ui.Choice(
                data.Accounts.Select(a => new Option(a.Id,
                    ClaudeDirectLogic.Label(a, Loc.T("clients.claudeDirect.accountDisabledSuffix", ("status", Loc.T("providers.subscription.status." + a.Status)))), Enabled: ClaudeDirectLogic.Usable(a))),
                ClaudeDirectLogic.SelectedId(data), id =>
                {
                    if (!_busy && id != ClaudeDirectLogic.SelectedId(data)) _ = ChooseAsync(new ClaudeDirectSelectInput(ClaudeDirectLogic.Mode(data), id, null));
                }, null, Loc.T("clients.claudeDirect.account"))] }));

    private SettingsGroup Launcher() => RowBuilder.Group(Loc.T("clients.claudeDirect.launchTitle"), Loc.T("clients.claudeDirect.launchNote"), new SettingsRow
    {
        LabelNode = Ui.Selectable(ClaudeDirectLogic.LaunchCommand, mono: true),
        Trailing =
        [
            Ui.Button(Loc.T(_copied ? "common.copied" : "common.copy"), async () =>
            {
                if (!await Platform.Clipboard.SetTextAsync(ClaudeDirectLogic.LaunchCommand)) return;
                _copied = true;
                Feedback.Info(Loc.T("common.copied"));
                Refresh();
            }, _copied ? ButtonVariant.Primary : ButtonVariant.Secondary, LucideIconKind.Copy, tip: Loc.T("common.copy")),
        ],
    });

    private SettingsGroup Statistics(ClaudeDirectStateDto data, ClaudeDirectAccountDto selected) => RowBuilder.Group(Loc.T("clients.claudeDirect.statsTitle"), Loc.T("clients.claudeDirect.statsFooter"),
    [
        RowBuilder.Row(Loc.T("clients.claudeDirect.statsConsent"), Loc.T("clients.claudeDirect.statsConsentDetail"),
            Ui.Toggle(selected.TelemetryEnabled, on => _ = ChooseAsync(new ClaudeDirectSelectInput(ClaudeDirectLogic.Mode(data), selected.Id, on)), Loc.T("clients.claudeDirect.statsConsent"), !_busy)),
        .. ClaudeDirectLogic.Live(data) ? Requests(Use(Api.ClaudeDirectRequests(selected.Id, live: true))) : [],
    ]);

    /// <summary>The selected account's reported requests: the totals of what is shown, then one row per request (web <c>ClaudeDirectStats</c>).</summary>
    private IEnumerable<Node> Requests(Query<List<ClaudeDirectRequestDto>> requests)
    {
        if (!requests.HasData)
        {
            yield return requests.IsError ? Ui.Pad(Ui.Alert(AlertTone.Danger, Loc.T("clients.claudeDirect.statsFailed"), requests.Error?.Message), 16, 16) : Ui.Pad(Ui.Loading(3), 16, 16);
            yield break;
        }
        var rows = requests.Data ?? [];
        if (rows.Count == 0)
        {
            yield return Ui.Empty(Loc.T("clients.claudeDirect.statsEmpty"), Loc.T("clients.claudeDirect.statsEmptyDetail"), LucideIconKind.KeyRound);
            yield break;
        }
        var totals = ClaudeDirectLogic.Totals(rows);
        yield return RowBuilder.Row(Loc.T("clients.claudeDirect.statsTotals", ("count", StatsFormat.Tokens(totals.Requests))), Loc.T("clients.claudeDirect.statsInDetail",
            ("input", StatsFormat.Tokens(totals.TotalInputTokens)), ("cache", StatsFormat.Tokens(rows.Sum(r => r.CacheReadTokens))), ("output", StatsFormat.Tokens(totals.OutputTokens))));
        yield return RowBuilder.Row(Loc.T("clients.claudeDirect.statsCost"), Loc.T("clients.claudeDirect.statsCostDetail"), Ui.Text(ClaudeDirectLogic.CostText(rows)));
        if (totals.Failed > 0)
            yield return RowBuilder.Row(Loc.T("clients.claudeDirect.statsFailedCount", ("count", StatsFormat.Tokens(totals.Failed))), null, Ui.Badge(Loc.T("clients.claudeDirect.statusError"), Tone.Red));
        foreach (var r in rows)
            yield return new SettingsRow
            {
                Key = r.Id,
                LabelNode = Ui.Row(8, Ui.Text(r.Model), r.Status == "error" ? Ui.Badge(Loc.T("clients.claudeDirect.statusError"), Tone.Red) : Ui.Badge(Loc.T("status.success"), Tone.Green)),
                Detail = ClaudeDirectLogic.RowDetail(r, Zone, Loc.Language, (k, a) => Loc.T(k, a)),
                Trailing = [Ui.Text(StatsFormat.Nanos(r.EstimatedCostNanoUsd))],
            };
    }

    private void SwitchMode(ClaudeDirectStateDto? data, string next)
    {
        var (body, needAccount) = ClaudeDirectLogic.Switch(data, next, _busy);
        if (needAccount) Feedback.Error(Loc.T("clients.claudeDirect.needAccountToast"));
        else if (body is not null) _ = ChooseAsync(body);
    }

    private async Task ChooseAsync(ClaudeDirectSelectInput body)
    {
        if (_busy) return;
        _busy = true;
        Refresh();
        try
        {
            await Api.SelectClaudeDirectAsync(body);
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Feedback.Error(e.Message);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }
}
