using Astra.Api.Contracts;
using Astra.Core;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// A provider's several API keys (web <c>ProviderKeyList</c>). A provider that holds one key shows only the "add another key" row; once it has a list
/// (<c>settings.key_pool</c>) each key is a row with its state, protocol, weight, usage and controls, under the switch mode shared with subscription accounts.
/// </summary>
internal sealed partial class ProviderKeyListView : View
{
    // What the server uses until the mode is known.
    private const string DefaultMode = "failover";
    private ProviderKeysApi _keys = null!;
    private AccountsApi _accounts = null!;

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>Whether the list is on screen.</summary>
    public bool Active { get; set; }

    protected override Node Render()
    {
        _keys ??= new ProviderKeysApi(Context.Queries, Context.Api, Provider.Id);
        _accounts ??= new AccountsApi(Context.Api, Context.Queries);
        return ProviderKeyLogic.IsPool(Provider) ? Pool() : RowBuilder.Group(null, Loc.T("providers.keys.footer"),
            DetailUi.Row(Loc.T("providers.keys.addAnother"), null, DetailUi.Button(Loc.T("providers.keys.add"), () => Edit(null), icon: LucideIconKind.Plus)));
    }

    private Node Pool()
    {
        var keys = _keys.Keys;
        var policy = _accounts.Policy(Provider.Id);
        var usage = Api.Usage;
        if (Active) (keys, policy, usage) = (Use(keys), Use(policy), Use(usage));
        var list = keys.Data ?? [];
        var mode = policy.Data?.SwitchMode ?? DefaultMode;
        return RowBuilder.Group(Loc.T("providers.keys.title"), Loc.T(mode switch
            {
                "balanced" => "providers.keys.modeBalanced", "failover" => "providers.keys.modeFailover", "smart" => "providers.keys.modeSmart",
                "pace" => "providers.keys.modePace", "usage" => "providers.keys.modeUsage", _ => "providers.keys.modeManual",
            }),
        [
            Ui.Pad(Ui.Split(
                DetailUi.Choice(SubscriptionAccountsModel.SwitchModeOptions(), mode, m => Run(() => _accounts.UpdatePolicyAsync(Provider.Id, new SubscriptionPolicyPatch(null, m, null))), Loc.T("providers.subscription.policy.switchMode"), 170),
                DetailUi.Button(Loc.T("providers.keys.add"), () => Edit(null), ButtonVariant.Primary, LucideIconKind.Plus))),
            keys.IsError ? Ui.Pad(Ui.Alert(AlertTone.Danger, Loc.T("providers.keys.error"), keys.Error?.Message)) : null,
            .. list.Select((k, i) => Row(list, k, i, mode == "manual", usage.Data?.Accounts.FirstOrDefault(u => u.AccountId == k.Id))),
        ]);
    }

    private Node Row(List<ProviderAccountDto> list, ProviderAccountDto k, int index, bool manual, ProviderAccountUsageDto? usage)
    {
        var (state, tone) = ProviderKeyLogic.StateOf(k, Context.Clock.Now) switch
        {
            KeyState.Off => (Loc.T("providers.keys.state.off"), Tone.Neutral),
            KeyState.AuthFailed => (Loc.T("providers.keys.state.authFailed", ("when", AccountRules.When(k.CooldownUntilUtc))), Tone.Red),
            KeyState.Cooling => (Loc.T("providers.keys.state.cooling", ("when", AccountRules.When(k.CooldownUntilUtc))), Tone.Orange),
            KeyState.Ok => (Loc.T("providers.keys.state.ok"), Tone.Green),
            _ => throw new ArgumentOutOfRangeException(nameof(k)),
        };
        return new SettingsRow
        {
            Key = k.Id,
            LabelNode = Ui.Row(8,
                Ui.Dot(tone),
                Ui.Text(k.DisplayName, 13, weight: Weight.Medium),
                k.IsCurrent && manual ? Ui.Badge(Loc.T("providers.keys.current"), Tone.Accent) : null,
                k.Protocol is { } p && ApiProtocols.TryParse(p, out var protocol) ? Ui.Badge(ProviderKeyLogic.ProtocolName(protocol)) : null,
                k.Weight > 1 ? Ui.Badge("×" + k.Weight) : null,
                string.IsNullOrEmpty(k.HttpProxy) ? null : Ui.Badge(Loc.T("providers.keys.proxyBadge"))),
            Detail = string.Join(" · ", new[] { k.KeyMasked ?? "••••", state, k.Notes }.Where(s => !string.IsNullOrEmpty(s))),
            Trailing =
            [
                Ui.Sized(190, Ui.Stack(0,
                    Ui.Text($"{Loc.T("providers.usage.today")}: {AccountRules.Count(usage?.Today.Requests ?? 0, true)} {Loc.T("providers.usage.requests")} · {AccountRules.Count(usage?.Today.Tokens ?? 0, true)} {Loc.T("providers.usage.tokens")}", 11, Ink.Secondary),
                    Ui.Text($"{Loc.T("providers.usage.total")}: {AccountRules.Count(usage?.Total.Requests ?? 0, true)} · {AccountRules.Nanos(usage?.Total.CostNanoUsd ?? 0, true)}", 11, Ink.Muted))),
                Ui.Row(4,
                    manual && !k.IsCurrent ? Ui.Button(Loc.T("providers.keys.use"), () => Run(() => _keys.ActivateAsync(k.Id)), icon: LucideIconKind.KeyRound) : null,
                    Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("providers.keys.moveUp"), () => Move(list, index, -1), index > 0, ButtonVariant.Secondary),
                    Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("providers.keys.moveDown"), () => Move(list, index, 1), index < list.Count - 1, ButtonVariant.Secondary),
                    Ui.IconButton(LucideIconKind.Pencil, Loc.T("common.edit"), () => Edit(k), variant: ButtonVariant.Secondary),
                    Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => _ = RemoveAsync(k), variant: ButtonVariant.Danger),
                    Ui.Toggle(k.Enabled, on => Run(() => _keys.PatchAsync(k.Id, new ProviderKeyPatch(Enabled: on))), Loc.T("providers.keys.enabled"))),
            ],
        };
    }

    private void Run(Func<Task> work) => _ = PdRun.TryAsync(Context, work);

    private void Move(List<ProviderAccountDto> list, int index, int delta)
    {
        if (ProviderKeyLogic.Moved(list, index, delta) is { } ids) Run(() => _keys.ReorderAsync(ids));
    }

    private async Task RemoveAsync(ProviderAccountDto key)
    {
        if (await Context.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("providers.keys.removeConfirm", ("name", key.DisplayName)), null, Loc.T("common.delete"), null, true)))
            await PdRun.TryAsync(Context, () => _keys.RemoveAsync(key.Id));
    }

    private void Edit(ProviderAccountDto? key)
    {
        var (keys, provider) = (_keys, Provider);
        _ = Overlays.ShowAsync(() => new ProviderKeySheet { Context = Context, Keys = keys, Provider = provider, Existing = key });
    }
}

