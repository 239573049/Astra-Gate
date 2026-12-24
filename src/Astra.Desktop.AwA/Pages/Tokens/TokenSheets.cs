using Astra.Api.Contracts;
using Astra.Desktop.Components.Tokens;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Tokens;

namespace Astra.Desktop.Pages.Tokens;

/// <summary>"New token": a name and the direct provider (none by default).</summary>
public sealed partial class TokenCreateSheet : View
{
    /// <summary>The longest name the server takes.</summary>
    internal const int MaxName = 64;

    private string _name = "";
    private string _provider = "";
    private bool _busy;

    /// <summary>The page.</summary>
    public TokensPage Page { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("tokens.createTitle"),
        Body = Ui.Stack(16,
            Ui.Field(Loc.T("tokens.name"), Ui.TextBox(_name, v => { _name = Limited(v); Refresh(); }, name: Loc.T("tokens.name"), placeholder: Loc.T("tokens.namePlaceholder"), submit: Create, autoFocus: true)),
            Ui.Field(Loc.T("tokens.directProvider"), Ui.Choice(
                [("", Loc.T("tokens.directNone")), .. (Page.Providers.Data ?? []).Where(p => p.Enabled).Select(p => (p.Id, p.Name))],
                _provider, v => { _provider = v; Refresh(); }, null, Loc.T("tokens.directProvider")))),
        Footer = [Ui.CancelButton(), Ui.Button(Loc.T("common.create"), Create, ButtonVariant.Primary, loading: _busy, enabled: !string.IsNullOrWhiteSpace(_name), size: ControlSize.Medium)],
    };

    internal static string Limited(string name) => name.Length > MaxName ? name[..MaxName] : name;

    private async void Create()
    {
        if (_busy || string.IsNullOrWhiteSpace(_name)) return;
        _busy = true;
        Refresh();
        var made = await Page.Actions.CreateAsync(_name, _provider);
        _busy = false;
        Refresh();
        if (made is not null) CloseSheet(true);
    }
}

/// <summary>A token's settings (web <c>TokenSettingsSheet</c>): name, provider pool, usage caps, request-rate cap, MCP servers and allowed clients.</summary>
public sealed partial class TokenSettingsSheet : View
{
    private TokenSettingsDraft? _draft;
    private bool _busy;
    private bool _dragging;

    /// <summary>The page.</summary>
    public TokensPage Page { get; set; } = null!;

    /// <summary>The token as it was when the sheet opened.</summary>
    public TokenDto Token { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var draft = _draft ??= TokenSettingsDraft.Of(Token);
        var providers = Use(Page.Providers).Data ?? [];
        var zone = TimeSpan.FromMinutes(Page.Now.OffsetMinutes);
        return new Sheet
        {
            Title = Loc.T("tokens.settingsTitle", ("name", Token.Name)),
            KeepsOnEscape = _dragging,
            Body = Ui.Stack(16,
                Ui.Field(Loc.T("tokens.name"), Ui.TextBox(draft.Name, v => Edit(draft with { Name = TokenCreateSheet.Limited(v) }), name: Loc.T("tokens.name"))),
                Ui.Field(Loc.T("tokens.pool.title"), new TokenPoolEditor
                {
                    Draft = draft.Pool,
                    Context = new PoolEditorContext(providers, Token.Pool?.Members.ToDictionary(m => m.ProviderId, m => m.Health) ?? [], Page.Accounts,
                        (state, until) => PoolDrafts.HealthLabel(state, until, Page.Clock, zone, Loc.Language, (k, a) => Loc.T(k, a))),
                    Changed = p => Edit(_draft! with { Pool = p }),
                    Dragging = on => { _dragging = on; Refresh(); },
                }, Loc.T("tokens.pool.hint")),
                Ui.Field(Loc.T("tokens.limits"), new BudgetsEditor { Budgets = draft.Budgets, Changed = b => Edit(_draft! with { Budgets = b }) },
                    BudgetRules.HasDuplicate(draft.Budgets) ? null : Loc.T("tokens.limitsHint"), BudgetRules.HasDuplicate(draft.Budgets) ? Loc.T("tokens.limitDuplicate") : null),
                Ui.Field(Loc.T("tokens.rpm"),
                    Ui.Number(draft.Rpm is { } rpm ? (decimal)rpm : null, v => Edit(_draft! with { Rpm = v is { } n ? (double)n : null }), null, Loc.T("tokens.rpm"), integer: true, min: 1, placeholder: Loc.T("tokens.unlimited")),
                    Loc.T("tokens.rpmHint")),
                McpServers(draft),
                Ui.Field(Loc.T("tokens.allowedClients"), AllowedClients(draft), Loc.T("tokens.allowedClientsHint"))),
            Footer = [Ui.CancelButton(), Ui.Button(Loc.T("common.save"), Save, ButtonVariant.Primary, loading: _busy, enabled: draft.CanSave, size: ControlSize.Medium)],
        };
    }

    private void Edit(TokenSettingsDraft next)
    {
        _draft = next;
        Refresh();
    }

    // Only servers that still exist are shown: the id of a deleted one lingers on the token and is dropped when the token is saved.
    private Node McpServers(TokenSettingsDraft draft)
    {
        var servers = Use(Page.McpServers).Data ?? [];
        if (servers.Count == 0) return Ui.Field(Loc.T("tokens.mcp"), Ui.Text(Loc.T("tokens.mcpNone"), wrap: true));
        return Ui.Field(Loc.T("tokens.mcp"),
            Ui.Chips(servers.Select(s => (s.Id, s.Name)), (draft.McpServers ?? []).Where(id => servers.Any(s => s.Id == id)), ids => Edit(_draft! with { McpServers = ids }), Loc.T("tokens.mcp")),
            Loc.T("tokens.mcpHint"));
    }

    // Kinds outside the catalog (plugin agents) stay selectable once chosen.
    private Node AllowedClients(TokenSettingsDraft draft) => new Div
    {
        Class = "flex min-w-0 flex-col items-start gap-2",
        Children =
        [
            Ui.Segmented([("any", Loc.T("tokens.allowedClientsAny")), ("only", Loc.T("tokens.allowedClientsOnly"))], draft.Mode == ClientsMode.Any ? "any" : "only",
                v => Edit(_draft! with { Mode = v == "any" ? ClientsMode.Any : ClientsMode.Only }), Loc.T("tokens.allowedClients")),
            draft.Mode == ClientsMode.Only
                ? Ui.Chips(TokenSettingsDraft.ClientChoices(ClientCatalog.Order, draft.Allowed).Select(k => (k, ClientCatalog.Name(k))), draft.Allowed, kinds => Edit(_draft! with { Allowed = kinds }), Loc.T("tokens.allowedClients"))
                : null,
        ],
    };

    private async void Save()
    {
        if (_busy || _draft is not { CanSave: true } draft) return;
        _busy = true;
        Refresh();
        // The MCP servers are sent only once their list has loaded, so a slow response never clears the binding.
        var ok = await Page.Actions.UpdateAsync(Token.Id, draft.ToPatch((Page.Providers.Data ?? []).Select(p => p.Id), Page.McpServers.Data?.Select(m => m.Id)), Loc.T("common.saved"));
        _busy = false;
        Refresh();
        if (ok) CloseSheet(true);
    }
}
