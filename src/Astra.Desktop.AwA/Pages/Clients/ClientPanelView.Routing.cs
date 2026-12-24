using Astra.Api.Contracts;
using Astra.Core.Clients;
using Astra.Desktop.Components.Clients;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;

namespace Astra.Desktop.Pages.Clients;

// The routing tab: how the client connects, its providers in order (web ProviderBindings), the account pin, Claude Code's direct panel.
public sealed partial class ClientPanelView
{
    // The provider list as shown: at once while a save is in flight, put back when it fails.
    private string? _orderKey;
    private List<ClientBindingDto> _order = [];
    private bool _saving;
    private bool _pinning;

    private void SyncOrder(ClientInfoDto client)
    {
        var saved = ClientsLogic.SavedBindings(client);
        var key = client.Kind + "\n" + string.Join("\n", saved.Select(b => b.ProviderId + "|" + b.AccountId));
        if (_orderKey == key) return;
        (_orderKey, _order) = (key, saved);
    }

    private IEnumerable<Node?> Routing(
        ClientInfoDto client, ClientDraft draft, Query<List<ProviderDto>> providers, IReadOnlyList<ProviderDto> enabled, ProviderDto? target, bool soon, bool isDirect)
    {
        if (!isDirect)
        {
            if (!soon && client.SupportsDirectMode) yield return ConnectionMode(client, draft, enabled);
            if (draft.IsDirectProviderMode)
            {
                yield return Ui.Alert(AlertTone.Info, Loc.T("clients.direct.bannerTitle"), Loc.T("clients.direct.bannerDetail"), cls: "mb-3.5");
                yield return DirectProviders(client, draft, providers, enabled, target);
            }
            else
            {
                yield return Bindings(client, providers, soon);
                if (enabled.FirstOrDefault(p => p.Id == client.ProviderId) is { } bound && ClientsLogic.IsAccountBinding(bound)) yield return Account(client, draft, bound);
            }
        }
        if (draft.IsClaudeCode)
            yield return new Div
            {
                Key = "claude-direct",
                Ref = _direct,
                Children = [new ClaudeDirectPanel { Api = Page.Api, Feedback = Page.Context!.Feedback, Navigator = Page.Context.Navigator, Zone = Page.Zone, GatewayEnabled = client.Enabled }],
            };
    }

    private SettingsGroup ConnectionMode(ClientInfoDto client, ClientDraft draft, IReadOnlyList<ProviderDto> enabled)
    {
        bool Supported(ProviderDto? p) => p is not null && ClientsLogic.CheckDirectSupport(client, p) is DirectResolution.Supported;
        return RowBuilder.HintedGroup(Loc.T("clients.connectionMode.title"), Loc.T("clients.connectionMode.footer"),
            RowBuilder.Row(Loc.T("clients.connectionMode.label"), Loc.T(draft.IsDirectProviderMode ? "clients.connectionMode.directDetail" : "clients.connectionMode.gatewayDetail"),
                Ui.Segmented(
                    [(ClientConnectionModes.Gateway, Loc.T("clients.connectionMode.gateway")), (ClientConnectionModes.Direct, Loc.T("clients.connectionMode.direct"))],
                    draft.ConnectionMode, next =>
                    {
                        if (next == draft.ConnectionMode) return;
                        draft.ConnectionMode = next;
                        // Going direct starts on a provider that can be used so.
                        if (next == ClientConnectionModes.Direct && !Supported(enabled.FirstOrDefault(p => p.Id == draft.DirectProviderId)) && enabled.FirstOrDefault(Supported) is { } first)
                            (draft.DirectProviderId, draft.DirectKeyId) = (first.Id, "");
                        Refresh();
                    }, Loc.T("clients.connectionMode.label"))));
    }

