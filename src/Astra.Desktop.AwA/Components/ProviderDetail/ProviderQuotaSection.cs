using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Pricing;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// Balance / quota query of an API-key provider (web <c>ProviderQuotaSection</c>): pick a built-in template or write a custom request with a declarative
/// extractor, test it unsaved, query now, and see the stored snapshot. The form is a working copy (<see cref="QuotaForm"/>) that starts over when the
/// saved configuration changed; a query only changes the snapshot and keeps the edits.
/// </summary>
internal sealed partial class ProviderQuotaSection : View
{
    private QuotaForm? _saved;
    private QuotaForm _form = null!;

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>Whether the section is on screen.</summary>
    public bool Active { get; set; }

    protected override Node Render()
    {
        var config = Provider.QuotaConfig;
        var saved = QuotaForm.From(config);
        if (_saved is null || !saved.Same(_saved)) _form = saved;
        _saved = saved;
        var templates = (Active ? Use(Api.QuotaTemplates) : Api.QuotaTemplates).Data ?? [];
        var parameters = _form.ParamsFor(templates, config.SuggestedTemplate);
        var dirty = !_form.Same(saved);
        return RowBuilder.Group(Loc.T("providers.quota.title"), Loc.T("providers.quota.footer"),
        [
            DetailUi.Row(Loc.T("providers.quota.enable"), Loc.T("providers.quota.enableHint"), Ui.Toggle(_form.Enabled, on => Edit(f => f with { Enabled = on }), Loc.T("providers.quota.enable"))),
            DetailUi.Row(Loc.T("providers.quota.template"), null, DetailUi.Choice(
                QuotaForm.TemplateOptions(templates, config.SuggestedTemplate), _form.Template, v => Edit(f => f.WithTemplate(v, templates, config.SuggestedTemplate)), Loc.T("providers.quota.template"), 256)),
            .. parameters.Select(Parameter),
            parameters.Count == 0 ? null : new Div { Class = "px-4 pb-2", Children = [ProviderUi.Hint(Loc.T("providers.quota.paramsHint"))] },
            _form.IsCustom ? Custom() : null,
            DetailUi.Row(Loc.T("providers.quota.interval"), Loc.T("providers.quota.intervalHint", ("value", QuotaForm.IntervalNow(config))),
                DetailUi.Number(_form.IntervalMinutes, v => Edit(f => f with { IntervalMinutes = v }), Loc.T("providers.quota.interval"), integer: true, min: 0)),
            DetailUi.Row(Loc.T("providers.quota.timeout"), null, DetailUi.Number(_form.TimeoutSec, v => Edit(f => f with { TimeoutSec = v }), Loc.T("providers.quota.timeout"), integer: true, min: 1)),
            DetailUi.Row(Loc.T("providers.quota.baseUrl"), Loc.T("providers.quota.baseUrlHint"),
                DetailUi.Box(_form.BaseUrl, v => Edit(f => f with { BaseUrl = v }), Loc.T("providers.quota.baseUrl"), 256, Provider.Endpoints.FirstOrDefault()?.BaseUrl, mono: true)),
            Ui.Pad(Ui.Wrap(8, 8,
                Ui.AsyncButton(Loc.T("common.save"), SaveAsync, ButtonVariant.Primary, enabled: dirty),
                Ui.AsyncButton(Loc.T("providers.quota.test"), TestAsync, icon: LucideIconKind.FlaskConical, tip: Loc.T("providers.quota.testDesc")),
                Ui.AsyncButton(Loc.T("providers.quota.fetch"), FetchAsync, icon: LucideIconKind.Gauge, enabled: !dirty))),
            new Div { Class = "px-4 pt-3 pb-4", Children = [new QuotaSnapshotView { Snapshot = Provider.Quota, CheckedAt = Provider.QuotaCheckedAtUtc, Now = Context.Clock.Now }] },
        ]);
    }

    private void Edit(Func<QuotaForm, QuotaForm> change)
    {
        _form = change(_form);
        Refresh();
    }

