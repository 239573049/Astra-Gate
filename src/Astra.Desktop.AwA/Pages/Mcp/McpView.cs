using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Mcp;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Mcp;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Mcp;

/// <summary>
/// The MCP gateway's body (web <c>McpGateway</c>): the gateway group (switch, address, allowed origins), a row per upstream server with its status and
/// actions, what is written into the clients (the gateway entry, the user's own servers) and the recent calls.
/// </summary>
public sealed partial class McpView : PageView<McpPage>
{
    private string? _originsDraft;

    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Button(Loc.T("mcp.servers.add"), () => Edit(null), ButtonVariant.Primary, LucideIconKind.Plus);

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "mx-auto flex w-full max-w-[1100px] min-w-0 flex-col gap-5",
        Children =
        [
            Gateway(Use(Page.Api.Settings)),
            Servers(Use(Page.Api.Servers)),
            new ClientMcpPanel { Api = Page.ClientApi, Feedback = Page.Feedback, Tokens = Page.Tokens },
            new LocalMcpSection { Api = Page.ClientApi, Feedback = Page.Feedback },
            Calls(Use(Page.Api.Calls)),
        ],
    };

    private void Edit(McpServerDto? server) => _ = Overlays.ShowAsync(() => new McpServerSheet { Api = Page.Api, Feedback = Page.Feedback, Existing = server });

    // ---- gateway

    private Node Gateway(Query<McpSettingsDto> query)
    {
        if (query.Data is not { } s)
            return query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading();
        _originsDraft ??= string.Join('\n', s.AllowedOrigins);
        return RowBuilder.Group(Loc.T("mcp.gateway.title"), null,
            RowBuilder.Hinted(Loc.T("mcp.gateway.enable"), Loc.T("mcp.gateway.enableHint"),
                Ui.Toggle(s.Enabled, on => Guard(() => Page.Api.UpdateSettingsAsync(on, null)), Loc.T("mcp.gateway.enable"))),
            RowBuilder.Hinted(Loc.T("mcp.gateway.remoteAdmin"), Loc.T("mcp.gateway.remoteAdminHint"),
                Ui.Toggle(s.AllowRemoteAdmin, on => Guard(() => Page.Api.UpdateSettingsAsync(null, null, on)), Loc.T("mcp.gateway.remoteAdmin"))),
            RowBuilder.Hinted(Loc.T("mcp.gateway.endpoint"), Loc.T("mcp.gateway.endpointHint"),
                Ui.Selectable(s.Endpoint, 12, Ink.Secondary, mono: true),
                Ui.CopyButton(s.Endpoint, tip: Loc.T("mcp.gateway.copyEndpoint"), copied: ok =>
                {
                    if (ok) Page.Feedback.Success(Loc.T("mcp.gateway.copied"));
                })),
            Ui.Pad(Ui.Stack(8,
                Ui.Field(Loc.T("mcp.gateway.origins"),
                    Ui.Area(_originsDraft, v => _originsDraft = v, 3, Loc.T("mcp.gateway.origins"), "https://app.example.com", mono: true), Loc.T("mcp.gateway.originsHint")),
                Ui.Row(0, Ui.Button(Loc.T("mcp.gateway.originsSave"), () => Guard(SaveOriginsAsync))))));
    }

    private async Task SaveOriginsAsync()
    {
        var saved = await Page.Api.UpdateSettingsAsync(null, McpApi.ParseOrigins(_originsDraft));
        _originsDraft = string.Join('\n', saved.AllowedOrigins);
        Refresh();
        Page.Feedback.Success(Loc.T("common.saved"));
    }

    // ---- servers

    private Node Servers(Query<List<McpServerDto>> query) => Ui.Stack(8,
        Ui.Text(Loc.T("mcp.servers.title"), 12, Ink.Secondary, Weight.Medium, cls: "ml-1"),
        query.Data is not { } servers
            ? query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading(3)
            : servers.Count == 0
                ? Ui.Card(Ui.Empty(Loc.T("mcp.servers.emptyTitle"), Loc.T("mcp.servers.emptyDetail"), LucideIconKind.Plug))
                : RowBuilder.Group(null, Loc.T("mcp.servers.localOnly"), [.. servers.Select(ServerRow)]));

    private static Tone ToneOf(string status) => status switch
    {
        "ok" => Tone.Green,
        "needs_auth" => Tone.Orange,
        "auth_error" or "unreachable" or "version_unsupported" => Tone.Red,
        _ => Tone.Neutral,
    };

    private Node ServerRow(McpServerDto s)
    {
        var builtIn = s.Id == "builtin-astra";
        var authorized = s.OAuth?.Authorized == true;
        var meta = string.Join(" · ", new[]
        {
            s.Slug,
            s.ProtocolVersion is { Length: > 0 } v ? Loc.T("mcp.server.protocol", ("version", v)) : null,
            Loc.T("mcp.server.boundTokens", ("count", s.BoundTokens)),
            s.CheckedAt is { } at ? SettingsFormat.DateTime(at, Loc.Language) : null,
        }.Where(p => p is not null));
        return new SettingsRow
        {
            Key = s.Id,
            LabelNode = Ui.Row(8,
                Ui.Text(s.Name, 13, weight: Weight.SemiBold),
                Ui.Badge(Loc.T("mcp.status." + s.Status), ToneOf(s.Status), s.StatusMessage),
                builtIn ? Ui.Badge(Loc.T("mcp.server.builtIn"), Tone.Accent) : null,
                s.Enabled ? null : Ui.Badge(Loc.T("mcp.server.disabledBadge"))),
            DetailNode = Ui.Stack(2,
                Ui.Text(s.Url, 11.5, Ink.Muted, mono: true, wrap: true),
                Ui.Text(meta, 11.5, Ink.Muted, wrap: true),
                s.AuthType == "oauth" && authorized && s.OAuth?.Issuer is { Length: > 0 } issuer
                    ? Ui.Text(Loc.T("mcp.server.authorizedBy", ("issuer", issuer)), 11.5, Ink.Muted, wrap: true) : null),
            Trailing = builtIn ? BuiltInActions(s) : ServerActions(s, s.AuthType == "oauth", authorized),
        };
    }

    // Astra's own tools: its tools and address are Astra's (Tools page); only the switch is the server's.
    private Node?[] BuiltInActions(McpServerDto s) =>
    [
        Ui.Button(Loc.T("mcp.server.builtInManage"), Page.OpenTools),
        Ui.Toggle(s.Enabled, on => Guard(() => Page.Api.UpdateAsync(s.Id, new JsonObject { ["enabled"] = on })), s.Name),
    ];

    private Node?[] ServerActions(McpServerDto s, bool oauth, bool authorized)
    {
        var items = new List<MenuItem> { new(Loc.T("common.edit"), LucideIconKind.Pencil, () => Edit(s)) };
        if (oauth && authorized) items.Add(new(Loc.T("mcp.server.forget"), LucideIconKind.KeyRound, () => Guard(() => ForgetAsync(s))));
        items.Add(new(Loc.T("common.delete"), LucideIconKind.Trash2, () => Guard(() => DeleteAsync(s)), Destructive: true, SeparatorBefore: true));
        return
        [
            oauth
                ? Ui.Button(Loc.T(authorized ? "mcp.server.reauthorize" : "mcp.server.authorize"), () => Guard(() => AuthorizeAsync(s)),
                    authorized ? ButtonVariant.Secondary : ButtonVariant.Primary, LucideIconKind.ShieldCheck)
                : null,
            Ui.AsyncButton(Loc.T("mcp.server.test"), () => GuardAsync(() => TestAsync(s)), icon: LucideIconKind.Zap),
            Ui.Menu(s.Name, LucideIconKind.Ellipsis, items),
        ];
    }

    private async Task TestAsync(McpServerDto s)
    {
        var result = await Page.Api.TestAsync(s.Id);
        if (result.Ok) _ = Overlays.ShowAsync(() => new McpToolsSheet { Server = s.Name, Result = result });
        else Page.Feedback.Error(Loc.T("mcp.server.testFailed", ("message", result.Message ?? result.Status)));
    }

    private async Task AuthorizeAsync(McpServerDto s)
    {
        var started = await Page.Api.StartOAuthAsync(s.Id);
        if (started.AuthorizationUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            OpenUrl(url);
            Page.Feedback.Info(Loc.T("mcp.server.authorizeOpened"));
        }
        else Page.Feedback.Info(started.Message ?? Loc.T("mcp.server.authorizeNotNeeded"));
    }

    private async Task ForgetAsync(McpServerDto s)
    {
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("mcp.server.forgetConfirm", ("name", s.Name)), Loc.T("mcp.server.forgetDetail"), Loc.T("mcp.server.forget"), Destructive: true))) return;
        await Page.Api.ForgetOAuthAsync(s.Id);
        Page.Feedback.Success(Loc.T("mcp.server.forgotten"));
    }

    private async Task DeleteAsync(McpServerDto s)
    {
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("mcp.server.deleteConfirm", ("name", s.Name)), Loc.T("mcp.server.deleteDetail"), Loc.T("common.delete"), Destructive: true))) return;
        await Page.Api.DeleteAsync(s.Id);
        Page.Feedback.Success(Loc.T("mcp.server.deleted", ("name", s.Name)));
    }

    // ---- calls

    private static Node? Calls(Query<List<McpCallDto>> query)
    {
        if (query.Data is not { } calls) return query.IsError ? null : Ui.Loading();
        return RowBuilder.Group(Loc.T("mcp.calls.title"), Loc.T("mcp.calls.hint"),
            calls.Count == 0 ? [RowBuilder.NoteLine(Loc.T("mcp.calls.empty"))] : [.. calls.Select(CallRow)]);
    }

    private static Node CallRow(McpCallDto c) => new SettingsRow
    {
        Key = c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        LabelNode = Ui.Row(6,
            Ui.Text($"{c.ServerSlug}/{c.Tool}", 12.5, mono: true),
            c.FrontEra is { Length: > 0 } era ? Ui.Text(Loc.T("mcp.calls.era." + era), 10.5, Ink.Muted, cls: "shrink-0") : null),
        Detail = $"{SettingsFormat.DateTime(c.At, Loc.Language)} · {c.TokenName ?? c.TokenId}",
        Trailing =
        [
            Ui.Text(c.DurationMs + " ms", 11.5, Ink.Muted, cls: "tabular-nums"),
            c.Ok ? Ui.Badge(Loc.T("mcp.calls.ok"), Tone.Green) : Ui.Badge(Loc.T("mcp.calls.error." + (c.ErrorCategory ?? "protocol")), Tone.Red),
        ],
    };
}
