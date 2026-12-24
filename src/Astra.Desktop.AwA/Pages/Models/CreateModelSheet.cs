using Astra.Api.Contracts;
using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Models;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Models;

/// <summary>
/// The "new model" sheet (web <c>CreateModelSheet</c>): id, name, vendor, context window and the two base prices of a catalog model of the user's own. It
/// closes with the new id; the other fields keep their values for the next one.
/// </summary>
public sealed partial class CreateModelSheet : View
{
    private bool _pending;

    /// <summary>The app's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>What is typed.</summary>
    public CreateModelDraft Draft { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var draft = Draft;
        Node Box(string key, string value, Action<string> changed, string? placeholder = null, bool mono = false, string? hint = null)
            => Ui.Field(Loc.T(key), PricingUi.TextBox(value, changed, mono: mono, name: Loc.T(key), placeholder: placeholder), hint);
        return new Sheet
        {
            Title = Loc.T("models.new"),
            Description = Loc.T("models.newDetail"),
            Body = Ui.Stack(16,
                Box("models.field.id", draft.Id, v => { draft.Id = v; Refresh(); }, "my-model-1", mono: true, Loc.T("models.field.idHint")),
                PricingUi.TwoColumns(
                    Box("models.field.displayName", draft.DisplayName, v => draft.DisplayName = v),
                    Box("models.field.vendor", draft.Vendor, v => { draft.Vendor = v; Refresh(); }, "openai")),
                PricingUi.ThreeColumns(
                    Ui.Field(Loc.T("models.field.contextWindow"), PricingUi.Number(draft.ContextWindow, v => draft.ContextWindow = (long?)v, name: Loc.T("models.field.contextWindow"), integer: true)),
                    Ui.Field(Loc.T("models.field.inputPrice"), PricingUi.Price(draft.InputPrice, v => draft.InputPrice = v, name: Loc.T("models.field.inputPrice"))),
                    Ui.Field(Loc.T("models.field.outputPrice"), PricingUi.Price(draft.OutputPrice, v => draft.OutputPrice = v, name: Loc.T("models.field.outputPrice"))))),
            Footer =
            [
                Ui.CancelButton(),
                Ui.Button(Loc.T("common.create"), Submit, ButtonVariant.Primary, loading: _pending, enabled: draft.CanSubmit, size: ControlSize.Medium),
            ],
        };
    }

    private async void Submit()
    {
        if (_pending || Draft.ToInput() is not { } body) return;
        _pending = true;
        Refresh();
        try
        {
            var created = await Context.Api.PostAsync<ModelInput, ModelDto>("/api/models", body);
            ModelQueries.Invalidate(Context.Queries, created?.Id);
            Draft.ResetAfterCreate();
            CloseSheet(created?.Id);
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Context.Feedback.Error(e.Message);
        }
        finally
        {
            _pending = false;
            Refresh();
        }
    }
}
