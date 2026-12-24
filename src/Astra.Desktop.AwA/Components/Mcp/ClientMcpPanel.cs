using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Mcp;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Mcp;

/// <summary>
/// "Apply to clients" (web <c>ClientMcpEntries</c>, issue #34): picks a token that has MCP servers bound and writes <c>&lt;gateway&gt;/mcp</c> plus
/// that token into Claude Code's or Codex's own MCP settings. The server writes the key; it never comes back.
/// </summary>
public sealed partial class ClientMcpPanel : View
{
    private static readonly (string Kind, string Name)[] Clients = [("claude-code", "Claude Code"), ("codex", "Codex")];

    private readonly Dictionary<string, string> _picked = [];

    /// <summary>What is written into clients.</summary>
    public ClientMcpApi Api { get; set; } = null!;

    /// <summary>Toasts and confirmations.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The tokens to pick from.</summary>
    public Query<List<TokenDto>> Tokens { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var tokens = Use(Tokens).Data;
        var query = Use(Api.Entries);
        if (query.Data is not { } entries)
            return query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading();
        // tokens that can reach MCP at all; a token with nothing bound would give the client an empty server list
        var eligible = (tokens ?? []).Where(t => t.Enabled && t.McpServers is { Count: > 0 }).Select(t => (t.Id, t.Name)).ToList();
        return RowBuilder.Group(Loc.T("mcp.clients.title"), Loc.T("mcp.clients.stdio"),
        [
            RowBuilder.NoteLine(Loc.T("mcp.clients.hint")),
            tokens is not null && eligible.Count == 0 ? RowBuilder.NoteLine(Loc.T("mcp.clients.noToken")) : null,
            .. Clients.Select(c => entries.FirstOrDefault(e => e.Kind == c.Kind) is { } entry ? ClientRow(c.Name, entry, eligible) : null),
        ]);
    }

    /// <summary>The badge tone of an entry's state in a client (also of the user's own servers).</summary>
    internal static Tone ToneOf(string state) => state switch
    {
        "applied" => Tone.Green,
        "drifted" => Tone.Orange,
        "conflict" => Tone.Red,
        _ => Tone.Neutral,
    };

    private Node ClientRow(string name, ClientMcpDto entry, List<(string Id, string Name)> eligible)
    {
        var tokenId = _picked.TryGetValue(entry.Kind, out var picked) && eligible.Any(t => t.Id == picked) ? picked
            : eligible.Any(t => t.Id == entry.TokenId) ? entry.TokenId : eligible.FirstOrDefault().Id;
        var written = entry.State is "applied" or "drifted";
        var drifted = entry.State == "drifted";
        return new Div
        {
            Key = entry.Kind,
            Children =
            [
                new SettingsRow
                {
                    LabelNode = Ui.Row(8, Ui.Text(name, 13, weight: Weight.SemiBold), Ui.Badge(Loc.T("mcp.clients.state." + entry.State), ToneOf(entry.State))),
                    DetailNode = Ui.Stack(2,
                        Ui.Text(entry.File, 11.5, Ink.Muted, mono: true, wrap: true),
                        entry.State == "applied" && entry.TokenName is { Length: > 0 } token ? Ui.Text(Loc.T("mcp.clients.usesToken", ("name", token)), 11.5, Ink.Muted, wrap: true) : null,
                        entry.Error is { Length: > 0 } error ? Ui.Text(Loc.T("mcp.clients.unreadable", ("error", error)), 11.5, Ink.Danger, wrap: true) : null),
                    Trailing =
                    [
                        eligible.Count > 0
                            ? Ui.Choice(eligible, tokenId, v => { _picked[entry.Kind] = v; Refresh(); }, 176, $"{name} {Loc.T("mcp.clients.token")}", Loc.T("mcp.clients.pickToken"))
                            : null,
                        Ui.Button(Loc.T(written ? "mcp.clients.replace" : "mcp.clients.apply"), () => Write(name, entry, tokenId, force: false), ButtonVariant.Primary,
                            enabled: tokenId is not null && entry.State != "conflict"),
                        written ? Ui.Button(Loc.T(drifted ? "mcp.clients.forceRemove" : "mcp.clients.remove"), () => Guard(() => TakeAsync(name, entry, drifted))) : null,
                    ],
                },
                entry.GatewayEnabled ? null : RowBuilder.AlertLine(AlertTone.Warning, Loc.T("mcp.clients.gatewayOff")),
                entry is { State: "conflict", Error: null } ? RowBuilder.AlertLine(AlertTone.Warning, Loc.T("mcp.clients.conflict")) : null,
                drifted
                    ? new Div
                    {
                        Class = "px-4 pt-1 pb-2.5",
                        Children =
                        [
                            Ui.Split(Ui.Text(Loc.T("mcp.clients.drifted"), 12, Ink.Muted, wrap: true),
                                Ui.Button(Loc.T("mcp.clients.force"), () => Write(name, entry, tokenId, force: true), enabled: tokenId is not null), 12),
                        ],
                    }
                    : null,
            ],
        };
    }

    private void Write(string name, ClientMcpDto entry, string? tokenId, bool force)
    {
        if (tokenId is null) return;
        Guard(async () =>
        {
            await Api.ApplyAsync(entry.Kind, tokenId, force);
            Feedback.Success(Loc.T("mcp.clients.applied", ("client", name)));
        });
    }

    private async Task TakeAsync(string name, ClientMcpDto entry, bool force)
    {
        if (force && !await Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("mcp.clients.forceRemove"), entry.File, Loc.T("mcp.clients.forceRemove"), Destructive: true))) return;
        await Api.RemoveAsync(entry.Kind, force);
        Feedback.Success(Loc.T("mcp.clients.removed", ("client", name)));
    }
}