    private Node Parameter(QuotaParamSpecDto p)
    {
        var label = Loc.T("providers.quota.param." + p.Name);
        var stored = p.Secret && Provider.QuotaConfig.Secrets.Contains(p.Name);
        return new SettingsRow
        {
            Key = "param-" + p.Name,
            LabelNode = DetailUi.Label(label),
            Detail = stored ? Loc.T("providers.quota.secretStored") : null,
            Trailing =
            [
                p.Secret
                    ? DetailUi.Secret(_form.Secrets.GetValueOrDefault(p.Name), v => Edit(f => f.WithSecret(p.Name, v)), label, 256, stored ? "••••••••" : "")
                    : DetailUi.Box(_form.Params.GetValueOrDefault(p.Name), v => Edit(f => f.WithParam(p.Name, v)), label, 256, mono: true),
            ],
        };
    }

    private Node Custom() => Ui.Pad(Ui.Stack(12,
        Ui.Row(8,
            DetailUi.Choice([("GET", "GET"), ("POST", "POST")], _form.Method, v => Edit(f => f with { Method = v }), Loc.T("providers.quota.method"), 112),
            Ui.Grow(DetailUi.Box(_form.Url, v => Edit(f => f with { Url = v }), Loc.T("providers.quota.url"), mono: true)),
            DetailUi.Choice([("provider", Loc.T("providers.quota.auth.provider")), ("none", Loc.T("providers.quota.auth.none"))], _form.Auth, v => Edit(f => f with { Auth = v }), Loc.T("providers.quota.auth"), 208)),
        ProviderUi.Hint(Loc.T("providers.quota.urlHint")),
        ProviderUi.Labeled(Loc.T("providers.quota.headers"), Ui.Area(_form.Headers, v => Edit(f => f with { Headers = v }), 3, Loc.T("providers.quota.headers"), mono: true, height: 76)),
        ProviderUi.Labeled(Loc.T("providers.quota.extract"), Ui.Area(_form.Extract, v => Edit(f => f with { Extract = v }), 8, Loc.T("providers.quota.extract"), mono: true, height: 176)),
        ProviderUi.Hint(Loc.T("providers.quota.extractHint"))));

    private JsonObject? Input()
    {
        var body = _form.ToInput(out var error);
        if (body is null) Context.Feedback.Error(error!);
        return body;
    }

    private async Task SaveAsync()
    {
        if (Input() is not { } body) return;
        var turnedOn = _form.Enabled && !Provider.QuotaConfig.Enabled;
        if (!await PdRun.TryAsync(Context, () => Api.SaveQuotaConfigAsync(body))) return;
        Context.Feedback.Success(Loc.T("common.saved"));
        // freshly enabled: show a balance right away instead of waiting for the background refresh
        if (turnedOn) await FetchAsync();
    }

    private async Task TestAsync()
    {
        if (Input() is not { } body) return;
        ProviderQuotaTestDto? result = null;
        if (await PdRun.TryAsync(Context, async () => result = await Api.TestQuotaAsync(body)) && result is not null)
            _ = Overlays.ShowAsync(() => new QuotaTestSheet { Result = result, Now = Context.Clock.Now });
    }

    private Task FetchAsync() => PdRun.TryAsync(Context, () => Api.FetchQuotaAsync());
}

/// <summary>What the unsaved query answered (web: the sheet at the end of <c>ProviderQuotaSection</c>).</summary>
internal sealed partial class QuotaTestSheet : View
{
    public ProviderQuotaTestDto Result { get; set; } = null!;

    /// <summary>Times are relative to it.</summary>
    public DateTimeOffset Now { get; set; }

