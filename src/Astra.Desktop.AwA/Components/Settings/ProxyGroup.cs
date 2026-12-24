using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Components.Settings;

/// <summary>
/// Outbound proxy for everything the server fetches — upstreams, logins, quota, updates, client installs (web <c>ProxySettings</c>). System and direct
/// apply at once; custom needs a URL first, so its fields save together with an explicit button. The fields keep what is typed across refreshes and only
/// take the server's values when those changed.
/// </summary>
public sealed partial class ProxyGroup : SettingsPart
{
    private ProxyForm? _form;
    private SettingsDto? _seen;
    private ProxyTestResultDto? _result;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>What is saved.</summary>
    public SettingsDto Settings { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var form = _form ??= new ProxyForm(Settings);
        if (_seen is { } seen && !ReferenceEquals(seen, Settings)) form.Sync(seen, Settings);
        _seen = Settings;
        var custom = form.Mode == "custom";
        SettingsRow Field(string key, string? hint, string value, Action<string> set, double width, string placeholder, bool mono = true)
            => RowBuilder.Hinted(Loc.T(key), hint, Ui.TextBox(value, t =>
            {
                set(t);
                Refresh();
            }, width, Loc.T(key), placeholder, mono));
        return new SettingsGroup
        {
            Title = Loc.T("settings.proxy"),
            Hint = Loc.T("settings.proxy.footer"),
            Rows =
            [
                RowBuilder.Row(Loc.T("settings.proxy.mode"), Loc.T($"settings.proxy.mode.{form.Mode}.hint"),
                    Ui.Segmented(ProxyForm.Modes.Select(m => (m, Loc.T("settings.proxy.mode." + m))), form.Mode, ChangeMode, Loc.T("settings.proxy.mode"))),
                .. custom ? (Node[])
                [
                    Field("settings.proxy.url", Loc.T("settings.proxy.urlHint"), form.Url, t => form.Url = t, 256, "http://127.0.0.1:7890"),
                    Field("settings.proxy.username", null, form.Username, t => form.Username = t, 256, Loc.T("settings.proxy.optional"), mono: false),
                    RowBuilder.Row(Loc.T("settings.proxy.password"), Loc.T(Settings.HasProxyPassword ? "settings.proxy.passwordSaved" : "settings.proxy.optional"), Ui.Secret(form.Password, t =>
                    {
                        form.Password = t;
                        Refresh();
                    }, 256, Loc.T("settings.proxy.password"), Settings.HasProxyPassword ? "••••••••" : null)),
                    Field("settings.proxy.bypass", Loc.T("settings.proxy.bypassHint"), form.Bypass, t => form.Bypass = t, 256, "example.com, *.lan"),
                ] : [],
                Field("settings.proxy.target", Loc.T("settings.proxy.targetHint"), form.Target, t => form.Target = t, 288, "https://www.gstatic.com/generate_204"),
                RowBuilder.ButtonBar(
                    Ui.AsyncButton(Loc.T("settings.proxy.test"), TestAsync, icon: LucideIconKind.FlaskConical, enabled: !custom || form.Url.Trim() != ""),
                    custom ? Ui.AsyncButton(Loc.T("common.save"), SaveAsync, enabled: form.CanSave(Settings, saving: false)) : null),
                _result is null ? null : RowBuilder.NoteLine(ResultText(_result)),
            ],
        };
    }

    private async void ChangeMode(string mode)
    {
        var body = _form!.ChangeMode(mode, Settings);
        Refresh();
        if (body is null) return;
        if (await TryAsync(() => Api.PatchSettingsAsync(body)) is null) _form.Mode = Settings.ProxyMode;
        Refresh();
    }

    private async Task TestAsync()
    {
        _result = null;
        Refresh();
        _result = await TryAsync(() => Api.TestProxyAsync(_form!.TestBody()));
        Refresh();
    }

    private async Task SaveAsync()
    {
        if (await TryAsync(() => Api.PatchSettingsAsync(_form!.SaveBody())) is not null) Success(Loc.T("settings.proxy.saved"));
    }

    // Outcome, path, latency and egress, like the web's compact block.
    private static string ResultText(ProxyTestResultDto result)
    {
        var path = result.Proxy is not null ? $"{Loc.T("settings.proxy.source." + result.Source)} · {result.Proxy}" : Loc.T("settings.proxy.result.direct");
        if (result.Bypassed) path += $" · {Loc.T("settings.proxy.result.bypassed")}";
        var lines = new List<string>
        {
            $"{Loc.T(result.Success ? "settings.proxy.result.success" : "settings.proxy.result.failed")} · {result.Target}",
            $"{Loc.T("settings.proxy.result.path")}: {path}",
            $"{Loc.T("settings.proxy.result.latency")}: {result.LatencyMs} ms" + (result.StatusCode is { } status ? $" · HTTP {status}" : ""),
            $"{Loc.T("settings.proxy.result.egress")}: {result.EgressIp ?? "—"}",
        };
        if (result.Error is not null) lines.Add((result.ErrorStage is null ? "" : Loc.T("settings.proxy.errorStage." + result.ErrorStage) + ": ") + result.Error);
        return string.Join('\n', lines);
    }
}

/// <summary>
/// Where the plugin market comes from: the Astra site's registry unless set otherwise (an address), or kept to the local copies (empty). Saved with the
/// button; the switch and the reset apply at once (web <c>PluginMarketSettings</c>).
/// </summary>
public sealed partial class MarketGroup : SettingsPart
{
    private MarketForm? _form;
    private SettingsDto? _seen;
    private bool _busy;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>What is saved.</summary>
    public SettingsDto Settings { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var form = _form ??= new MarketForm(Settings);
        if (_seen is { } seen && !ReferenceEquals(seen, Settings)) form.Sync(seen, Settings);
        _seen = Settings;
        var offline = MarketForm.Offline(Settings);
        return new SettingsGroup
        {
            Title = Loc.T("settings.pluginMarket"),
            Hint = Loc.T("settings.pluginMarket.footer"),
            Rows =
            [
                RowBuilder.Hinted(Loc.T("settings.pluginMarket.offline"), Loc.T("settings.pluginMarket.offlineHint"),
                    Ui.Toggle(offline, on => Write(MarketForm.OfflineBody(on), told: false), Loc.T("settings.pluginMarket.offline"))),
                offline ? null : RowBuilder.Hinted(Loc.T("settings.pluginMarket.url"), Loc.T("settings.pluginMarket.urlHint"), Ui.TextBox(form.Url, t =>
                {
                    form.Url = t;
                    Refresh();
                }, 320, Loc.T("settings.pluginMarket.url"), Settings.PluginMarketDefaultUrl, mono: true)),
                offline ? null : RowBuilder.ButtonBar(
                    MarketForm.CanReset(Settings) ? Ui.Button(Loc.T("settings.pluginMarket.reset"), () => Write(MarketForm.ResetBody(), told: true), enabled: !_busy) : null,
                    Ui.Button(Loc.T("common.save"), () => Write(form.SaveBody(), told: true), enabled: form.CanSave(Settings, _busy))),
            ],
        };
    }

    private async void Write(JsonObject body, bool told)
    {
        _busy = true;
        Refresh();
        var saved = await TryAsync(() => Api.PatchSettingsAsync(body));
        _busy = false;
        Refresh();
        if (saved is not null && told) Success(Loc.T("settings.pluginMarket.saved"));
    }
}
