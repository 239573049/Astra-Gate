using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// A codex account's rate-limit reset cards (web SubscriptionResetCredits.tsx): the upstream list (available / redeemed / expired, each with its expiry),
/// fetched live while shown because a card is used up or expires; "use" asks first and the server refreshes the quota after.
/// </summary>
internal sealed partial class SubscriptionResetCreditsView : View
{
    private string? _pending;

    public AccountsApi Api { get; set; } = null!;

    public IFeedback Feedback { get; set; } = null!;

    public ProviderAccountDto Account { get; set; } = null!;

    public string ProviderId { get; set; } = "";

    protected override Node Render()
    {
        var query = Api.ResetCredits(Account.Id);
        // Asked only while the login is active.
        if (Account.Status == "active") Use(query);
        return RowBuilder.Group(Loc.T("providers.subscription.credits.title"), Loc.T("providers.subscription.credits.footer"), [.. Rows(query)]);
    }

    private IEnumerable<Node> Rows(Query<JsonObject> query)
    {
        if (query.IsLoading) yield return Ui.Pad(Ui.Loading(), y: 16);
        if (query.IsError && !query.HasData) yield return Ui.Pad(Ui.Note(Loc.T("providers.subscription.credits.unavailable"), Ink.Secondary));
        if (!query.HasData) yield break;
        var list = ResetCreditList.Parse(query.Data);
        if (list.Credits.Count == 0)
        {
            yield return AccountsUi.Centered(Loc.T("providers.subscription.credits.none"));
            yield break;
        }
        foreach (var card in list.Credits) yield return Row(card);
        yield return Ui.Pad(AccountsUi.Note(Loc.T("providers.subscription.credits.availableCount", ("count", list.AvailableCount))), y: 8);
    }

    private SettingsRow Row(ResetCredit card)
    {
        var details = new List<string>();
        if (!string.IsNullOrEmpty(card.Description)) details.Add(card.Description);
        if (card.ExpiresAt is { } exp) details.Add(Loc.T("providers.subscription.credits.expires", ("when", SettingsFormat.Full(exp, Loc.Language))));
        if (card.RedeemedAt is { } red) details.Add(Loc.T("providers.subscription.credits.redeemedAt", ("when", SettingsFormat.Full(red, Loc.Language))));
        if (card.SupportedByPlan == false) details.Add(Loc.T("providers.subscription.credits.notInPlan"));
        return new SettingsRow
        {
            Key = card.Id,
            LabelNode = Ui.Row(8, Ui.Icon(LucideIconKind.Gift, 14, Ink.Secondary), Ui.Text(card.Name)),
            Detail = details.Count == 0 ? null : string.Join(" · ", details),
            Class = card.Spent ? "opacity-55" : null,
            Trailing =
            [
                Ui.Badge(Loc.T("providers.subscription.credits.status." + card.Status), card.Status switch { "available" => Tone.Green, "expired" => Tone.Orange, _ => Tone.Neutral }),
                Ui.Button(Loc.T("providers.subscription.credits.consume"), () => _ = SpendAsync(card), ButtonVariant.Ghost, LucideIconKind.Ticket, _pending == card.Id, !card.Spent),
            ],
        };
    }

    private async Task SpendAsync(ResetCredit card)
    {
        var ok = await Feedback.ConfirmAsync(new ConfirmRequest(
            Loc.T("providers.subscription.credits.consumeConfirm", ("title", card.Title ?? card.ResetType ?? "")),
            Loc.T("providers.subscription.credits.consumeDetail"), Loc.T("providers.subscription.credits.consume"), null, true));
        if (!ok) return;
        _pending = card.Id;
        Refresh();
        try
        {
            await Api.ConsumeResetCreditAsync(ProviderId, Account.Id, card.Id);
            Feedback.Success(Loc.T("providers.subscription.credits.consumed"));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Feedback.Error(e is ApiException { Status: 409 } ? AccountRules.ErrorText(e) : $"{Loc.T("providers.subscription.credits.consumeFailed")}：{AccountRules.ErrorText(e)}");
        }
        finally
        {
            _pending = null;
            Refresh();
        }
    }
}
