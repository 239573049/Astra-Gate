using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// The accounts of a plugin's provider (web PluginAccounts.tsx), embedded by the provider detail page: one button per sign-in method of the plugin, the
/// sign-ins (status, gateway usage, the plugin's allowance on request, sign-out), the switching mode when there are several, the usage hint, the plugin's
/// daily check-in, and the sign-in sheet (<see cref="PluginSignInSheet"/>). Give it the provider's id as <c>Key</c>.
/// </summary>
public sealed partial class PluginAccountsView : View
{
    private PluginAccountsModel? _model;
    private ModelSheet? _sheet;

    /// <summary>The provider; a newer copy of the same one keeps the view's state.</summary>
    public ProviderDto Provider { get; set; } = null!;

    /// <summary>What the view may use of the app.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The state and actions behind the view (scenes and tests drive it).</summary>
    public PluginAccountsModel Model => _model ??= new PluginAccountsModel(new AccountsApi(Context.Api, Context.Queries), Provider, Context.Feedback, url =>
    {
        OpenUrl(url);
        return Task.CompletedTask;
    });

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var model = Model;
        Watch(model);
        OnDetach(model.Activate().Dispose);
        _sheet = new ModelSheet(() => model.Method is not null, () => Overlays, () => new PluginSignInSheet { Owner = model, Method = model.Method! }, () => model.Method = null);
        void Sync()
        {
            if (IsMounted) _ = _sheet.SyncAsync();
        }
        void Changed(object? sender, PropertyChangedEventArgs e) => UiThread.Post(Sync);
        model.PropertyChanged += Changed;
        OnDetach(() =>
        {
            model.PropertyChanged -= Changed;
            model.Method = null;
        });
        Sync();
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var model = Model;
        if (!ReferenceEquals(model.Provider, Provider)) UiThread.Post(() => model.UpdateProvider(Provider));
        var accounts = Use(model.Accounts);
        var usage = Use(model.Usage);
        var policy = Use(model.Policy).Data;
        var list = accounts.Data ?? [];
        return Ui.Stack(16,
            Methods(),
            list.Count > 1 && policy is not null
                ? new Div
                {
                    Class = "px-1",
                    Children =
                    [
                        Ui.Split(Ui.Note(SubscriptionAccountsModel.SwitchModeDetail(policy.SwitchMode), Ink.Secondary),
                            Ui.Choice(SubscriptionAccountsModel.SwitchModeOptions(), policy.SwitchMode, mode => _ = model.SetSwitchModeAsync(mode), 170, Loc.T("providers.subscription.policy.switchMode")), 12),
                    ],
                }
                : null,
            accounts.IsLoading || (!accounts.HasData && !accounts.IsError)
                ? Ui.Loading(3)
                : Ui.Card(list.Count == 0
                    ? Ui.Empty(Loc.T("pluginAccounts.empty"), Loc.T("pluginAccounts.emptyDetail"), LucideIconKind.Plug)
                    : AccountsUi.Divided(list.Select(Row))),
            usage.IsError ? AccountsUi.Failure(Loc.T("providers.usage.error"), AccountRules.ErrorText(usage.Error)) : null,
            list.Count > 0 ? AccountUsageStatsView.Hint(usage.Data?.TimeZone) : null,
            Use(model.Checkin).Data is { Supported: true } state ? Checkin(state) : null);
    }

    private Node? Methods()
    {
        // Its plugin's sign-in flow, in a sheet; the accounts are read again when it closes.
        if (Model.IsV2) return PluginShell.FlowButton(Provider, () => _ = Model.Accounts.RefetchAsync()) is { } flow ? Ui.Row(8, flow) : null;
        var q = Use(Model.Methods);
        if (q.IsLoading) return Ui.Sized(200, Ui.Loading(1));
        if (q.IsError && !q.HasData) return AccountsUi.Failure(Loc.T("pluginAccounts.noPlugin"), AccountRules.ErrorText(q.Error));
        if (q.Data is not { Count: > 0 } methods) return null;
        return Ui.Wrap(8, 8, [.. methods.Select(m => Ui.Button(PluginAccountsModel.MethodLabel(m), () => Model.Method = m,
            m.Index == 0 ? ButtonVariant.Primary : ButtonVariant.Secondary, m.Type == "api" ? LucideIconKind.KeyRound : LucideIconKind.LogIn, size: ControlSize.Medium))]);
    }

    private Node Row(ProviderAccountDto a) => new Div
    {
        Key = a.Id,
        Class = "flex min-w-0 flex-col gap-2 px-4 py-3",
        Children =
        [
            Ui.Split(Ui.Text(a.DisplayName, 13, AccountsUi.Inline, Weight.Medium), Ui.Row(8,
                a.IsCurrent ? Ui.Badge(Loc.T("pluginAccounts.current"), Tone.Accent) : null,
                a.Status == "active" ? Ui.Badge(Loc.T("pluginAccounts.active"), Tone.Green) : Ui.Badge(Loc.T("pluginAccounts.lapsed"), Tone.Red),
                Model.UsageTold ? Ui.Button(Loc.T("pluginAccounts.usage"), () => Model.ToggleUsage(a.Id)) : null,
                Ui.Button(Loc.T("pluginAccounts.signOut"), () => _ = Model.SignOutAsync(a), ButtonVariant.Danger, LucideIconKind.LogOut))),
            a.Status == "active" ? null : Ui.Note(Loc.T("pluginAccounts.lapsedDetail"), Ink.Danger),
            new AccountUsageStatsView { Usage = Model.UsageOf(a.Id), ValueColor = AccountsUi.Inline },
            // The plugin's word on the account's allowance, fetched while open.
            Model.ShowsUsage(a.Id)
                ? new Div { Class = "rounded-control bg-surface-muted px-3 py-2", Children = [new QueryHost<JsonObject> { Query = Model.AllowanceOf(a.Id), Content = Allowance }] }
                : null,
        ],
    };

    private static Node Allowance(Query<JsonObject> q)
    {
        if (!q.HasData) return q.IsError ? Ui.Note(AccountRules.ErrorText(q.Error), Ink.Danger) : Ui.Loading();
        var usage = PluginUsage.Parse(q.Data);
        return Ui.Stack(4,
        [
            usage.Error is { } error ? Ui.Note(error, Ink.Danger) : null,
            usage.Plan is { } plan ? Ui.KeyValue(Loc.T("pluginAccounts.plan"), plan) : null,
            usage.Until is { } until ? Ui.KeyValue(Loc.T("pluginAccounts.until"), AccountRules.When(until)) : null,
            .. usage.Windows.Select(w => Ui.KeyValue(w.Name, PluginAccountsModel.WindowText(w))),
        ]);
    }

    private Node Checkin(PluginCheckinStateDto state) => Ui.Card(AccountsUi.Divided(
    [
        Ui.Pad(Ui.Split(
            Ui.Stack(2, Ui.Text(Loc.T("pluginAccounts.checkin"), 13, AccountsUi.Inline, Weight.Medium), Ui.Note(Loc.T("pluginAccounts.checkinDetail"), Ink.Secondary)),
            Ui.Row(16,
                Ui.Toggle(state.On, on => _ = Model.CheckinAsync(on), Loc.T("pluginAccounts.checkinOn")),
                Ui.Button(Loc.T("pluginAccounts.checkinNow"), () => _ = Model.CheckinAsync(null), loading: Model.CheckinPending)), 16)),
        .. state.Accounts.Select(a => Ui.Pad(Ui.Split(
            Ui.Text(a.Account, 13, AccountsUi.Inline),
            Ui.Row(12,
                PluginAccountsModel.CheckinDetail(a) is { Length: > 0 } detail ? Ui.Text(detail, 12, Ink.Secondary) : null,
                string.IsNullOrEmpty(a.Outcome)
                    ? Ui.Badge(Loc.T("pluginAccounts.checkinNever"))
                    : Ui.Badge(Loc.T("pluginAccounts.outcome." + a.Outcome), PluginAccountsModel.OutcomeTone(a.Outcome))), 12), y: 10)),
    ]));
}

