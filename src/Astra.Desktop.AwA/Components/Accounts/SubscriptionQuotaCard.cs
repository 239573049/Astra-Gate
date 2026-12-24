using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// A subscription account's quota card (web SubscriptionQuotaCard.tsx): one bar per rate-limit window (used share, window length, reset time), the plan /
/// fetch-time caption and a prepaid balance above, Copilot's premium-request counts below. Windows without a used share draw no bar; with none at all
/// the card says so.
/// </summary>
internal static class SubscriptionQuotaCard
{
    /// <summary>Draws the card of <paramref name="quota"/>.</summary>
    public static Node Create(AccountQuota quota)
    {
        var model = QuotaViews.Card(quota);
        return Ui.Card(Ui.Stack(12,
        [
            model.Caption is null && model.Balance is null ? null : Ui.Wrap(12, 4, Caption(model.Caption), Caption(model.Balance)),
            model.Bars.Count == 0 ? Ui.Note(Loc.T("providers.subscription.quotaNoWindows")) : null,
            .. model.Bars.Select(Bar),
            model.Counts is { } counts ? Ui.Note(counts, size: 10.5) : null,
        ]), 12);
    }

    private static Node? Caption(string? text) => text is null ? null : Ui.Text(text, 11, Ink.Secondary);

    private static Node Bar(QuotaBar bar) => Ui.Stack(4,
        Ui.Split(
            Ui.Row(0, Ui.Text(bar.Label, 11.5, Ink.Secondary), bar.Hours is { } h ? Ui.Text($" · {h}h", 11.5, Ink.Muted, cls: "whitespace-pre") : null),
            Ui.Text($"{bar.Percent}%", 11.5, mono: true)),
        AccountsUi.ProgressBar(bar.Percent, bar.Tone, bar.Label),
        bar.Reset is { } reset ? Ui.Text(reset, 10.5, Ink.Muted) : null);
}
