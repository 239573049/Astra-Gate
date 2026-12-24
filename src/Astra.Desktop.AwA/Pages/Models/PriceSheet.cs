using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Models;
using Astra.Desktop.Core.Pricing;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Models;

/// <summary>
/// Adds or edits one provider price of a model (web <c>PriceSheet</c>): the price key (a known one that is not taken, or a custom one; fixed when editing),
/// the optional upstream model id and a <see cref="PricingEditor"/>.
/// </summary>
public sealed partial class PriceSheet : View
{
    private bool _started;
    private string _key = "";
    private string _upstream = "";
    private JsonNode? _pricing;
    private bool _saving;

    /// <summary>The app's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The known price keys.</summary>
    public Query<List<PriceKeyInfo>> PriceKeys { get; set; } = null!;

    /// <summary>The model.</summary>
    public ModelDetailDto Model { get; set; } = null!;

    /// <summary>The price edited; null adds one.</summary>
    public ModelPriceDto? Editing { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (!_started)
        {
            _started = true;
            _key = Editing?.PriceKey ?? "";
            _upstream = Editing?.UpstreamModelId ?? "";
            // A new provider price starts from the model's own.
            _pricing = Editing is null ? Model.Pricing?.DeepClone() ?? PricingDocument.Empty().ToNode() : Editing.Pricing?.DeepClone();
        }
        var isNew = Editing is null;
        return new Sheet
        {
            Title = isNew ? Loc.T("models.addPrice") : Loc.T("models.editPrice", ("key", _key)),
            Description = Loc.T("models.priceSheetDetail"),
            Width = 680,
            Body = Ui.Stack(16,
                PricingUi.TwoColumns(
                    Ui.Field(Loc.T("providers.priceKey"), isNew ? KnownKeys() : PricingUi.TextBox(_key, _ => { }, mono: true, name: Loc.T("providers.priceKey"), enabled: false)),
                    Ui.Field(Loc.T("models.upstreamId"), PricingUi.TextBox(_upstream, v => _upstream = v, mono: true, name: Loc.T("models.upstreamId"), placeholder: Model.Id), Loc.T("models.upstreamIdHint"))),
                isNew
                    ? PricingUi.TextBox(_key, v =>
                    {
                        _key = v.Trim();
                        Refresh();
                    }, mono: true, name: Loc.T("models.customPriceKey"), placeholder: Loc.T("models.customPriceKey"))
                    : null,
                new PricingEditor
                {
                    Value = _pricing,
                    Changed = v =>
                    {
                        _pricing = v;
                        Refresh();
                    },
                }),
            Footer =
            [
                Ui.CancelButton(),
                Ui.Button(Loc.T("common.save"), Save, ButtonVariant.Primary, loading: _saving, enabled: _key.Length > 0 && _pricing is not null, size: ControlSize.Medium),
            ],
        };
    }

    private Node KnownKeys()
    {
        var taken = Model.ProviderPrices.Select(p => p.PriceKey).ToHashSet(StringComparer.Ordinal);
        return Ui.Choice((Use(PriceKeys).Data ?? []).Select(k => new Option(k.PriceKey, k.Label, k.PriceKey, Enabled: !taken.Contains(k.PriceKey))), _key, v =>
        {
            _key = v;
            Refresh();
        }, null, Loc.T("providers.priceKey"), Loc.T("models.pickPriceKey"), size: ControlSize.Medium);
    }

    private async void Save()
    {
        if (_pricing is null || _key.Length == 0 || _saving) return;
        _saving = true;
        Refresh();
        try
        {
            var body = new ModelPriceInput(string.IsNullOrEmpty(_upstream) ? null : _upstream, _pricing.DeepClone());
            await Context.Api.PutAsync<ModelPriceInput, ModelPriceDto>(ModelCatalog.DetailPath(Model.Id) + "/prices/" + ApiClient.Enc(_key), body);
            ModelQueries.Invalidate(Context.Queries, Model.Id);
            Context.Feedback.Success(Loc.T("common.saved"));
            CloseSheet();
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Context.Feedback.Error(e.Message);
        }
        finally
        {
            _saving = false;
            Refresh();
        }
    }
}
