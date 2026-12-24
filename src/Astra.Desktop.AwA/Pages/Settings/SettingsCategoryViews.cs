using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Pages.Settings;

/// <summary>Settings › Models: provider-qualified model ids (issue #21) and the effort ↔ thinking-budget table.</summary>
public sealed partial class ModelSettingsView : SettingsSectionView
{
    private const int SeparatorLength = 8;
    private SettingsDto? _seen;
    private string _separator = "";

    /// <inheritdoc />
    protected override Node Groups(SettingsDto s)
    {
        if (!ReferenceEquals(_seen, s))
        {
            _seen = s;
            _separator = s.ModelProviderSeparator;
        }
        var separator = Loc.T("settings.qualifiedModels.separator");
        return new Fragment
        {
            Children =
            [
                RowBuilder.HintedGroup(Loc.T("settings.qualifiedModels"), Loc.T("settings.qualifiedModels.footer"),
                    // off / only ids several providers serve / every id: one choice over providerQualifiedModels + modelQualifyScope
                    RowBuilder.Hinted(Loc.T("settings.qualifiedModels.mode"), Loc.T("settings.qualifiedModels.modeHint"),
                        Ui.Choice(new[] { "off", "shared", "all" }.Select(m => (m, Loc.T("settings.qualifiedModels.mode." + m))), s.ProviderQualifiedModels ? s.ModelQualifyScope : "off",
                            v => Patch(v == "off" ? JsonPatch.Of(("providerQualifiedModels", false)) : JsonPatch.Of(("providerQualifiedModels", true), ("modelQualifyScope", v))),
                            200, Loc.T("settings.qualifiedModels.mode"))),
                    RowBuilder.Hinted(separator, Loc.T("settings.qualifiedModels.separatorHint"),
                        Ui.TextBox(_separator, t =>
                        {
                            _separator = t.Length > SeparatorLength ? t[..SeparatorLength] : t;
                            Refresh();
                        }, 96, separator, mono: true, enabled: s.ProviderQualifiedModels),
                        Ui.Button(Loc.T("common.save"), () => Patch(JsonPatch.Of(("modelProviderSeparator", _separator))), enabled: _separator != s.ModelProviderSeparator))),
                RowBuilder.HintedGroup(Loc.T("settings.effort"), Loc.T("settings.effortHint"), [.. GeneralLogic.Efforts.Select(level =>
                    NumberRow(Loc.T("settings.effort." + level), null, GeneralLogic.Budget(s.EffortBudgets, level), v => Patch(GeneralLogic.EffortPatch(s.EffortBudgets, level, (int)v)), "tokens", 1024, 176))]),
            ],
        };
    }
}

/// <summary>Settings › Network: the outbound proxy and the plugin market's registry.</summary>
public sealed partial class NetworkSettingsView : SettingsSectionView
{
    /// <inheritdoc />
    protected override Node Groups(SettingsDto s) => new Fragment
    {
        Children = [new ProxyGroup { Context = Context, Api = Api, Settings = s }, new MarketGroup { Context = Context, Api = Api, Settings = s }],
    };
}

/// <summary>Settings › Usage: background quota refresh intervals, the time zone token limits reset in and the display currency.</summary>
public sealed partial class UsageSettingsView : SettingsSectionView
{
    private SettingsDto? _seen;
    private string _rates = "";