/// <summary>
/// The sheet of one sign-in with a plugin's method (web <c>SignInSheet</c>): the method's questions one by one, then a key, or the page to open — after
/// which the code it shows is pasted here, or the plugin notices the sign-in itself while the sheet waits.
/// </summary>
internal sealed partial class PluginSignInSheet : View
{
    private PluginSignInModel? _model;

    public PluginAccountsModel Owner { get; set; } = null!;

    public PluginAuthMethodDto Method { get; set; } = null!;

    /// <summary>The sign-in under way.</summary>
    private PluginSignInModel Model => _model ??= new PluginSignInModel(Owner, Method);

    protected override void Attached()
    {
        base.Attached();
        var model = Model;
        Watch(model);
        void Closed() => UiThread.Post(() => CloseSheet());
        model.Closed += Closed;
        OnDetach(() =>
        {
            model.Closed -= Closed;
            model.Dispose();
        });
        OnDetach(ModelSheet.CloseWhen(Owner, () => Owner.Method != Method, CloseSheet));
    }

    protected override Node Render()
    {
        var m = Model;
        return new Sheet
        {
            Title = Loc.T("pluginAccounts.signInTitle", ("name", Owner.Provider.Name)),
            Description = Method.Label,
            Width = 520,
            Body = Ui.Stack(12, [.. Steps(m)]),
        };
    }

