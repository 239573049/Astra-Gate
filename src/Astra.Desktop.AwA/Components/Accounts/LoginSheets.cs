using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// The login wizard of a subscription provider (web SubscriptionAccounts.tsx, the "login" sheet): what to do next for the login under way — paste the code
/// the authorization page shows (Claude), wait for the browser callback (PKCE, with "I authorized" to look now), wait for the server-mediated CLI flow, or
/// type the device code on the verification page (with "check now"). The last failure stays on top so a finished authorization never looks like it is still
/// waiting. The model polls; this only draws it.
/// </summary>
internal sealed partial class LoginSheet : View
{
    // The login last shown: what the panel still draws while it closes.
    private LoginStart? _login;

    public SubscriptionAccountsModel Model { get; set; } = null!;

    protected override void Attached()
    {
        base.Attached();
        Watch(Model);
        OnDetach(ModelSheet.CloseWhen(Model, () => !Model.LoginOpen, CloseSheet));
    }

    protected override Node Render()
    {
        _login = Model.Login ?? _login;
        return new Sheet
        {
            Title = Loc.T("providers.subscription.login"),
            Description = Loc.T("providers.subscription.loginDesc"),
            Body = Ui.Stack(12, [Model.LoginError is { } error ? AccountsUi.Failure(Loc.T("providers.subscription.loginFailed"), error) : null, .. _login is { } login ? Steps(login) : []]),
        };
    }

    private IEnumerable<Node?> Steps(LoginStart login)
    {
        void Visit(string? url)
        {
            if (url is not null) _ = Model.OpenUrl(url);
        }
        switch (login.Mode)
        {
            case "paste":
                yield return Info("providers.subscription.pasteTitle", "providers.subscription.pasteDetail");
                yield return Ui.Row(8, Ui.Button(Loc.T("providers.subscription.openAuthorize"), () => Visit(login.AuthorizeUrl), size: ControlSize.Medium));
                yield return Ui.TextBox(Model.Pasted, v => Model.Pasted = v, name: Loc.T("providers.subscription.pasteCode"), placeholder: Loc.T("providers.subscription.pastePlaceholder"),
                    mono: true, size: ControlSize.Medium);
                // The page usually shows "code#state": the whole text is accepted.
                yield return AccountsUi.WideButton(Loc.T("providers.subscription.pasteSubmit"), () => _ = Model.SubmitPastedAsync(), ButtonVariant.Primary, loading: Model.Checking);
                break;
            case "pkce":
                yield return Info("providers.subscription.waiting", "providers.subscription.waitingDetail");
                yield return Ui.Row(8,
                    Ui.Button(Loc.T("providers.subscription.openAuthorize"), () => Visit(login.AuthorizeUrl), size: ControlSize.Medium),
                    Ui.Button(Loc.T("providers.subscription.doneAuthorize"), () => _ = Model.RefreshForLoginAsync(), ButtonVariant.Primary, size: ControlSize.Medium));
                break;
            case "cli":
                yield return Info("providers.subscription.waiting", "providers.subscription.cliDetail");
                yield return AccountsUi.WideButton(Loc.T("providers.subscription.openAuthorize"), () => Visit(login.AuthorizeUrl));
                break;
            case "device":
                yield return Ui.Stack(0, Ui.Text(Loc.T("providers.subscription.deviceCode"), 11, Ink.Secondary), Ui.Selectable(login.UserCode, 18, mono: true, cls: "font-semibold tracking-[0.45px]"));
                yield return Ui.Wrap(8, 8,
                    string.IsNullOrEmpty(login.VerificationUrl) ? null : Ui.Button(Loc.T("providers.subscription.visitPage"), () => Visit(login.VerificationUrl), size: ControlSize.Medium),
                    // No need to wait for the next poll once authorized: ask the server now.
                    Ui.Button(Loc.T("providers.subscription.checkNow"), () => _ = Model.CheckNowAsync(), ButtonVariant.Primary, loading: Model.Checking, size: ControlSize.Medium));
                yield return Info("providers.subscription.waiting", "providers.subscription.checkNowHint");
                break;
        }
    }

    private static Node Info(string title, string detail) => Ui.Alert(AlertTone.Info, Loc.T(title), content: Ui.Text(Loc.T(detail), 13, wrap: true));
}

/// <summary>"Log in through a proxy" (web: the proxy-login sheet): the proxy becomes the new account's own one.</summary>
internal sealed partial class ProxyLoginSheet : View
{
    public SubscriptionAccountsModel Model { get; set; } = null!;

    protected override void Attached()
    {
        base.Attached();
        Watch(Model);
        OnDetach(ModelSheet.CloseWhen(Model, () => !Model.ProxyLoginOpen, CloseSheet));
    }

    protected override Node Render() => new Sheet
    {
        Title = Loc.T("providers.accounts.loginProxyTitle"),
        Description = Loc.T("providers.accounts.loginProxyDesc"),
        Body = Ui.Field(Loc.T("providers.accounts.detail.proxy"),
            Ui.TextBox(Model.LoginProxy, v => Model.LoginProxy = v, name: Loc.T("providers.accounts.detail.proxy"), placeholder: "socks5://127.0.0.1:1080", mono: true, size: ControlSize.Medium)),
        Footer =
        [
            Ui.Button(Loc.T("providers.accounts.loginProxyStart"), () => _ = Model.StartLoginAsync(null, Model.LoginProxy), ButtonVariant.Primary, loading: Model.Starting,
                enabled: Model.LoginProxy.Trim().Length > 0 && !Model.Starting, size: ControlSize.Medium),
        ],
    };
}
