using System.Text.Json.Nodes;
using Astra.Desktop.Core.Currency;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Pricing;

namespace Astra.Desktop.Components.Pricing;

/// <summary>
/// The structured form and the raw JSON editor of a pricing schedule (web <c>PricingEditor</c>): the base token prices and a per-request price, context
/// tiers, time windows, service tiers and notes; every rule is added through <see cref="PricingRuleDialog"/>. The value is the pricing JSON the admin API
/// carries (storage format); prices are <see cref="decimal"/>s and never go through a float.
/// </summary>
public sealed partial class PricingEditor : View
{
    private static readonly string[] DaysZh = ["一", "二", "三", "四", "五", "六", "日"];
    private static readonly string[] DaysEn = ["M", "T", "W", "T", "F", "S", "S"];
    private static readonly string[] TierPriceTypes = ["input", "cache_read", "output"];

    private PricingDocument? _doc;
    private JsonNode? _seen;
    private bool _ready;
    private bool _json;
    private string _jsonText = "";
    private string? _jsonError;
    private int _shape;

    /// <summary>The pricing shown; null is "no price". The page stores what <see cref="Changed"/> reports and hands it back here.</summary>
    public JsonNode? Value { get; set; }

    /// <summary>Raised after every edit with a copy of the new pricing; null when the price was removed.</summary>
    public Action<JsonNode?>? Changed { get; set; }

    /// <summary>Whether the price may be removed and, when absent, added through a sheet (a model's system price). Without it null is an empty schedule.</summary>
    public bool AllowEmpty { get; set; }

    /// <summary>Shows the value (form or JSON) without letting it be edited.</summary>
    public bool IsReadOnly { get; set; }

    private PricingDocument Current => _doc ?? PricingDocument.Empty();

    internal static (string, string)[] TierModes() => [("whole", Loc.T("pricing.mode.whole")), ("progressive", Loc.T("pricing.mode.progressive"))];

    internal static (string, string)[] OutputPolicies() => [("highest", Loc.T("pricing.output.highest")), ("base", Loc.T("pricing.output.base"))];

    /// <inheritdoc />
    protected override Node Render()
    {
        Take();
        if (_doc is null && !_json && AllowEmpty) return None();
        return _json ? Ui.Stack(16, Header(), Json()) : Ui.Stack(16, Header(), Base(), ContextTiers(), TimeWindows(), ServiceTiers(), Notes());
    }

    // ---------- the value ----------

    private void Take()
    {
        if (_ready && ReferenceEquals(_seen, Value)) return;
        _ready = true;
        _seen = Value;
        var incoming = PricingDocument.FromNode(Value);
        if (_doc is null ? incoming is null : incoming is not null && PricingDocument.Same(_doc.ToNode(), incoming.ToNode())) return;
        _doc = incoming;
        _jsonError = null;
        _shape++;
        if (_json) _jsonText = _doc?.Pretty() ?? "";
    }

    // The prop follows the edit, so a page that puts the earlier value back is seen as a change.
    private static void Follow(PricingEditor editor, JsonNode? value) => editor.Value = value;

    private void Commit(PricingDocument? next, bool reshaped = false)
    {
        if (next is not null && _doc is not null && !reshaped && PricingDocument.Same(next.ToNode(), _doc.Compacted().ToNode())) return;
        _doc = next;
        if (reshaped) _shape++;
        Report(next?.ToNode());
    }

    private void Report(JsonNode? node)
    {
        _seen = node;
        Follow(this, node);
        Changed?.Invoke(node?.DeepClone());
        Refresh();
    }

    private void EditRule(string section, int index, Action<JsonObject> edit) => Commit(Current.WithRule(section, index, edit));

    private async void AddRule(PricingRuleKind kind)
    {
        var names = Current.ServiceTierNames;
        if (await Overlays.ShowAsync<PricingRuleDraft>(() => new PricingRuleDialog { Kind = kind, ServiceNames = names }) is { } draft && draft.Apply(Current) is { } next) Commit(next, reshaped: true);
    }

    private async void AddPricing()
    {
        if (await Overlays.ShowAsync<JsonNode>(() => new NewPricingSheet()) is { } pricing) Commit(PricingDocument.FromNode(pricing), reshaped: true);
    }

    // ---------- frame ----------

    private Node None() => PricingUi.Panel(Ui.Split(Ui.Text(Loc.T("pricing.none"), 13, Ink.Secondary, wrap: true),
        IsReadOnly ? null : Ui.Button(Loc.T("pricing.add"), AddPricing, ButtonVariant.Primary, LucideIconKind.Plus), 12), 16);

