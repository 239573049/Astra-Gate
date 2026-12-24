using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Pricing;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Pricing;

/// <summary>Web <c>PricingSourceBadge</c>: where a bill's prices came from (provider override, provider price, official default, none).</summary>
public static class PricingSourceBadge
{
    /// <summary>The badge for a <c>pricingSource</c> value; anything unknown is "none".</summary>
    public static Node Create(string? source, string? priceKey = null)
    {
        var (text, tone) = BillingSimulation.SourceBadge(source, priceKey);
        return Ui.Badge(text, tone);
    }
}

/// <summary>A computed bill (web <c>BillingResultView</c>): the total, where the price came from, a sortable table of items and the server's explanation.</summary>
public sealed partial class BillingResultView : View
{
    /// <summary>The bill.</summary>
    public BillingResultDto? Result { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (Result is not { } result) return new Fragment();
        var rows = BillingSimulation.Rows(result);
        return Ui.Stack(12,
            Ui.Wrap(8, 8,
                Ui.Text(PriceFormat.Nanos(result.TotalNanos), 20, weight: Weight.Medium, cls: "tabular-nums"),
                PricingSourceBadge.Create(result.PricingSource, result.PriceKey),
                result.Priced ? null : Ui.Badge(Loc.T("billing.unpriced"), Tone.Red)),
            rows.Count == 0 ? null : Ui.Table(Loc.T("billing.type"), rows, r => r.Item.TokenType + r.Item.Tier + r.Item.PricedAs,
            [
                new(Loc.T("billing.type"), "type", r => r.Item.TokenType, r => r.TypeText),
                new(Loc.T("billing.tokens"), "tokens", r => r.Item.Tokens, r => r.TokensText, Width: "120px", Numeric: true),
                new(Loc.T("billing.unitPrice"), "unitPrice", r => r.Item.UnitPrice, r => r.UnitPriceText, Width: "140px", Numeric: true),
                new(Loc.T("billing.tier"), "tier", r => r.Item.Tier, Width: "100px"),
                new(Loc.T("billing.cost"), "cost", r => r.Item.CostNanos, r => r.CostText, Width: "110px", Numeric: true),
            ]),
            string.IsNullOrEmpty(result.Description) ? null : Ui.Selectable(result.Description, 12, Ink.Secondary, cls: "leading-relaxed"));
    }
}

/// <summary>
/// "What would this cost?" (web <c>BillingSimulator</c>): prices a usage against a saved model (optionally at one provider) or against a pricing that may
/// not be saved yet. <see cref="ModelId"/> alone prices the saved model, <see cref="Pricing"/> the document.
/// </summary>
public sealed partial class BillingSimulator : View
{
    private readonly Dictionary<string, decimal?> _tokens = BillingSimulation.DefaultTokens();
    private string _provider = "";
    private string _serviceTier = "";
    private DateOnly? _date;
    private TimeOnly? _time;
    private int _cleared;
    private BillingResultDto? _result;
    private string? _error;

    /// <summary>The app's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The saved model to price; null prices <see cref="Pricing"/> alone.</summary>
    public string? ModelId { get; set; }

    /// <summary>A pricing to price (an unsaved edit); null prices the saved model.</summary>
    public JsonNode? Pricing { get; set; }

    /// <inheritdoc />
    protected override Node Render() => Ui.Stack(12,
        PricingUi.TypeGrid(PricingDocument.TokenTypes.Select(type => PricingUi.TypeCell(type,
            PricingUi.Number(_tokens.GetValueOrDefault(type), v => _tokens[type] = v, 112, type, integer: true, minimum: 0)))),
        Ui.Split(
            Ui.Wrap(8, 8,
                string.IsNullOrEmpty(ModelId) ? null : Provider(),
                PricingUi.TextBox(_serviceTier, v => _serviceTier = v, 112, name: Loc.T("simulator.serviceTier"), placeholder: Loc.T("simulator.serviceTier")),
                RequestTime()),
            Ui.AsyncButton(Loc.T("simulator.run"), RunAsync, ButtonVariant.Primary, LucideIconKind.Calculator, size: ControlSize.Medium), top: true),
        _error is null ? null : Ui.Alert(AlertTone.Danger, Loc.T("common.error"), _error),
        _result is null ? null : new BillingResultView { Result = _result });

    private Node Provider()
    {
        var providers = BillingSimulation.ProviderOptions(Use(Context.Providers.Providers).Data);
        return Ui.Choice([new Option("", Loc.T("simulator.official")), .. providers.Select(p => new Option(p.Id, p.Name, p.Detail))], providers.Any(p => p.Id == _provider) ? _provider : "", v =>
        {
            _provider = v;
            Refresh();
        }, 192, Loc.T("simulator.official"), size: ControlSize.Medium);
    }

    /// <summary>The request time (web: one <c>datetime-local</c> input): a date and a 24-hour time; without both the server uses now.</summary>
    private Node RequestTime() => Ui.Tip(Loc.T("simulator.time"), Ui.Row(4,
        new DatePicker
        {
            Key = $"date-{_cleared}", SelectedDate = _date, Placeholder = Loc.T("simulator.pickDate"), Class = "w-[150px] min-w-0", SelectedDateChanged = d =>
            {
                _date = d;
                Refresh();
            },
        },
        _date is null ? null : Ui.IconButton(LucideIconKind.X, Loc.T("simulator.clearDate"), () =>
        {
            _date = null;
            _cleared++;
            Refresh();
        }),
        new TimePicker
        {
            SelectedTime = _time, DefaultTime = null, MinuteStep = 1, ClockFormat = TimePickerClockFormat.TwentyFourHour, Placeholder = Loc.T("simulator.pickTime"), Class = "w-[152px] min-w-0",
            SelectedTimeChanged = t =>
            {
                _time = t;
                Refresh();
            },
        }));

    private async Task RunAsync()
    {
        var when = BillingSimulation.RequestTime(_date, _time, TimeZoneInfo.Local);
        var request = BillingSimulation.BuildRequest(ModelId, Pricing, _provider, _tokens, _serviceTier, when, Loc.Language);
        try
        {
            _result = await Context.Api.PostAsync<BillingSimulateRequest, BillingResultDto>("/api/billing/simulate", request);
            _error = null;
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            _error = e.Message;
            _result = null;
        }
        Refresh();
    }
}