    /// <inheritdoc />
    protected override Node Groups(SettingsDto s)
    {
        if (!ReferenceEquals(_seen, s))
        {
            _seen = s;
            _rates = CurrencyForm.Format(s.CurrencyRates);
        }
        return new Fragment
        {
            Children =
            [
                RowBuilder.Group(Loc.T("settings.quota"), null,
                    NumberRow(Loc.T("settings.quota.autoInterval"), Loc.T("settings.quota.autoIntervalHint"), s.QuotaAutoIntervalMinutes, SaveQuotaInterval, Loc.T("settings.minutes")),
                    NumberRow(Loc.T("settings.quota.subscriptionInterval"), Loc.T("settings.quota.subscriptionIntervalHint"), s.SubscriptionQuotaIntervalMinutes,
                        v => Patch(JsonPatch.Of(("subscriptionQuotaIntervalMinutes", (int)v))), Loc.T("settings.minutes"))),
                RowBuilder.Group(null, null, RowBuilder.Hinted(Loc.T("settings.usageTimeZone"), Loc.T("settings.usageTimeZone.hint"),
                    Ui.Choice([("", Loc.T("settings.usageTimeZone.system", ("zone", s.EffectiveUsageTimeZone))), .. GeneralLogic.ZoneOptions(s).Select(z => (z, z))], s.UsageTimeZone ?? "",
                        v => Patch(JsonPatch.Of(("usageTimeZone", v == "" ? null : v))), 224, Loc.T("settings.usageTimeZone")))),
                // Rates are typed by hand, nothing is fetched; money stays USD underneath.
                RowBuilder.HintedGroup(Loc.T("settings.currency"), Loc.T("settings.currency.footer"),
                    RowBuilder.Hinted(Loc.T("settings.currency.display"), Loc.T("settings.currency.displayHint"),
                        Ui.Choice(CurrencyForm.Options(), s.DisplayCurrency, v =>
                        {
                            if (CurrencyForm.HasRate(v, s.CurrencyRates)) Patch(JsonPatch.Of(("displayCurrency", v)));
                            else Error(Loc.T("settings.currency.needRate", ("code", v)));
                        }, 200, Loc.T("settings.currency.display"))),
                    RowBuilder.Hinted(Loc.T("settings.currency.rates"), Loc.T("settings.currency.ratesHint"),
                        Ui.TextBox(_rates, t =>
                        {
                            _rates = t;
                            Refresh();
                        }, 288, Loc.T("settings.currency.rates"), "CNY=7.2, EUR=0.92", mono: true),
                        Ui.Button(Loc.T("common.save"), () => SaveRates(s), enabled: _rates != CurrencyForm.Format(s.CurrencyRates)))),
            ],
        };
    }

    // Providers show their effective interval: refresh them after the global one changes.
    private async void SaveQuotaInterval(decimal minutes)
    {
        if (await TryAsync(() => Api.PatchSettingsAsync(JsonPatch.Of(("quotaAutoIntervalMinutes", (int)minutes)))) is not null) Api.RefreshProviders();
    }

    private void SaveRates(SettingsDto s)
    {
        if (CurrencyForm.Parse(_rates, out var bad) is not { } table)
        {
            Error(Loc.T("settings.currency.badRate", ("entry", bad ?? "")));
            return;
        }
        var rates = new JsonObject();
        foreach (var (code, rate) in table) rates[code] = rate;
        // The display currency falls back to USD together with its rate.
        Patch(table.ContainsKey(s.DisplayCurrency) || s.DisplayCurrency == "USD"
            ? JsonPatch.Of(("currencyRates", rates))
            : JsonPatch.Of(("displayCurrency", "USD"), ("currencyRates", rates)));
    }
}

/// <summary>Settings › Logging: request/response bodies, how long requests are kept, and conversation content in traces.</summary>
public sealed partial class LoggingSettingsView : SettingsSectionView
{
    /// <inheritdoc />
    protected override Node Groups(SettingsDto s)
    {
        var retention = Loc.T("settings.requestRetention");
        return RowBuilder.Group(Loc.T("settings.logging"), null,
            SwitchRow(Loc.T("settings.debugBodies"), Loc.T("settings.debugBodiesHint"), s.DebugBodies, on => Patch(JsonPatch.Of(("debugBodies", on)))),
            NumberRow(Loc.T("settings.bodyRetention"), null, s.BodyRetentionDays, v => Patch(JsonPatch.Of(("bodyRetentionDays", (int)v))), Loc.T("settings.days")),
            RowBuilder.Row(retention, s.RequestRetentionDays is null ? Loc.T("settings.keepForever") : null,
                Ui.Toggle(s.RequestRetentionDays is not null, on => Patch(JsonPatch.Of(("requestRetentionDays", GeneralLogic.RetentionFor(on)))), retention),
                s.RequestRetentionDays is { } days ? Ui.DeferredNumber(retention, days, v => Patch(JsonPatch.Of(("requestRetentionDays", (int)v))), Loc.T("settings.days")) : null),
            SwitchRow(Loc.T("settings.traceContent"), Loc.T("settings.traceContentHint"), s.TraceContent, on => Patch(JsonPatch.Of(("traceContent", on)))));
    }
}