    private Node Header()
    {
        var currency = DisplayMoney.Current;
        return Ui.Split(
            Ui.Row(8,
                Ui.Segmented([("form", Loc.T("pricing.mode.form")), ("json", "JSON")], _json ? "json" : "form", mode =>
                {
                    _json = mode == "json";
                    if (_json) _jsonText = _doc?.Pretty() ?? "";
                    _jsonError = null;
                    Refresh();
                }, Loc.T("pricing.editMode")),
                Ui.Note(currency.IsUsd ? Loc.T("pricing.unit") : Loc.T("pricing.unitIn", ("code", currency.Code)))),
            AllowEmpty && !IsReadOnly ? Ui.Button(Loc.T("pricing.remove"), () => Commit(null, reshaped: true), ButtonVariant.Danger) : null);
    }

    private Node Json() => Ui.Field("JSON", Ui.Area(_jsonText, text =>
    {
        _jsonText = text;
        var (value, error) = PricingDocument.Parse(text);
        _jsonError = error;
        if (error is null && value is not null)
        {
            _doc = value;
            Report(value.ToNode());
        }
        Refresh();
    }, name: "JSON", mono: true, height: 340, readOnly: IsReadOnly), error: _jsonError);

    private static Node Section(string title, Node? action, Node? body, string? hint = null)
        => new Div { Class = "min-w-0", Children = [new Div { Class = "mb-2 min-w-0", Children = [Ui.Split(Ui.Text(title, 13, weight: Weight.Medium), action)] }, hint is null ? null : Ui.Note(hint, cls: "mb-2"), body] };

    private Node? AddButton(string key, PricingRuleKind kind) => IsReadOnly ? null : Ui.Button(Loc.T(key), () => AddRule(kind), ButtonVariant.Ghost, LucideIconKind.Plus);