    protected override Node Render()
    {
        var r = Result;
        return new Sheet
        {
            Title = Loc.T("providers.quota.test"),
            Description = Loc.T("providers.quota.testDesc"),
            Width = 560,
            Body = Ui.Stack(12,
                r.Ok
                    ? Ui.Alert(AlertTone.Success, Loc.T("providers.quota.testOk"))
                    : Ui.Alert(AlertTone.Danger, Loc.T("providers.quota.testFailed"), content: Ui.Stack(8,
                        Ui.Note(QuotaText.FailureText((r.ErrorCode, r.Error ?? "")), Ink.Foreground, 13),
                        string.IsNullOrEmpty(r.Error) || string.IsNullOrEmpty(r.ErrorCode) ? null : ProviderUi.Hint(r.Error, Ink.Secondary))),
                string.IsNullOrEmpty(r.Url) ? null : Ui.KeyValue(Loc.T("providers.quota.requestUrl"), r.Url, mono: true),
                r.HttpStatus is { } status ? Ui.KeyValue(Loc.T("providers.quota.httpStatus"), status.ToString(CultureInfo.InvariantCulture)) : null,
                r.Snapshot is null ? null : Ui.Stack(4, ProviderUi.Secondary(Loc.T("providers.quota.extracted")), new QuotaSnapshotView { Snapshot = r.Snapshot, Now = Now }),
                r.Raw is null ? null : Ui.Stack(4, ProviderUi.Secondary(Loc.T("providers.quota.rawResponse")), DetailUi.Json(PricingDocument.PrettyJson(r.Raw), 15))),
        };
    }
}

/// <summary>A snapshot's plans (one line each), label and age, and a newer failure above the last good result (web <c>QuotaSnapshotView</c>).</summary>
internal sealed partial class QuotaSnapshotView : View
{
    /// <summary>The stored JSON.</summary>
    public JsonObject? Snapshot { get; set; }

    /// <summary>When it was last asked for: tells "never queried" from "queried, nothing stored".</summary>
    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>Times are relative to it.</summary>
    public DateTimeOffset Now { get; set; }

    protected override Node Render()
    {
        var snapshot = QuotaSnapshot.Parse(Snapshot);
        if (snapshot is null && CheckedAt is null) return Ui.Text(Loc.T("providers.quota.never"), 12, Ink.Muted);
        var plans = snapshot?.Plans ?? [];
        var failure = QuotaText.Failure(snapshot);
        var label = snapshot?.PlanLabel;
        var at = snapshot?.FetchedAt;
        return Ui.Stack(8,
            failure is { } f
                ? Ui.Alert(AlertTone.Warning, Loc.T("providers.quota.failed", ("error", QuotaText.FailureText(f))), content: Ui.Stack(4,
                    ProviderUi.Hint(f.Message, Ink.Foreground),
                    plans.Count > 0 ? ProviderUi.Hint(Loc.T("providers.quota.lastGood"), Ink.Foreground) : null))
                : null,
            snapshot?.IsValid == false ? Ui.Alert(AlertTone.Warning, Loc.T("providers.quota.invalid"), snapshot.InvalidMessage) : null,
            plans.Count == 0 ? null : Ui.Stack(4, [.. plans.Select((p, i) => new Div
            {
                Key = i,
                Class = "flex flex-row flex-wrap items-center gap-x-2 gap-y-0.5",
                Children =
                [
                    string.IsNullOrEmpty(p.Name) ? null : Ui.Badge(p.Name),
                    Ui.Text(QuotaText.PlanPhrase(p) ?? "—", 13, cls: "tabular-nums"),
                    QuotaTimes.PlanResets(p, Now) is { } resets ? Ui.Text(resets, 11, Ink.Muted) : null,
                    string.IsNullOrEmpty(p.Extra) ? null : Ui.Text(p.Extra, 11, Ink.Muted),
                ],
            })]),
            string.IsNullOrEmpty(label) && at is null ? null : Ui.Wrap(8, 2,
                string.IsNullOrEmpty(label) ? null : Ui.Badge(label, Tone.Accent),
                at is null ? null : Ui.Text(Loc.T("providers.quota.fetchedAt", ("time", QuotaTimes.UpdatedAgo(at, Now, Loc.Language, Loc.T("tray.justNow")) ?? "")), 11, Ink.Muted)));
    }
}
