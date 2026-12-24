using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Mcp;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Mcp;

/// <summary>
/// The add / edit sheet of one of the user's own MCP servers (web <c>LocalSheet</c>). Stored environment and header values are never shown: an existing
/// server's boxes start blank with the stored names in the hint, and blank keeps what is stored.
/// </summary>
public sealed partial class LocalMcpSheet : View
{
    private LocalMcpDraft? _draft;

    /// <summary>What is written into clients.</summary>
    public ClientMcpApi Api { get; set; } = null!;

    /// <summary>Where the result is reported.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The definition to edit; null = a new one.</summary>
    public LocalMcpServerDto? Existing { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var d = _draft ??= Existing is null ? new LocalMcpDraft() : new LocalMcpDraft(Existing);
        return new Sheet
        {
            Title = Existing is null ? Loc.T("mcp.local.addTitle") : Loc.T("mcp.local.editTitle", ("name", Existing.Name)),
            Width = 560,
            Body = Ui.Stack(16,
            [
                Ui.Field(Loc.T("mcp.local.transport"), Ui.Row(0, Ui.Segmented(
                    [("stdio", Loc.T("mcp.local.transport.stdio")), ("http", Loc.T("mcp.local.transport.http"))],
                    d.Transport, v => { d.Transport = v; Refresh(); }, Loc.T("mcp.local.transport")))),
                Ui.Field(Loc.T("mcp.local.name"), Ui.TextBox(d.Name, v => { d.Name = v; Refresh(); }, mono: true, name: Loc.T("mcp.local.name"), placeholder: "filesystem"), Loc.T("mcp.local.nameHint")),
                .. d.Transport == "http" ? Http(d) : Stdio(d),
                Ui.Field(Loc.T("mcp.local.clients"), Ui.Stack(8, [.. LocalMcpDraft.Clients.Select(Node? (c) => ClientToggle(d, c.Kind, c.Name))]), Loc.T("mcp.local.clientsHint")),
                Ui.LabeledToggle(d.Enabled, v => { d.Enabled = v; Refresh(); }, Loc.T("mcp.local.enabled")),
            ]),
            Footer = [Ui.CancelButton(), Ui.AsyncButton(Loc.T("common.save"), () => GuardAsync(() => SaveAsync(d)), ButtonVariant.Primary, enabled: d.IsValid, size: ControlSize.Medium)],
        };
    }

    // The keys keep a transport's boxes apart from the other's: they would otherwise share the text of the same place.
    private Node?[] Stdio(LocalMcpDraft d) =>
    [
        Keyed("command", Ui.Field(Loc.T("mcp.local.command"), Ui.TextBox(d.Command, v => { d.Command = v; Refresh(); }, mono: true, name: Loc.T("mcp.local.command"), placeholder: "npx"))),
        Keyed("args", Ui.Field(Loc.T("mcp.local.args"),
            Ui.Area(d.Args, v => d.Args = v, 4, Loc.T("mcp.local.args"), "-y\n@modelcontextprotocol/server-filesystem\n/Users/me/docs", mono: true), Loc.T("mcp.local.argsHint"))),
        Keyed("env", Ui.Field(Loc.T("mcp.local.env"), Ui.Area(d.Env, v => { d.Env = v; Refresh(); }, 3, Loc.T("mcp.local.env"), "API_KEY=...", mono: true),
            Existing is { EnvNames.Count: > 0 } ? Loc.T("mcp.local.envKept", ("names", string.Join(", ", Existing.EnvNames))) : Loc.T("mcp.local.envHint"))),
        LocalMcpDraft.ParseEnv(d.Env) is null ? Ui.Alert(AlertTone.Warning, Loc.T("mcp.local.envInvalid")) : null,
    ];

    private Node?[] Http(LocalMcpDraft d) =>
    [
        Keyed("url", Ui.Field(Loc.T("mcp.local.url"), Ui.TextBox(d.Url, v => { d.Url = v; Refresh(); }, mono: true, name: Loc.T("mcp.local.url"), placeholder: "https://mcp.example.com/mcp"), Loc.T("mcp.local.urlHint"))),
        Keyed("headers", Ui.Field(Loc.T("mcp.local.headers"), Ui.Area(d.Headers, v => { d.Headers = v; Refresh(); }, 3, Loc.T("mcp.local.headers"), "Authorization: Bearer ...", mono: true),
            Existing is { HeaderNames.Count: > 0 } ? Loc.T("mcp.local.headersKept", ("names", string.Join(", ", Existing.HeaderNames))) : Loc.T("mcp.local.headersHint"))),
        LocalMcpDraft.ParseHeaders(d.Headers) is null ? Ui.Alert(AlertTone.Warning, Loc.T("mcp.local.headersInvalid")) : null,
    ];

    private static Node Keyed(string key, Node node)
    {
        node.Key = key;
        return node;
    }

    private Node ClientToggle(LocalMcpDraft d, string kind, string name) => Keyed(kind, Ui.LabeledToggle(d.ChosenClients.Contains(kind), on =>
    {
        if (on) d.ChosenClients.Add(kind);
        else d.ChosenClients.Remove(kind);
        Refresh();
    }, name));

    private async Task SaveAsync(LocalMcpDraft d)
    {
        var body = d.ToBody();
        var saved = Existing is null ? await Api.CreateAsync(body) : await Api.UpdateAsync(Existing.Id, body);
        Feedback.Success(Loc.T(Existing is null ? "mcp.local.created" : "mcp.local.saved", ("name", saved.Name)));
        CloseSheet();
    }
}