    private SettingsGroup DirectProviders(ClientInfoDto client, ClientDraft draft, Query<List<ProviderDto>> providers, IReadOnlyList<ProviderDto> enabled, ProviderDto? target)
    {
        var rows = new List<Node?>();
        if (!providers.HasData && !providers.IsError) rows.Add(Ui.Pad(Ui.Loading(2), 16, 16));
        else
        {
            var all = enabled.Select(p => (Provider: p, Result: ClientsLogic.CheckDirectSupport(client, p))).OrderBy(x => x.Result is DirectResolution.Supported ? 0 : 1).ToList();
            if (all.Count == 0) rows.Add(NoProviders());
            else if (all[0].Result is not DirectResolution.Supported) rows.Add(Ui.Pad(Ui.Alert(AlertTone.Warning, Loc.T("clients.direct.noEligibleProviders")), 12));
            rows.AddRange(all.Select(x => DirectProvider(client, draft, x.Provider, x.Result)));
            if (target is not null && ClientsLogic.IsKeyPool(target)) rows.Add(DirectKey(draft, Use(Page.Api.ProviderKeys(target.Id))));
        }
        return new SettingsGroup { Title = Loc.T("clients.direct.providerTitle"), Hint = Loc.T("clients.direct.providerFooter"), Rows = rows };
    }

    private SettingsRow DirectProvider(ClientInfoDto client, ClientDraft draft, ProviderDto provider, DirectResolution result)
    {
        var supported = result is DirectResolution.Supported;
        var selected = supported && provider.Id == draft.DirectProviderId;
        return new SettingsRow
        {
            Key = provider.Id,
            Icon = BrandIcon.Provider(provider.Name, provider.Icon, 20),
            LabelNode = Ui.Row(6, Ui.Text(provider.Name, 13, supported ? Ink.Foreground : Ink.Muted),
                selected ? Ui.Badge(Loc.T("clients.direct.selected"), Tone.Accent) : null, supported ? null : Ui.Badge(Loc.T("clients.direct.unsupportedBadge"), Tone.Orange)),
            Detail = result is DirectResolution.Unsupported u ? ClientsLogic.DirectRejectText(u.Reason, T, client) : ClientsLogic.ProviderDetail(provider, T),
            Trailing = [selected ? Ui.Icon(LucideIconKind.Check, 14, Ink.Accent) : null],
            OnPress = !supported ? null : () =>
            {
                (draft.DirectProviderId, draft.DirectKeyId) = (provider.Id, "");
                Refresh();
            },
        };
    }

    private Node DirectKey(ClientDraft draft, Query<List<ProviderAccountDto>> keys)
    {
        if (!keys.HasData && !keys.IsError) return Ui.Pad(Ui.Loading(1), 16, 16);
        return RowBuilder.Row(Loc.T("clients.direct.keyLabel"), null, Pick(
            [
                new Option("", Loc.T("clients.direct.keyDefault")),
                .. (keys.Data ?? []).Where(k => k.Enabled || k.Id == draft.DirectKeyId).Select(k =>
                {
                    var name = string.IsNullOrEmpty(k.DisplayName) ? k.Id : k.DisplayName;
                    return new Option(k.Id, string.IsNullOrEmpty(k.KeyMasked) ? name : $"{name} · {k.KeyMasked}", Enabled: k.Enabled);
                }),
            ], draft.DirectKeyId, v => draft.DirectKeyId = v, Loc.T("clients.direct.keyLabel")));
    }

    private Node NoProviders() => Ui.Empty(Loc.T("clients.noProviders"), Loc.T("clients.noProvidersDetail"),
        actions: Ui.Button(Loc.T("providers.add"), Page.AddProvider, ButtonVariant.Primary, LucideIconKind.Plus, size: ControlSize.Medium));

    // ---------- the provider list ----------

