using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core;
using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Pricing;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// The provider-model edit sheet (web <c>ProviderModelSheet</c>): price source, the linked system model, the three inheritable fields (display name,
/// context, max output) with their origin and reset, and the price — inherited (read-only) or a custom one. The footer deletes the row in place or saves.
/// </summary>
internal sealed partial class ProviderModelSheet : View
{
    private ProviderModelDraft? _draft;
    private string? _json;

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>The row that was pressed; a refetched row that differs replaces the draft.</summary>
    public ProviderModelDto Model { get; set; } = null!;

    protected override Node Render()
    {
        var pm = Use(Api.Models).Data?.FirstOrDefault(m => m.Id == Model.Id) ?? Model;
        var json = Json.SerializeApi(pm);
        if (_draft is null || json != _json) (_draft, _json) = (ProviderModelDraft.From(pm), json);
        var d = _draft;
        return new Sheet
        {
            Title = pm.ModelId,
            Description = Provider.Name,
            Width = 720,
            Body = Ui.Stack(24,
                Ui.Row(8,
                    PricingSourceBadge.Create(pm.PricingSource, pm.PriceKey),
                    pm.Multiplier != 1 && pm.PricingSource != "provider_override" ? Ui.Badge("×" + pm.Multiplier.ToString(CultureInfo.InvariantCulture)) : null),
                Ui.DetailSection(Loc.T("providers.linkedModel"), Ui.Stack(8,
                    DetailUi.Choice(
                        [("", Loc.T("providers.noLink"), null), .. (Use(Api.Catalog).Data ?? []).Select(m => (m.Id, m.Id, (string?)m.DisplayName))],
                        d.Link, v => Edit(x => x with { Link = v }), Loc.T("providers.linkedModel")),
                    ProviderUi.Hint(Loc.T("providers.linkedModelHint")))),
                Ui.DetailSection(Loc.T("providers.overrides"), new Div
                {
                    Class = "grid grid-cols-3 gap-3 [&>*]:min-w-0",
                    Children =
                    [
                        Field(d, "displayName", Loc.T("models.field.displayName"), name =>
                            DetailUi.Box(d.Get("displayName")?.GetValue<string>(), v => Edit(x => x.With("displayName", v.Length > 0 ? JsonValue.Create(v) : null)), name, placeholder: pm.Effective.DisplayName)),
                        Field(d, "contextWindow", Loc.T("models.field.contextWindow"), name => Tokens(d, "contextWindow", name, pm.Effective.ContextWindow)),
                        Field(d, "maxOutputTokens", Loc.T("models.field.maxOutputTokens"), name => Tokens(d, "maxOutputTokens", name, pm.Effective.MaxOutputTokens)),
                    ],
                }),
                Ui.DetailSection(Loc.T("providers.price"), Price(d), Ui.LabeledToggle(d.CustomPrice, on => Edit(x => x.WithCustomPrice(on)), Loc.T("providers.customPrice"), captionFirst: true))),
            FooterLeading = new ConfirmMorph
            {
                Label = Loc.T("providers.removeModelShort"),
                Icon = Lucide.Document(LucideIconKind.Trash2),
                Prompt = Loc.T("providers.removeModel", ("id", pm.ModelId)),
                ConfirmLabel = Loc.T("common.delete"),
                CancelLabel = Loc.T("common.cancel"),
                PendingLabel = Loc.T("common.deleting"),
                DoneLabel = Loc.T("common.deleted"),
                ErrorLabel = Loc.T("common.error"),
                RetryLabel = Loc.T("common.retry"),
                ConfirmAction = async () =>
                {
                    await Api.DeleteModelAsync(pm.Id);
                    CloseSheet();
                },
            },
            Footer = [Ui.CancelButton(), DetailUi.Run(Loc.T("common.save"), SaveAsync, enabled: d.IsDirty)],
        };
    }

    private void Edit(Func<ProviderModelDraft, ProviderModelDraft> change)
    {
        if (_draft is not null) _draft = change(_draft);
        Refresh();
    }

    // Caption, where the value comes from, reset (when overridden), the input.
    private Node Field(ProviderModelDraft d, string key, string label, Func<string, Node> input) => Ui.Stack(4,
        new Div
        {
            Class = "flex min-h-7 min-w-0 flex-row items-center justify-between gap-2",
            Children =
            [
                Ui.Text(label, 13, weight: Weight.Medium),
                Ui.Row(4,
                    d.OriginOf(key) switch
                    {
                        FieldOrigin.Overridden => Ui.Badge(Loc.T("origin.overridden"), Tone.Orange),
                        FieldOrigin.Inherited => Ui.Badge(Loc.T("origin.inherited")),
                        FieldOrigin.Unset => Ui.Badge(Loc.T("origin.unset"), Tone.Red),
                        _ => throw new ArgumentOutOfRangeException(nameof(d)),
                    },
                    d.Get(key) is null ? null : Ui.IconButton(LucideIconKind.RotateCcw, Loc.T("origin.reset"), () => Edit(x => x.With(key, null)))),
            ],
        },
        input(label));

    private Node Tokens(ProviderModelDraft d, string key, string name, long? effective)
        => DetailUi.Number(d.Get(key) is JsonValue v && v.TryGetValue<long>(out var n) ? n : null, value => Edit(x => x.With(key, value is { } t ? JsonValue.Create((long)t) : null)), name, null, integer: true,
            placeholder: effective?.ToString(CultureInfo.InvariantCulture));

    private Node Price(ProviderModelDraft d) => Ui.Stack(12,
        ProviderUi.Hint(Loc.T(d.CustomPrice ? "providers.customPriceHint" : "providers.inheritedPriceHint")),
        d.CustomPrice ? Ui.Card(new PricingEditor { Value = d.Get("pricing")?.DeepClone(), Changed = v => Edit(x => x.With("pricing", v?.DeepClone())) }, 16)
        : d.Model.EffectivePricing is { } inherited ? DetailUi.Json(PricingDocument.PrettyJson(inherited), 10)
        : Ui.Alert(AlertTone.Warning, Loc.T("pricingSource.none")));

    private async Task SaveAsync()
    {
        if (_draft is not { } d || !await PdRun.TryAsync(Context, () => Api.UpdateModelAsync(d.Model.Id, d.Body()))) return;
        Context.Feedback.Success(Loc.T("common.saved"));
        CloseSheet();
    }
}