    private IEnumerable<Node?> Steps(PluginSignInModel m)
    {
        if (!m.PromptLoaded) yield return Ui.Loading();
        if (m.PromptLoaded && m.Prompt is { } prompt)
        {
            var question = Ui.Field(prompt.Message, prompt.IsSelect
                ? Ui.Choice(prompt.Options.Select(o => new Option(o.Value, o.Label, string.IsNullOrEmpty(o.Hint) ? null : o.Hint)), m.Answer, v => m.Answer = v, null, prompt.Message, size: ControlSize.Medium)
                : Ui.TextBox(m.Answer, v => m.Answer = v, name: prompt.Message, placeholder: prompt.Placeholder, invalid: m.AnswerError is not null, autoFocus: true, size: ControlSize.Medium,
                    submit: () => _ = m.ContinueAsync()), error: m.AnswerError);
            question.Key = "answer:" + prompt.Key;
            yield return question;
            yield return AccountsUi.Right(Ui.Button(Loc.T("pluginAccounts.continue"), () => _ = m.ContinueAsync(), ButtonVariant.Primary, size: ControlSize.Medium));
        }
        if (m.WantsKey)
        {
            yield return Ui.Field(Loc.T("pluginAccounts.key"), new TextInput
            {
                Value = m.Key, Changed = v => m.Key = v, Name = Loc.T("pluginAccounts.key"), Placeholder = Method.Placeholder, Mono = true, Masked = true, AutoFocus = true, Size = ControlSize.Medium,
                Submit = () => { if (CanUse(m.Key)) _ = m.UseKeyAsync(); },
            });
            yield return AccountsUi.Right(Ui.Button(Loc.T("pluginAccounts.signIn"), () => _ = m.UseKeyAsync(), ButtonVariant.Primary, enabled: CanUse(m.Key), size: ControlSize.Medium));
        }
        if (m.WantsStart)
            yield return AccountsUi.Right(Ui.Button(Loc.T("pluginAccounts.openPage"), () => _ = m.BeginAsync(), ButtonVariant.Primary, LucideIconKind.ExternalLink, enabled: !m.Busy, size: ControlSize.Medium));
        if (m.State is not { } s || s.State == "done") yield break;
        if (!string.IsNullOrEmpty(s.Instructions)) yield return Ui.Note(s.Instructions, Ink.Secondary);
        if (!string.IsNullOrEmpty(s.DeviceCode)) yield return Ui.KeyValue(Loc.T("pluginAccounts.deviceCode"), s.DeviceCode, mono: true);
        if (s.Url is { Length: > 0 } url) yield return AccountsUi.WideButton(Loc.T("pluginAccounts.openAgain"), () => _ = Owner.OpenUrl(url), icon: LucideIconKind.ExternalLink);
        if (s.State == "waiting" && s.PasteCode)
        {
            yield return Ui.Field(Loc.T("pluginAccounts.code"), Ui.TextBox(m.Code, v => m.Code = v, name: Loc.T("pluginAccounts.code"), mono: true, autoFocus: true, size: ControlSize.Medium,
                submit: () => { if (CanUse(m.Code)) _ = m.SubmitCodeAsync(); }));
            yield return AccountsUi.Right(Ui.Button(Loc.T("pluginAccounts.signIn"), () => _ = m.SubmitCodeAsync(), ButtonVariant.Primary, enabled: CanUse(m.Code), size: ControlSize.Medium));
        }
        if (s.State == "waiting" && !s.PasteCode) yield return Ui.Note(Loc.T("pluginAccounts.waiting"));
        if (s.State == "failed") yield return AccountsUi.Failure(Loc.T("pluginAccounts.failed"), s.Error);
    }

    // A key or code that may be sent: there is one, and the last answer is in.
    private bool CanUse(string text) => text.Trim().Length > 0 && !Model.Busy;
}