/// <summary>Add or change one key (web <c>KeySheet</c>): name, secret, protocol limit, weight, own proxy and a note.</summary>
internal sealed partial class ProviderKeySheet : View
{
    private string _name = "", _secret = "", _protocol = "", _proxy = "", _notes = "";
    private decimal? _weight = 1;

    public PageContext Context { get; set; } = null!;

    public ProviderKeysApi Keys { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>The key to change; null adds one.</summary>
    public ProviderAccountDto? Existing { get; set; }

    protected override void Attached()
    {
        if (Existing is not { } k) return;
        (_name, _protocol, _weight, _proxy, _notes) = (k.DisplayName, k.Protocol ?? "", k.Weight, k.HttpProxy ?? "", k.Notes ?? "");
        Refresh();
    }

    protected override Node Render() => new Sheet
    {
        Title = Loc.T(Existing is null ? "providers.keys.addTitle" : "providers.keys.editTitle"),
        Body = Ui.Stack(16,
            ProviderUi.Labeled(Loc.T("providers.keys.name"), DetailUi.Box(_name, v => _name = v, Loc.T("providers.keys.name"), placeholder: Loc.T("providers.keys.namePlaceholder"), autoFocus: Existing is not null)),
            ProviderUi.Labeled(Loc.T("providers.apiKey"),
                new TextInput
                {
                    Value = _secret, Changed = v => { _secret = v; Refresh(); }, Name = Loc.T("providers.apiKey"), Placeholder = Existing is null ? "sk-…" : Loc.T("providers.replaceKey"),
                    Mono = true, Masked = true, Size = ControlSize.Medium, AutoFocus = Existing is null,
                },
                Existing is null ? null : Loc.T("providers.keys.replaceHint", ("mask", Existing.KeyMasked ?? "••••"))),
            ProviderUi.Labeled(Loc.T("providers.keys.protocol"),
                DetailUi.Choice([("", Loc.T("providers.keys.protocolAll")), .. Provider.Endpoints.Select(e => (e.Protocol.ToId(), ProviderKeyLogic.ProtocolName(e.Protocol)))], _protocol, v => { _protocol = v; Refresh(); }, Loc.T("providers.keys.protocol")),
                Loc.T("providers.keys.protocolHint")),
            ProviderUi.Labeled(Loc.T("providers.keys.weight"), DetailUi.Number(_weight, v => { _weight = v; Refresh(); }, Loc.T("providers.keys.weight"), integer: true, min: 1), Loc.T("providers.keys.weightHint")),
            ProviderUi.Labeled(Loc.T("providers.keys.proxy"), DetailUi.Box(_proxy, v => _proxy = v, Loc.T("providers.keys.proxy"), placeholder: "http://127.0.0.1:7890", mono: true), Loc.T("providers.keys.proxyHint")),
            ProviderUi.Labeled(Loc.T("providers.keys.notes"), Ui.Area(_notes, v => _notes = v, name: Loc.T("providers.keys.notes"), height: 64))),
        Footer = [Ui.CancelButton(), DetailUi.Run(Loc.T("common.save"), SaveAsync, enabled: ProviderKeyLogic.WeightOk(_weight) && (Existing is not null || _secret.Trim().Length > 0))],
    };

    private static string? Given(string text) => text.Trim() is { Length: > 0 } t ? t : null;

    private async Task SaveAsync()
    {
        var saved = await PdRun.TryAsync(Context, () => Existing is { } key
            ? Keys.PatchAsync(key.Id, new ProviderKeyPatch(Given(_name) ?? key.DisplayName, Given(_secret), null, _protocol, (int)(_weight ?? 1), _proxy.Trim(), _notes.Trim()))
            : Keys.AddAsync(new ProviderKeyAdd(_secret.Trim(), Given(_name), _protocol.Length > 0 ? _protocol : null, _weight is > 1 ? (int)_weight : null, Given(_proxy), Given(_notes))));
        if (saved) CloseSheet();
    }
}
