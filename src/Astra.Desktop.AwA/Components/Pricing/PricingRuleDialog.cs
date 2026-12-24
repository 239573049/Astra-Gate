using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Pricing;

namespace Astra.Desktop.Components.Pricing;

/// <summary>
/// Adding a pricing rule (web <c>PricingRuleDialog</c>): always a sheet, so cancelling never changes the editor's value. It closes with the valid
/// <see cref="PricingRuleDraft"/>, or null. Add is enabled only while the draft is valid.
/// </summary>
public sealed partial class PricingRuleDialog : View
{
    private static readonly string[] DaysZh = ["一", "二", "三", "四", "五", "六", "日"];
    private static readonly string[] DaysEn = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    private PricingRuleDraft? _draft;

    /// <summary>The kind of rule added.</summary>
    public PricingRuleKind Kind { get; set; }

    /// <summary>The service tiers that exist: a new one may not repeat a name.</summary>
    public IReadOnlyList<string> ServiceNames { get; set; } = [];

    /// <inheritdoc />
    protected override Node Render()
    {
        var draft = _draft ??= new PricingRuleDraft(Kind, ServiceNames);
        var (title, description, fields) = Kind switch
        {
            PricingRuleKind.Context => ("pricing.addTier", "pricing.contextTiers.hint", ContextFields(draft)),
            PricingRuleKind.Time => ("pricing.addWindow", "pricing.timeWindows.hint", TimeFields(draft)),
            PricingRuleKind.Service => ("pricing.addServiceTier", "pricing.serviceTiers.hint", Multiplier(draft)),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };
        return new Sheet
        {
            Title = Loc.T(title),
            Description = Loc.T(description),
            Width = 540,
            Body = Ui.Stack(16,
                Ui.Field(Loc.T("pricing.name"), Box(draft.Name, v => draft.Name = v, "pricing.name", mono: false, invalid: draft.NameTaken), error: draft.NameTaken ? Loc.T("pricing.ruleNameTaken") : null),
                fields),
            Footer =
            [
                Ui.CancelButton(),
                Ui.Button(Loc.T("common.add"), () => { if (draft.IsValid) CloseSheet(draft); }, ButtonVariant.Primary, enabled: draft.IsValid, size: ControlSize.Medium),
            ],
        };
    }

    private Action<T> Set<T>(Action<T> change) => v =>
    {
        change(v);
        Refresh();
    };

    private Node Box(string text, Action<string> change, string key, bool mono = true, bool invalid = false, string? placeholder = null)
        => PricingUi.TextBox(text, Set(change), mono: mono, name: Loc.T(key), invalid: invalid, placeholder: placeholder);

    private Node ContextFields(PricingRuleDraft draft) => Ui.Stack(16,
        Ui.Field(Loc.T("pricing.threshold"), PricingUi.Number(draft.Threshold, Set<decimal?>(v => draft.Threshold = v), name: Loc.T("pricing.threshold"), integer: true, minimum: 1)),
        PricingUi.TwoColumns(
            Ui.Field(Loc.T("pricing.tierMode"), PricingUi.Choice(PricingEditor.TierModes(), draft.Mode, Set<string>(v => draft.Mode = v), name: Loc.T("pricing.tierMode"))),
            Ui.Field(Loc.T("pricing.outputPolicy"), PricingUi.Choice(PricingEditor.OutputPolicies(), draft.OutputPolicy, Set<string>(v => draft.OutputPolicy = v), name: Loc.T("pricing.outputPolicy")))),
        PricingUi.TwoColumns([.. PricingRuleDraft.ContextPriceTypes.Select(type =>
        {
            var field = Ui.Field(type, PricingUi.Price(draft.Prices.GetValueOrDefault(type), Set<decimal?>(v => draft.Prices[type] = v), name: type, minimum: 0));
            field.Key = type;
            return field;
        })]));

    private Node TimeFields(PricingRuleDraft draft) => Ui.Stack(16,
        Ui.Field(Loc.T("pricing.timezone"), Box(draft.Timezone, v => draft.Timezone = v, "pricing.timezone", invalid: !draft.TimezoneValid), error: draft.TimezoneValid ? null : Loc.T("pricing.invalidTimezone")),
        PricingUi.ThreeColumns(
            Ui.Field(Loc.T("pricing.start"), Box(draft.Start, v => draft.Start = v, "pricing.start", invalid: !PricingRuleDraft.IsClockTime(draft.Start))),
            Ui.Field(Loc.T("pricing.end"), Box(draft.End, v => draft.End = v, "pricing.end", invalid: !PricingRuleDraft.IsClockTime(draft.End))),
            Multiplier(draft)),
        Ui.Field(Loc.T("pricing.days"), PricingUi.Days(Loc.Language == "zh" ? DaysZh : DaysEn, draft.Days, Set<IReadOnlyList<int>>(days =>
        {
            draft.Days.Clear();
            draft.Days.UnionWith(days);
        }))),
        Ui.Field(Loc.T("pricing.excludeDates"), Box(draft.Excluded, v => draft.Excluded = v, "pricing.excludeDates", placeholder: "2026-10-01, 2026-10-02")));

    private Node Multiplier(PricingRuleDraft draft)
        => Ui.Field(Loc.T("pricing.multiplier"), PricingUi.Number(draft.Multiplier, Set<decimal?>(v => draft.Multiplier = v), name: Loc.T("pricing.multiplier"), minimum: 0));
}
