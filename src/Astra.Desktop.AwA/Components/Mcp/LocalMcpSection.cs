using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Mcp;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Mcp;

/// <summary>
/// "Your own MCP servers" (web <c>LocalMcpServers</c>, issue #34): a local command (stdio) or a remote address defined once and written into the chosen
/// clients' own MCP lists. Astra never runs or proxies them. Environment and header values stay on the server: rows show names only.
/// </summary>
public sealed partial class LocalMcpSection : View
{
    /// <summary>What is written into clients.</summary>
    public ClientMcpApi Api { get; set; } = null!;

    /// <summary>Toasts and confirmations.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render() => Ui.Stack(8,
        new Div
        {
            Class = "ml-1 min-w-0",
            Children =
            [
                Ui.Split(
                    Ui.Stack(2, Ui.Text(Loc.T("mcp.local.title"), 12, Ink.Secondary, Weight.Medium), Ui.Text(Loc.T("mcp.local.hint"), 11.5, Ink.Muted, wrap: true)),
                    Ui.Row(8,
                        Ui.Button(Loc.T("mcp.local.import"), () => _ = Overlays.ShowAsync(() => new LocalMcpImportSheet { Api = Api, Feedback = Feedback }), icon: LucideIconKind.Download),
                        Ui.Button(Loc.T("mcp.local.add"), () => Edit(null), ButtonVariant.Primary, LucideIconKind.Plus)), 12),
            ],
        },
        Servers(Use(Api.Servers)));

    private void Edit(LocalMcpServerDto? server) => _ = Overlays.ShowAsync(() => new LocalMcpSheet { Api = Api, Feedback = Feedback, Existing = server });

    private Node Servers(Query<List<LocalMcpServerDto>> query) => query.Data is not { } servers
        ? query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading()
        : servers.Count == 0
            ? Ui.Card(Ui.Empty(Loc.T("mcp.local.emptyTitle"), Loc.T("mcp.local.emptyDetail"), LucideIconKind.Terminal))
            : RowBuilder.Group(null, Loc.T("mcp.local.footer"), [.. servers.Select(ServerRow)]);

    private Node ServerRow(LocalMcpServerDto s)
    {
        var extra = s.Transport == "http"
            ? s.HeaderNames.Count > 0 ? Loc.T("mcp.local.headerCount", ("count", s.HeaderNames.Count)) : null
            : s.EnvNames.Count > 0 ? Loc.T("mcp.local.envCount", ("count", s.EnvNames.Count)) : null;
        var summary = LocalMcpDraft.Summary(s);
        return new SettingsRow
        {
            Key = s.Id,
            LabelNode = Ui.Row(8, Ui.Text(s.Name, 13, weight: Weight.SemiBold, mono: true), s.Enabled ? null : Ui.Badge(Loc.T("mcp.local.off"))),
            DetailNode = Ui.Stack(4,
            [
                Ui.Text(extra is null ? summary : $"{summary} · {extra}", 11.5, Ink.Muted, mono: true, wrap: true),
                // not wanted and not there: nothing to say
                .. s.Placements.Where(p => p.Wanted || p.State != "missing").Select(Node? (p) => Placement(s, p)),
            ]),
            Trailing =
            [
                LocalMcpDraft.NeedsAttention(s) ? Ui.Button(Loc.T("mcp.local.rewrite"), () => Guard(() => RewriteAsync(s, force: false))) : null,
                Ui.Menu(s.Name, LucideIconKind.Ellipsis,
                [
                    new(Loc.T("common.edit"), LucideIconKind.Pencil, () => Edit(s)),
                    new(Loc.T("common.delete"), LucideIconKind.Trash2, () => Guard(() => DeleteAsync(s)), Destructive: true, SeparatorBefore: true),
                ]),
            ],
        };
    }

    private Node Placement(LocalMcpServerDto s, LocalMcpPlacementDto p)
    {
        var block = Ui.Stack(4,
            Ui.Row(6,
                Ui.Text(LocalMcpDraft.ClientName(p.Kind), 12, Ink.Secondary),
                Ui.Badge(Loc.T("mcp.local.state." + p.State), ClientMcpPanel.ToneOf(p.State), p.File),
                p is { State: "drifted", Wanted: true } ? Ui.Button(Loc.T("mcp.clients.force"), () => Guard(() => RewriteAsync(s, force: true))) : null),
            p.Error is { Length: > 0 } error ? Ui.Text(error, 11.5, Ink.Danger, wrap: true) : null);
        block.Key = $"{p.Kind}@{p.Project}";
        return block;
    }

    private async Task RewriteAsync(LocalMcpServerDto s, bool force)
    {
        await Api.RewriteAsync(s.Id, force);
        Feedback.Success(Loc.T("mcp.local.applied", ("name", s.Name)));
    }

    private async Task DeleteAsync(LocalMcpServerDto s)
    {
        if (!await Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("mcp.local.deleteTitle", ("name", s.Name)), Loc.T("mcp.local.deleteDetail"), Loc.T("common.delete"), Destructive: true))) return;
        await Api.DeleteAsync(s.Id);
        Feedback.Success(Loc.T("mcp.local.deleted", ("name", s.Name)));
    }
}