    private Node? RemoveButton(Func<PricingDocument> remove)
        => IsReadOnly ? null : Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Commit(remove(), reshaped: true));

    // Rows are keyed by position, renewed whenever one was added or removed: a box never carries over a half-typed text to its neighbour.
    private Node Rule(int index, Node content)
    {
        var card = PricingUi.Panel(content);
        card.Key = $"{_shape}-{index}";
        return card;
    }

    // ---------- sections ----------

    private Node Base() => Section(Loc.T("pricing.base"), null, PricingUi.TypeGrid(
    [
        .. PricingDocument.TokenTypes.Select(type => PricingUi.TypeCell(type, PricingUi.Price(Current.BasePrice(type), v => Commit(Current.WithBasePrice(type, v)), 112, type, readOnly: IsReadOnly))),
        PricingUi.TypeCell(Loc.T("pricing.perRequest"), PricingUi.Price(Current.PerRequest, v => Commit(Current.WithPerRequest(v)), 112, Loc.T("pricing.perRequest"), readOnly: IsReadOnly), mono: false),
    ]));

    private Node ContextTiers()
    {
        var count = Current.Count(PricingDocument.ContextTiersKey);
        return Section(Loc.T("pricing.contextTiers"), AddButton("pricing.addTier", PricingRuleKind.Context),
            Ui.Stack(8, [.. Enumerable.Range(0, count).Select(ContextTier)]), count == 0 ? Loc.T("pricing.contextTiers.hint") : null);
    }

    private Node ContextTier(int i)
    {
        const string section = PricingDocument.ContextTiersKey;
        var rule = Current.Rule(section, i);
        return Rule(i, Ui.Stack(8,
            Ui.Split(Ui.Wrap(8, 8,
                PricingUi.TextBox(rule.Text("name"), v => EditRule(section, i, r => r["name"] = v), 112, name: Loc.T("pricing.name"), placeholder: Loc.T("pricing.name"), readOnly: IsReadOnly),
                Ui.Text(Loc.T("pricing.threshold"), 12, Ink.Secondary),
                PricingUi.Number(rule.Whole("threshold_input_tokens"), v => EditRule(section, i, r => r["threshold_input_tokens"] = JsonValue.Create((long)(v ?? 0))), 112,
                    Loc.T("pricing.threshold"), integer: true, readOnly: IsReadOnly),
                PricingUi.Choice(TierModes(), rule.Text("mode"), v => EditRule(section, i, r => r["mode"] = v), 144, Loc.T("pricing.tierMode"), !IsReadOnly),
                PricingUi.Choice(OutputPolicies(), rule.Text("output_policy"), v => EditRule(section, i, r => r["output_policy"] = v), 160, Loc.T("pricing.outputPolicy"), !IsReadOnly)),
                RemoveButton(() => Current.WithoutRule(section, i)), top: true),
            Ui.Wrap(16, 6, [.. TierPriceTypes.Select(type =>
            {
                var cell = Ui.Row(8, Ui.Text(type, 11, Ink.Secondary, mono: true),
                    PricingUi.Price(rule.Price(type), v => EditRule(section, i, r => SetPrice(r, type, v)), 96, type, readOnly: IsReadOnly));
                cell.Key = type;
                return cell;
            })])));
    }

    // A cleared box stays an explicit null, like the web's.
    private static void SetPrice(JsonObject rule, string type, decimal? price)
    {
        if (rule["prices"] is not JsonObject prices) rule["prices"] = prices = new JsonObject();
        prices[type] = PriceNumber.ToNode(price);
    }

    private Node TimeWindows()
    {
        var count = Current.Count(PricingDocument.TimeWindowsKey);
        return Section(Loc.T("pricing.timeWindows"), AddButton("pricing.addWindow", PricingRuleKind.Time),
            Ui.Stack(8, [.. Enumerable.Range(0, count).Select(TimeWindow)]), count == 0 ? Loc.T("pricing.timeWindows.hint") : null);
    }

    private Node TimeWindow(int i)
    {
        const string section = PricingDocument.TimeWindowsKey;
        var rule = Current.Rule(section, i);
        Node Field(string field, double width, string name, bool mono = true, string? placeholder = null, bool clock = false)
            => PricingUi.TextBox(rule.Text(field), v => EditRule(section, i, r => r[field] = v), width, mono, Loc.T(name), placeholder, IsReadOnly, clock && !PricingRuleDraft.IsClockTime(rule.Text(field)));
        return Rule(i, Ui.Stack(8,
            Ui.Split(Ui.Wrap(8, 8,
                Field("name", 96, "pricing.name", mono: false, placeholder: Loc.T("pricing.name")),
                Field("timezone", 160, "pricing.timezone", placeholder: "Asia/Shanghai"),
                Field("start", 110, "pricing.start", clock: true),
                Ui.Text("–", 13, Ink.Muted),
                Field("end", 110, "pricing.end", clock: true),
                Ui.Text("×", 12, Ink.Secondary),
                PricingUi.Number(rule.Number("multiplier"), v => EditRule(section, i, r => r["multiplier"] = PriceNumber.ToNode(v)), 80, Loc.T("pricing.multiplier"), readOnly: IsReadOnly)),
                RemoveButton(() => Current.WithoutRule(section, i)), top: true),
            Ui.Wrap(8, 4,
                PricingUi.Days(Loc.Language == "zh" ? DaysZh : DaysEn, rule.Days(), days => EditRule(section, i, r => r["days"] = days.Count == 7 ? null : List(days.Select(d => (JsonNode?)JsonValue.Create(d)))), !IsReadOnly),
                PricingUi.TextBox(string.Join(", ", rule.ExcludeDates()), v => EditRule(section, i, r =>
                {
                    var dates = PricingRuleDraft.SplitDates(v);
                    r["exclude_dates"] = dates.Count > 0 ? List(dates.Select(d => (JsonNode?)JsonValue.Create(d))) : null;
                }), 220, true, Loc.T("pricing.excludeDates"), Loc.T("pricing.excludeDates"), IsReadOnly))));
    }

    private static JsonArray List(IEnumerable<JsonNode?> items) => new([.. items]);

    private Node ServiceTiers()
    {
        var tiers = Current.ServiceTiers;
        return Section(Loc.T("pricing.serviceTiers"), AddButton("pricing.addServiceTier", PricingRuleKind.Service),
            Ui.Stack(6, [.. tiers.Select((tier, i) =>
            {
                var row = Ui.Row(8,
                    PricingUi.TextBox(tier.Name, v =>
                    {
                        var renamed = Current.WithServiceTierRenamed(i, v);
                        // renaming onto another tier's name merges the two
                        Commit(renamed, reshaped: renamed.Count(PricingDocument.ServiceTiersKey) != tiers.Count);
                    }, 144, true, Loc.T("pricing.name"), readOnly: IsReadOnly),
                    Ui.Text("×", 12, Ink.Secondary),
                    PricingUi.Number(tier.Multiplier, v => Commit(Current.WithServiceTierMultiplier(i, v)), 96, Loc.T("pricing.multiplier"), readOnly: IsReadOnly),
                    tier.HasOwnPrices ? Ui.Note(Loc.T("pricing.hasOwnPrices")) : null,
                    RemoveButton(() => Current.WithoutServiceTier(i)));
                row.Key = $"{_shape}-{i}";
                return row;
            })]), tiers.Count == 0 ? Loc.T("pricing.serviceTiers.hint") : null);
    }

    private Node Notes() => Ui.Field(Loc.T("pricing.notes"),
        Ui.Area(Current.Notes, v => Commit(Current.WithNotes(v)), name: Loc.T("pricing.notes"), height: 110, readOnly: IsReadOnly));
}

/// <summary>"Add pricing" of a model without a price: an editor over an empty schedule, whose result is the pricing.</summary>
internal sealed partial class NewPricingSheet : View
{
    private JsonNode? _pricing = PricingDocument.Empty().ToNode();

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("pricing.add"),
        Width = 660,
        Body = new PricingEditor
        {
            Value = _pricing,
            Changed = v =>
            {
                _pricing = v;
                Refresh();
            },
        },
        Footer = [Ui.CancelButton(), Ui.Button(Loc.T("common.add"), () => CloseSheet(_pricing), ButtonVariant.Primary, size: ControlSize.Medium)],
    };
}
