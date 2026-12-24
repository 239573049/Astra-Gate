using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// The account detail sheet (web SubscriptionAccountDetail.tsx), opened by a card: the card menu's actions as buttons, the failure of a lapsed login, the
/// usage table, the name and the account's own proxy (each saved on its own), the full quota card, codex's reset cards, and the credential facts. New data
/// refreshes the sheet in place; the two text boxes keep what is typed and are only reset when the account's saved name / proxy change.
/// </summary>
internal sealed partial class SubscriptionAccountDetailSheet : View
{
    // The account last shown: what the panel still draws while it closes.
    private ProviderAccountDto? _account;
    private int _index;
    private string? _name;
    private string? _proxy;
    private string? _savedName;
    private string? _savedProxy;
    private string? _saving;

    public SubscriptionAccountsModel Model { get; set; } = null!;

    protected override void Attached()
    {
        base.Attached();
        Watch(Model);
        OnDetach(ModelSheet.CloseWhen(Model, () => Model.DetailId is null, CloseSheet));
    }

    protected override Node Render()
    {
        Use(Model.Accounts);
        Use(Model.Usage);
        if (Model.Detail is { } current)
        {
            var fresh = current.Id != _account?.Id;
            if (fresh || current.DisplayName != _savedName) _name = current.DisplayName;
            if (fresh || current.HttpProxy != _savedProxy) _proxy = current.HttpProxy;
            (_account, _index, _savedName, _savedProxy) = (current, Model.DetailIndex, current.DisplayName, current.HttpProxy);
        }
        if (_account is not { } a) return new Sheet { Width = 520 };
        var state = AccountRules.StateOf(a, Model.Now);
        return new Sheet
        {
            Width = 520,
            Title = AccountRules.TitleOf(a),
            Description = string.Join(" · ", new[] { a.Plan, AccountRules.KindText(a) }.Where(s => !string.IsNullOrEmpty(s))),
            Body = Ui.Stack(16,
                Actions(a, state),
                state == AccountState.Dead && !string.IsNullOrEmpty(a.LastError) ? Ui.Alert(AlertTone.Danger, a.LastError) : null,
                Ui.Stack(8, AccountsUi.Heading(Loc.T("providers.usage.title")),
                    Ui.Card(Ui.Pad(new AccountUsageStatsView { Usage = Model.UsageOf(a.Id) }, 12, 8)), AccountUsageStatsView.Hint(Model.Usage.Data?.TimeZone)),
                Identity(a),
                AccountQuota.Parse(a.Quota) is { } quota ? Ui.Stack(8, AccountsUi.Heading(Loc.T("providers.accounts.detail.quota")), SubscriptionQuotaCard.Create(quota)) : null,
                Model.IsCodex && state != AccountState.Dead
                    ? new SubscriptionResetCreditsView { Key = a.Id, Api = Model.Api, Feedback = Model.Feedback, Account = a, ProviderId = Model.Provider.Id }
                    : null,
                Ui.Stack(4, AccountsUi.Heading(Loc.T("providers.accounts.detail.credentials")), Ui.Card(Ui.Pad(Ui.Divided(Credentials(a, state)), 12, 0)))),
        };
    }

    private Node Actions(ProviderAccountDto a, AccountState state)
    {
        var isKey = AccountRules.IsKey(a);
        return Ui.Split(
            Ui.Wrap(6, 6,
                Ui.Button(Loc.T("providers.subscription.activate"), () => _ = Model.ActivateAsync(a), icon: LucideIconKind.ArrowRightLeft, enabled: !a.IsCurrent && state != AccountState.Dead),
                Ui.Button(Loc.T("providers.subscription.quotaRefresh"), () => _ = Model.FetchQuotaAsync(a), icon: LucideIconKind.Gauge, enabled: state != AccountState.Dead),
                isKey ? null : Ui.Button(Loc.T("providers.subscription.refreshToken"), () => _ = Model.RefreshTokenAsync(a), icon: LucideIconKind.RotateCcw, enabled: a.Status != "revoked"),
                isKey || a.Status == "active" ? null : Ui.Button(Loc.T("providers.subscription.relogin"), () => _ = Model.StartLoginAsync(a.Id), ButtonVariant.Primary)),
            Ui.Button(Loc.T("providers.subscription.logout"), () => _ = Model.RemoveAsync(a), ButtonVariant.Ghost, LucideIconKind.Trash2, cls: "text-danger"), 6, top: true);
    }

