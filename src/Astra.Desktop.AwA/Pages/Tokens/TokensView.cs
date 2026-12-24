using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Tokens;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Tokens;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Tokens;

/// <summary>
/// The tokens page's body (web <c>TokensPage</c> markup): the address hints, then a card with a line per token — name and badges, masked key and copy
/// buttons, its clients, today / total / last used, a menu — that opens into the token's details.
/// </summary>
public sealed partial class TokensView : PageView<TokensPage>
{
    private Task? _sheet;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var overlays = Overlays;
        void OnCreate() => _sheet = overlays.ShowAsync(() => new TokenCreateSheet { Page = Page });
        void OnSettings(TokenDto token) => _sheet = overlays.ShowAsync(() => new TokenSettingsSheet { Page = Page, Token = token });
        Page.CreateRequested += OnCreate;
        Page.SettingsRequested += OnSettings;
        OnDetach(() =>
        {
            Page.CreateRequested -= OnCreate;
            Page.SettingsRequested -= OnSettings;
            // A sheet of this page does not outlive it.
            if (_sheet is { IsCompleted: false }) overlays.CloseAll();
        });
    }

    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Button(Loc.T("tokens.add"), Page.BeginCreate, ButtonVariant.Primary, LucideIconKind.Plus, size: ControlSize.Medium);

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "mx-auto flex w-full min-w-0 max-w-[1100px] flex-col gap-4",
        Children = [Hints(), List()],
    };

    /// <summary>The address hints: where direct calls go, where a key holder sees their own usage, and the same for the remote tunnel.</summary>
    private Node? Hints()
    {
        if (Use(Page.Settings).Data is not { } settings) return null;
        Use(Page.Tunnel);
        return new Div
        {
            Class = "flex min-w-0 flex-col gap-1 px-1",
            Children =
            [
                Ui.Note(Loc.T("tokens.directHint", ("url", TokenPresentation.V1Url(settings.GatewayBaseUrl))), Ink.Secondary),
                Ui.Selectable(Loc.T("tokens.selfServiceHint", ("url", settings.GatewayBaseUrl)), 12, Ink.Secondary),
                Page.RemoteUrl is { } remote ? Ui.Selectable(Loc.T("tokens.remoteHint", ("url", remote + "/v1"), ("key", remote + "/key")), 12, Ink.Accent) : null,
            ],
        };
    }

    private Node List()
    {
        var query = Use(Page.Tokens);
        if (query.Data is not { } tokens) return query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading(4);
        if (tokens.Count == 0) return Ui.Card(Ui.Empty(Loc.T("tokens.empty"), null, LucideIconKind.KeyRound));
        return Ui.Card(new Div
        {
            Class = "flex min-w-0 flex-col overflow-hidden rounded-[inherit]",
            Children = [.. tokens.Select((t, i) => new TokenRow { Key = t.Id, Page = Page, Token = t, First = i == 0, Count = tokens.Count })],
        });
    }
}

/// <summary>One token of the list: the summary line, and its details while open.</summary>
internal sealed partial class TokenRow : View
{
    private bool _revealing;

    public TokensPage Page { get; set; } = null!;

    public TokenDto Token { get; set; } = null!;

    /// <summary>No line above it.</summary>
    public bool First { get; set; }

    /// <summary>How many tokens there are: a single one starts open.</summary>
    public int Count { get; set; }

    private static string T(string key, params (string Name, object? Value)[] args) => Loc.T(key, args);

    // The times are relative to the page's clock: every rebuild of the list draws them again.
    protected override bool PropsEqual(Component other) => false;

    protected override Node Render()
    {
        var token = Token;
        var open = Page.IsOpen(token.Id, Count);
        var zone = TimeSpan.FromMinutes(Page.Now.OffsetMinutes);
        var lastUsed = token.LastUsedAt is { } at ? StatsFormat.DateTime(at, zone, Loc.Language) : Loc.T("tokens.neverUsed");
        void Toggle()
        {
            Page.SetOpen(token.Id, !open);
            Refresh();
        }
        return new Div
        {
            Class = First ? "min-w-0" : "hairline min-w-0 border-t-[0.5px] border-border-subtle",
            Children =
            [
                new Div
                {
                    // The whole line toggles for the mouse; the arrow is its control for the keyboard.
                    Class = "flex min-w-0 cursor-pointer flex-row items-center gap-5 px-4 py-3 hover:bg-surface-muted",
                    OnClick = e => { if (!Ui.FromInnerControl(e.Target, e.CurrentTarget)) Toggle(); },
                    Children =
                    [
                        new Div
                        {
                            Class = "flex min-w-56 flex-1 flex-row items-start gap-2 self-start",
                            Children = [Arrow(open, Toggle), new Div { Class = "min-w-0 flex-1", Children = [Title(), KeyLine()] }],
                        },
                        Clients(),
                        Summary(Loc.T("tokens.today"), StatsFormat.Usd(token.Today.CostUsd), Loc.T("tokens.requestsContext", ("count", StatsFormat.Tokens(token.Today.Requests)))),
                        Summary(Loc.T("tokens.total"), StatsFormat.Usd(token.Total.CostUsd), StatsFormat.Tokens(token.Total.TotalTokens, true) + " Token"),
                        Summary(Loc.T("tokens.lastUsedTitle"), token.LastUsedAt is { } used ? StatsFormat.Time(used, Page.Clock, zone, Loc.Language) : StatsFormat.Dash,
                            token.LastUsedAt is null ? Loc.T("tokens.neverUsed") : "", lastUsed),
                        new Div { Class = "shrink-0", Children = [Menu()] },
                    ],
                },
                open ? Details(zone, lastUsed) : null,
            ],
        };
    }