    private SettingsGroup Bindings(ClientInfoDto client, Query<List<ProviderDto>> providers, bool soon)
    {
        var (bound, available) = ClientsLogic.Split(_order, providers.Data ?? []);
        var busy = soon || _saving;
        var loading = !providers.HasData && !providers.IsError;
        void Add(ProviderDto p) => _ = SaveOrderAsync(client, [.. _order, new ClientBindingDto(p.Id, null)], Loc.T("clients.providerAdded", ("provider", p.Name)));

        var rows = new List<Node?>();
        if (loading) rows.Add(Ui.Pad(Ui.Loading(2), 16, 16));
        else if (bound.Count == 0 && available.Count == 0) rows.Add(NoProviders());
        else if (bound.Count > 0)
            rows.Add(new ReorderRows
            {
                CanReorder = !busy,
                Rows = [.. bound.Select((b, i) => new ReorderRow(b.Provider.Id, Loc.T("clients.dragToReorder", ("provider", b.Provider.Name)), grip => Binding(client, b.Provider, i == 0, bound.Count > 1, busy, grip)))],
                Reordered = (from, to) =>
                {
                    // The rows are the bound providers; map their places back onto the stored order (which may name gone providers).
                    var fromIndex = _order.FindIndex(b => b.ProviderId == bound[from].Provider.Id);
                    var toIndex = _order.FindIndex(b => b.ProviderId == bound[to].Provider.Id);
                    if (fromIndex >= 0 && toIndex >= 0) _ = SaveOrderAsync(client, ClientsLogic.Move(_order, fromIndex, toIndex), Loc.T("clients.providerOrderSaved"));
                },
            });
        else
            // Nothing bound yet: the choice is the whole task, so the providers are listed right here.
            rows.AddRange(available.Select(p => new SettingsRow
            {
                Key = p.Id, Icon = BrandIcon.Provider(p.Name, p.Icon, 20), Label = p.Name, Detail = ClientsLogic.ProviderDetail(p, T),
                Trailing = [soon ? null : Ui.Icon(LucideIconKind.Plus, 14, Ink.Secondary)], OnPress = busy ? null : () => Add(p),
            }));
        return new SettingsGroup
        {
            Title = Loc.T("clients.providerTitle"),
            Hint = Loc.T("clients.providerFooter"),
            Action = !loading && !soon && bound.Count > 0 && available.Count > 0 ? new ProviderPicker { Available = available, Enabled = !busy, Add = Add } : null,
            Rows = rows,
        };
    }

    private SettingsRow Binding(ClientInfoDto client, ProviderDto provider, bool primary, bool removable, bool busy, Node grip) => new()
    {
        Icon = Ui.Row(8, new Div { Class = "-ml-1.5", Children = [grip] }, BrandIcon.Provider(provider.Name, provider.Icon, 20)),
        LabelNode = Ui.Row(6, Ui.Text(provider.Name, cls: "shrink-0"),
            primary ? Ui.Badge(Loc.T("clients.primaryProvider"), Tone.Accent) : null, provider.Enabled ? null : Ui.Badge(Loc.T("clients.providerDisabledBadge"), Tone.Orange),
            Ui.Text(ClientsLogic.ProviderDetail(provider, T), 11.5, Ink.Muted)),
        Trailing =
        [
            removable ? Ui.IconButton(LucideIconKind.X, Loc.T("clients.removeProvider", ("provider", provider.Name)),
                () => _ = SaveOrderAsync(client, _order.Where(b => b.ProviderId != provider.Id).ToList(), Loc.T("clients.providerRemoved", ("provider", provider.Name))), !busy) : null,
        ],
    };

    private async Task SaveOrderAsync(ClientInfoDto client, List<ClientBindingDto> next, string done)
    {
        var (previous, key) = (_order, _orderKey);
        (_order, _saving) = (next, true);
        Refresh();
        var ok = await Page.SaveBindingsAsync(client, next, done);
        _saving = false;
        // The list may show another client by now.
        if (!ok && _orderKey == key) _order = previous;
        Refresh();
    }

