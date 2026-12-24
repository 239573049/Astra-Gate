using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// The client policy group of a subscription provider (web SubscriptionPolicy.tsx): "Claude Code only" and "other clients present as Claude Code", with
/// the warning that goes with letting any client in. Shows nothing until the policy loads, on a non-subscription provider, and when there is nothing to
/// set (<see cref="SubscriptionPolicyRules.Visible"/>). The switches show the saved policy; a click only asks the server.
/// </summary>
internal sealed partial class SubscriptionPolicyView : View
{
    private bool _saving;

    public AccountsApi Api { get; set; } = null!;

    public IFeedback Feedback { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    protected override Node Render()
    {
        if (Provider.AuthScheme != "oauth-subscription" || Use(Api.Policy(Provider.Id)).Data is not { } p || !SubscriptionPolicyRules.Visible(p)) return new Fragment();
        return new Div
        {
            Class = "mt-5",
            Children =
            [
                RowBuilder.Group(Loc.T("providers.subscription.policy.title"), Loc.T("providers.subscription.policy.footer"),
                    SubscriptionPolicyRules.ShowClientPolicy(p)
                        ? Row("providers.subscription.policy.claudeCodeOnly", "providers.subscription.policy.claudeCodeOnlyDetail", p.ClientPolicy == "claude-code-only",
                            on => new SubscriptionPolicyPatch(on ? "claude-code-only" : "any", null, null))
                        : null,
                    p.ClaudeSubscription
                        ? Row("providers.subscription.policy.mimic", "providers.subscription.policy.mimicDetail", p.MimicClaudeCode, on => new SubscriptionPolicyPatch(null, null, on))
                        : null,
                    SubscriptionPolicyRules.WarningKey(p) is { } warning ? Ui.Pad(Ui.Alert(AlertTone.Warning, Loc.T(warning))) : null),
            ],
        };
    }

    private SettingsRow Row(string label, string detail, bool on, Func<bool, SubscriptionPolicyPatch> patch)
        => new() { Label = Loc.T(label), DetailNode = Ui.Text(Loc.T(detail), 11, Ink.Secondary, wrap: true), Trailing = [Ui.Toggle(on, want => _ = SaveAsync(patch(want)), Loc.T(label), !_saving)] };

    private async Task SaveAsync(SubscriptionPolicyPatch patch)
    {
        _saving = true;
        Refresh();
        try
        {
            await Api.UpdatePolicyAsync(Provider.Id, patch);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Feedback.Error(AccountRules.ErrorText(e));
        }
        finally
        {
            _saving = false;
            Refresh();
        }
    }
}