    private static Node Arrow(bool open, Action toggle)
    {
        var button = new Button
        {
            AriaLabel = Loc.T("tokens.details"),
            Class = "mt-0.5 flex size-5 shrink-0 cursor-pointer items-center justify-center rounded-[5px] border-0 bg-transparent p-0 text-muted outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-focus-ring",
            OnClick = _ => toggle(),
            Children = [Ui.Icon(LucideIconKind.ChevronRight, 16, cls: open ? "rotate-90 transition-transform" : "transition-transform")],
        };
        button.Attributes["aria-expanded"] = open ? "true" : "false";
        return button;
    }

    private Node Title() => Ui.Wrap(8, 4,
        Ui.Text(Token.Name, 14, Token.Enabled ? Ink.Foreground : Ink.Muted, Weight.Medium),
        Token.IsDefault ? Ui.Badge(Loc.T("tokens.default"), Tone.Accent) : null,
        Token.Enabled ? null : Ui.Badge(Loc.T("tokens.disabledBadge"), Tone.Orange),
        Token.LimitUsage.Any(u => u.Exhausted) ? Ui.Badge(Loc.T("tokens.limitExhausted"), Tone.Orange) : null,
        Token.Pool is { } pool
            ? Ui.Tip(string.Join(", ", pool.Members.Select(m => m.ProviderId)),
                Ui.Row(6, [Ui.Badge(TokenPresentation.PoolBadge(pool, T)), .. pool.Members.Select(m => new StatusDot { Key = m.ProviderId, Tone = TokenViews.ToTone(PoolDrafts.ToneOf(m.Health.State)) })]))
            : null);

    // In a narrow window the copy buttons drop to a second line instead of running over the summary columns.
    private Node KeyLine()
    {
        var settings = Use(Page.Settings).Data;
        return new Div
        {
            Class = "mt-0.5 flex min-w-0 flex-row flex-wrap items-center gap-x-1 gap-y-0.5",
            Children =
            [
                // Selecting the key does not toggle the line.
                new Div { Class = "cursor-text", OnClick = e => e.StopPropagation(), Children = [Ui.Selectable(Token.KeyMasked, 12, Ink.Secondary, mono: true, wrap: false)] },
                Ui.IconButton(LucideIconKind.Copy, Loc.T("tokens.copy"), CopyKey, loading: _revealing, cls: "size-6"),
                // The two static values confirm in place; the key itself is fetched when asked for.
                settings is null ? null : Copy(TokenPresentation.V1Url(settings.GatewayBaseUrl), "tokens.copyUrlShort", "tokens.copyUrl"),
                settings is null ? null : Copy(TokenPresentation.JoinCommand(settings.GatewayBaseUrl), "tokens.copyJoinShort", "tokens.copyJoin"),
            ],
        };
    }

    private static Node Copy(string value, string label, string tip)
        => new Div { Class = "ml-1", Children = [Ui.CopyButton(value, Loc.T(label), ButtonVariant.Secondary, Loc.T(tip))] };

    private async void CopyKey()
    {
        if (_revealing) return;
        _revealing = true;
        Refresh();
        try { await Page.Actions.CopyKeyAsync(Token.Id, text => Platform.Clipboard.SetTextAsync(text)); }
        finally
        {
            _revealing = false;
            Refresh();
        }
    }

    private Node Clients() => Ui.Tip(TokenPresentation.ClientsTitle(Token.Clients, T), new Div
    {
        Class = "flex w-16 shrink-0 flex-row flex-wrap items-center gap-1.5",
        Children = Token.Clients.Count == 0 ? [Ui.Text(StatsFormat.Dash, 12, Ink.Muted)] : [.. Token.Clients.Select(k => Keyed(k, BrandIcon.Client(k, 16, glyph: true)))],
    });

    private static Node Keyed(string key, Node node)
    {
        node.Key = key;
        return node;
    }