    private Node Identity(ProviderAccountDto a)
    {
        var fallback = string.IsNullOrEmpty(Model.Provider.HttpProxy) ? Loc.T("providers.accounts.proxyFallbackSystem") : Model.Provider.HttpProxy;
        var name = (_name ?? "").Trim();
        return Ui.Stack(8,
            AccountsUi.Heading(Loc.T("providers.accounts.detail.identity")),
            Line("providers.accounts.detail.name", _name, v => _name = v, null, false, name.Length > 0 && name != a.DisplayName, "name", () => Model.RenameAsync(a, _name ?? "")),
            Line("providers.accounts.detail.proxy", _proxy, v => _proxy = v, fallback, true, (_proxy ?? "").Trim() != (a.HttpProxy ?? ""), "proxy", () => Model.SaveProxyAsync(a, _proxy ?? "")),
            AccountsUi.Note(Loc.T("providers.accounts.detail.proxyHint", ("fallback", fallback))));
    }

    // A labelled box with its own save button, enabled while the text differs from what is saved.
    private Node Line(string label, string? value, Action<string> typed, string? placeholder, bool mono, bool changed, string id, Func<Task> save) => new Div
    {
        Class = "flex min-w-0 flex-row items-end gap-2",
        Children =
        [
            Ui.Grow(Ui.Field(Loc.T(label), Ui.TextBox(value, v =>
            {
                typed(v);
                Refresh();
            }, name: Loc.T(label), placeholder: placeholder, mono: mono, size: ControlSize.Medium))),
            Ui.Button(Loc.T("common.save"), () => _ = SaveAsync(id, save), loading: _saving == id, enabled: changed && _saving is null, size: ControlSize.Medium),
        ],
    };

    private async Task SaveAsync(string id, Func<Task> save)
    {
        _saving = id;
        Refresh();
        await save();
        _saving = null;
        Refresh();
    }

    private IEnumerable<Node?> Credentials(ProviderAccountDto a, AccountState state)
    {
        yield return Ui.KeyValue(Loc.T("providers.accounts.detail.status"), Ui.Badge(AccountRules.StatusText(a, state), AccountRules.BadgeTone(state)));
        if (AccountRules.SourceText(a) is { } source) yield return Ui.KeyValue(Loc.T("providers.accounts.detail.source"), source);
        if (AccountRules.IsKey(a)) yield return Ui.KeyValue(Loc.T("providers.accounts.detail.key"), a.KeyMasked ?? "••••", mono: true);
        else
        {
            yield return Ui.KeyValue(Loc.T("providers.accounts.detail.expires"), AccountRules.When(a.ExpiresAtUtc));
            yield return Ui.KeyValue(Loc.T("providers.accounts.detail.lastRefresh"), AccountRules.When(a.LastRefreshAtUtc));
        }
        if (state == AccountState.Cooling) yield return Ui.KeyValue(Loc.T("providers.accounts.filter.cooling"), AccountRules.When(a.CooldownUntilUtc));
        yield return Ui.KeyValue(Loc.T("providers.accounts.detail.order"), Loc.T("providers.accounts.order", ("n", _index + 1)));
        yield return Ui.KeyValue(Loc.T("providers.accounts.detail.created"), AccountRules.When(a.CreatedAt));
        if (!string.IsNullOrEmpty(a.LastError) && state != AccountState.Dead) yield return Ui.KeyValue(Loc.T("providers.accounts.detail.lastError"), a.LastError);
    }
}
