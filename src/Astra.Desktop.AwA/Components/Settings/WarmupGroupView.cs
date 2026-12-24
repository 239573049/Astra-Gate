using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Warmup;

namespace Astra.Desktop.Components.Settings;

/// <summary>
/// Settings › General › Window warm-up (web <c>WarmupSettings</c>, linked update 36): the global switch, when (daily times and weekdays, or right after a
/// window resets), which families, and one row for each Claude / ChatGPT account with its own mode and "warm up now".
/// </summary>
public sealed partial class WarmupGroupView : SettingsPart
{
    private WarmupApi? _api;
    private string _times = "";
    private string? _savedTimes;

    private WarmupApi Api => _api ??= new WarmupApi(Context.Api, Context.Queries);

    /// <inheritdoc />
    protected override Node Render()
    {
        var settings = Use(Api.Settings).Data;
        var accounts = Use(Api.Accounts).Data;
        // The box follows the server only when the saved times changed, never over what is being typed.
        var saved = settings is null ? null : string.Join(", ", settings.Times);
        if (saved != _savedTimes)
        {
            _savedTimes = saved;
            _times = saved ?? "";
        }
        var daily = settings?.Mode != "auto";
        return new Fragment
        {
            Children =
            [
                RowBuilder.Group(Loc.T("warmup.title"), Loc.T("warmup.hint"),
                    RowBuilder.Row(Loc.T("warmup.enabled"), null, Ui.Toggle(settings?.Enabled ?? false, on => Save(new WarmupSettingsPatch(on, null, null, null, null, null)), Loc.T("warmup.enabled"))),
                    RowBuilder.Row(Loc.T("warmup.mode"), null, Ui.Segmented([("daily", Loc.T("warmup.mode.daily")), ("auto", Loc.T("warmup.mode.auto"))], daily ? "daily" : "auto",
                        v => Save(new WarmupSettingsPatch(null, v, null, null, null, null)), Loc.T("warmup.mode"))),
                    daily ? RowBuilder.Row(Loc.T("warmup.times"), settings is null ? null : Loc.T("warmup.zone", ("zone", settings.TimeZone)),
                        Ui.TextBox(_times, v => _times = v, 200, Loc.T("warmup.times"), "06:00, 11:05"), Ui.Button(Loc.T("common.save"), SaveTimes)) : null,
                    daily ? RowBuilder.Row(Loc.T("warmup.weekdays"), null, settings is null ? null : Days(settings.Weekdays)) : null,
                    RowBuilder.Row(Loc.T("warmup.claude"), null, Ui.Toggle(settings?.Claude ?? false, on => Save(new WarmupSettingsPatch(null, null, null, null, on, null)), Loc.T("warmup.claude"))),
                    RowBuilder.Row(Loc.T("warmup.codex"), null, Ui.Toggle(settings?.Codex ?? false, on => Save(new WarmupSettingsPatch(null, null, null, null, null, on)), Loc.T("warmup.codex")))),
                settings is null ? null : Accounts(accounts ?? []),
            ],
        };
    }

    private Node Days(IReadOnlyList<int> weekdays) => Ui.Row(4, [.. WarmupLogic.Days.Select(day => Ui.Button(Loc.T("warmup.day." + day),
        () => Save(new WarmupSettingsPatch(null, null, null, WarmupLogic.Toggle(weekdays, day), null, null)), WarmupLogic.IsPicked(weekdays, day) ? ButtonVariant.Secondary : ButtonVariant.Ghost))]);

    private Node Accounts(IReadOnlyList<WarmupAccountDto> accounts) => RowBuilder.Group(Loc.T("warmup.accounts"), null,
        accounts.Count == 0
            ? [Ui.Pad(Ui.Text(Loc.T("warmup.accounts.empty"), wrap: true))]
            : [.. accounts.Select(a => new SettingsRow
            {
                Key = a.AccountId,
                Label = $"{a.ProviderName} · {a.AccountName}",
                Detail = WarmupLogic.Detail(a, Context.Clock.Now),
                Trailing =
                [
                    Ui.Choice([("inherit", Loc.T("warmup.mode.inherit")), ("daily", Loc.T("warmup.mode.daily")), ("auto", Loc.T("warmup.mode.auto")), ("off", Loc.T("warmup.mode.off"))], a.Mode,
                        v => _ = TryAsync(() => Api.PatchAccountAsync(a.AccountId, new WarmupAccountPatch(v, null, null))), 190, Loc.T("warmup.mode")),
                    Ui.AsyncButton(Loc.T("warmup.runNow"), () => WarmNowAsync(a)),
                ],
            })]);

    private async void Save(WarmupSettingsPatch patch)
    {
        if (await TryAsync(() => Api.UpdateAsync(patch)) is not null) Success(Loc.T("warmup.saved"));
    }

    private void SaveTimes()
    {
        if (WarmupLogic.ParseTimes(_times) is { } times) Save(new WarmupSettingsPatch(null, null, times, null, null, null));
        else Error(Loc.T("warmup.timesInvalid"));
    }

    private async Task WarmNowAsync(WarmupAccountDto account)
    {
        if (await TryAsync(() => Api.WarmNowAsync(account.AccountId)) is not { } run) return;
        var text = Loc.T("warmup.ran", ("name", account.AccountName), ("result", Loc.T("warmup.result." + run.Result))) + (string.IsNullOrEmpty(run.Message) ? "" : " — " + run.Message);
        if (run.Result == "ok") Success(text);
        else Error(text);
    }
}