    /// <summary>One fixed-width summary column, so the columns line up across tokens (web <c>Summary</c>).</summary>
    private static Node Summary(string label, string value, string context, string? tip = null) => new Div
    {
        Class = "w-24 shrink-0",
        Children =
        [
            Ui.Tip(tip, new Div
            {
                Class = "min-w-0",
                Children = [Ui.Text(label, 11, Ink.Muted), Ui.Text(value, 14, weight: Weight.SemiBold, cls: "tabular-nums"), Ui.Text(context.Length == 0 ? "\u00a0" : context, 11, Ink.Muted)],
            }),
        ],
    };

    private Node Menu()
    {
        var token = Token;
        List<MenuItem> items =
        [
            new(Loc.T("tokens.settings"), LucideIconKind.Pencil, () => Page.BeginEdit(token)),
            new(token.Enabled ? Loc.T("tokens.disable") : Loc.T("tokens.enable"), LucideIconKind.Power, () => _ = Page.Actions.ToggleAsync(token)),
            new(Loc.T("tokens.reset"), LucideIconKind.RotateCcw, () => _ = Page.Actions.ResetAsync(token)),
            .. PluginShell.MenuItems("token.row", () => new JsonObject { ["tokenId"] = token.Id }),
        ];
        if (!token.IsDefault) items.Add(new(Loc.T("tokens.delete"), LucideIconKind.Trash2, () => _ = Page.Actions.DeleteAsync(token), Destructive: true, SeparatorBefore: true));
        return Ui.MoreMenu(items);
    }

    // ---------- details ----------

    private Node Details(TimeSpan zone, string lastUsed)
    {
        var token = Token;
        var providers = Use(Page.Providers).Data ?? [];
        return new Div
        {
            Class = "hairline min-w-0 border-t-[0.5px] border-border-subtle bg-surface-muted py-3 pr-4 pl-10",
            Children =
            [
                Ui.Wrap(32, 8,
                    Pair(Loc.T("tokens.clients"), token.Clients.Count == 0
                        ? Value(Loc.T("tokens.noClients"))
                        : Ui.Wrap(12, 4, [.. token.Clients.Select(k => Keyed(k, Ui.Row(4, BrandIcon.Client(k, 14, glyph: true), Value(ClientCatalog.Name(k)))))])),
                    token.Pool is { } pool
                        ? Pair(Loc.T("tokens.pool.title"), Ui.Wrap(12, 4,
                            [.. TokenPresentation.PoolMembers(pool, providers, Page.Clock, zone, Loc.Language, T).Select(m => Keyed(m.ProviderId, Ui.Tip(m.HealthText, Ui.Row(6, Ui.Dot(TokenViews.ToTone(m.Tone)), Value(m.Name)))))]))
                        : Pair(Loc.T("tokens.directProvider"), Value(TokenPresentation.DirectProviderText(token, providers, T))),
                    Pair(Loc.T("tokens.allowedClients"), Value(TokenPresentation.AllowedClientsText(token, T))),
                    Pair(Loc.T("tokens.lastUsedTitle"), Value(lastUsed))),
                new Div { Class = "mt-3 min-w-0", Children = [Ui.Text(Loc.T("tokens.limits"), 12, Ink.Muted), Limits(zone)] },
                new Div { Class = "mt-3 min-w-0", Children = [TokenViews.StatsTable(TokenPresentation.StatsTable(token, T))] },
                new Div
                {
                    Class = "mt-3 flex flex-row flex-wrap gap-2",
                    Children =
                    [
                        Ui.Button(Loc.T("tokens.detail.open"), () => Page.OpenDetail(token.Id), icon: LucideIconKind.ChartColumn),
                        Ui.Button(Loc.T("tokens.detail.viewLogs"), () => Page.OpenLogs(token.Id), icon: LucideIconKind.ScrollText),
                    ],
                },
            ],
        };
    }

    private static Node Value(string text) => Ui.Text(text, 12, Ink.Secondary);

    private static Node Pair(string label, Node value) => new Div { Class = "min-w-0", Children = [Ui.Text(label, 12, Ink.Muted), new Div { Class = "mt-0.5 min-w-0", Children = [value] }] };

    /// <summary>The token's caps: one bar per budget plus the RPM window; "unlimited" without any (web <c>LimitsSummary</c>).</summary>
    private Node Limits(TimeSpan zone)
    {
        if (TokenPresentation.IsUnlimited(Token)) return new Div { Class = "mt-0.5", Children = [Value(Loc.T("tokens.unlimited"))] };
        return new Div
        {
            Class = "mt-1.5 grid min-w-0 grid-cols-2 gap-3",
            Children =
            [
                .. Token.LimitUsage.Select(u => TokenViews.LimitBar(TokenPresentation.LimitKey(u), TokenPresentation.LimitBar(u, zone, Loc.Language, T))),
                TokenPresentation.RpmText(Token, T) is { } rpm ? Ui.Text(rpm, 11.5, Ink.Secondary) : null,
            ],
        };
    }
}