    // The account pin is a binding, saved on its own (it is not written into the client's config).
    private SettingsGroup Account(ClientInfoDto client, ClientDraft draft, ProviderDto bound)
    {
        var accounts = Use(new ListQueries(Page.Context!.Api, Page.Context.Queries).Accounts(bound.Id));
        return RowBuilder.HintedGroup(Loc.T("clients.accountTitle"), Loc.T("clients.accountFooter"), !accounts.HasData && !accounts.IsError
            ? Ui.Pad(Ui.Loading(2), 16, 16)
            : RowBuilder.Row(Loc.T("clients.account"), null,
                Pick(ClientsLogic.AccountOptions(accounts.Data, T).Select(o => new Option(o.Value, o.Label)), draft.Account, v => draft.Account = v, Loc.T("clients.account")),
                !draft.AccountChanged ? null : Ui.Button(Loc.T("common.apply"), async () =>
                {
                    _pinning = true;
                    Refresh();
                    try { await Page.SaveAccountAsync(client, draft.Account); }
                    finally
                    {
                        _pinning = false;
                        Refresh();
                    }
                }, ButtonVariant.Primary, loading: _pinning)));
    }
}

/// <summary>The "add provider" button and its searchable list of the providers not bound yet; Enter picks the first match.</summary>
internal sealed partial class ProviderPicker : View
{
    private bool _open;
    private string _query = "";

    public IReadOnlyList<ProviderDto> Available { get; set; } = [];

    public bool Enabled { get; set; } = true;

    public Action<ProviderDto>? Add { get; set; }

    protected override Node Render()
    {
        var query = _query.Trim();
        var matches = Available.Where(p => query.Length == 0 || p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || p.Id.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        void Choose(ProviderDto provider)
        {
            _open = false;
            Refresh();
            Add?.Invoke(provider);
        }
        return new Popover
        {
            Open = _open,
            OpenChanged = open =>
            {
                (_open, _query) = (open, "");
                Refresh();
            },
            Children =
            [
                new PopoverTrigger { AsChild = true, Children = [Ui.Button(Loc.T("clients.addProvider"), null, icon: LucideIconKind.Plus, enabled: Enabled)] },
                new PopoverContent
                {
                    Align = PopperAlign.End,
                    SideOffset = 4,
                    Class = "w-[300px] p-0",
                    Children =
                    [
                        new Div
                        {
                            Class = "px-1.5 pb-1 pt-1.5",
                            Children =
                            [
                                Ui.TextBox(_query, text =>
                                {
                                    _query = text;
                                    Refresh();
                                }, name: Loc.T("clients.searchProviders"), placeholder: Loc.T("clients.searchProviders"), icon: LucideIconKind.Search, autoFocus: true, submit: () =>
                                {
                                    if (matches.Count > 0) Choose(matches[0]);
                                }),
                            ],
                        },
                        new Div
                        {
                            Class = "flex max-h-[300px] flex-col overflow-y-auto px-1 pb-1",
                            Children =
                            [
                                matches.Count == 0 ? new Div { Class = "px-2 py-1.5", Children = [Ui.Text(Loc.T("common.noResults"), 12, Ink.Muted)] } : null,
                                .. matches.Select(p => new Div
                                {
                                    Key = p.Id,
                                    Class = "shrink-0",
                                    Children =
                                    [
                                        Ui.Pressable(new Div
                                        {
                                            Class = "flex h-8 min-w-0 flex-row items-center gap-2 px-2",
                                            Children =
                                            [
                                                BrandIcon.Provider(p.Name, p.Icon, 18), Ui.Grow(Ui.Text(p.Name, 12.5)),
                                                Ui.Text(ClientsLogic.ProviderDetail(p, (key, args) => Loc.T(key, args)), 11, Ink.Muted, cls: "max-w-[130px] shrink-0"),
                                            ],
                                        }, () => Choose(p), "rounded-control hover:bg-surface-muted", p.Name),
                                    ],
                                }),
                            ],
                        },
                    ],
                },
            ],
        };
    }
}
