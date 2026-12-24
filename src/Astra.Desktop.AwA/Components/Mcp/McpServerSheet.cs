using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Mcp;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Mcp;

/// <summary>
/// The add / edit sheet of an upstream MCP server (web <c>ServerSheet</c>). A stored header value is never shown: an existing header reads
/// "keep current value" until a new one is typed, and is then sent as null — which the server reads as "keep what is stored".
/// </summary>
public sealed partial class McpServerSheet : View
{
    private Draft? _draft;

    /// <summary>The MCP gateway's API.</summary>
    public McpApi Api { get; set; } = null!;

    /// <summary>Where the result is reported.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The server to edit; null = a new one.</summary>
    public McpServerDto? Existing { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var d = _draft ??= new Draft(Existing);
        return new Sheet
        {
            Title = Existing is null ? Loc.T("mcp.server.addTitle") : Loc.T("mcp.server.editTitle", ("name", Existing.Name)),
            Width = 560,
            Body = Ui.Stack(16,
                Ui.Field(Loc.T("mcp.server.name"), Ui.TextBox(d.Name, v => { d.Name = v; Refresh(); }, name: Loc.T("mcp.server.name"))),
                Ui.Field(Loc.T("mcp.server.url"), Ui.TextBox(d.Url, v => { d.Url = v; Refresh(); }, mono: true, name: Loc.T("mcp.server.url"), placeholder: "https://mcp.example.com/mcp"),
                    Loc.T("mcp.server.urlHint")),
                Ui.Field(Loc.T("mcp.server.transport"), Ui.Row(0, Ui.Segmented(
                    [("http", Loc.T("mcp.server.transport.http")), ("sse", Loc.T("mcp.server.transport.sse"))],
                    d.Transport, v => { d.Transport = v; Refresh(); }, Loc.T("mcp.server.transport"))), Loc.T("mcp.server.transportHint")),
                Ui.Field(Loc.T("mcp.server.auth"), Ui.Row(0, Ui.Segmented(
                    [("none", Loc.T("mcp.server.auth.none")), ("header", Loc.T("mcp.server.auth.header")), ("oauth", Loc.T("mcp.server.auth.oauth"))],
                    d.AuthType, v => { d.AuthType = v; Refresh(); }, Loc.T("mcp.server.auth")))),
                d.AuthType == "oauth" ? Ui.Alert(AlertTone.Warning, Loc.T("mcp.server.oauthNote")) : null,
                d.AuthType == "header" ? Ui.Field(Loc.T("mcp.server.headers"), Headers(d), Loc.T("mcp.server.headersHint")) : null,
                Ui.Field(Loc.T("mcp.server.slug"), Ui.TextBox(d.Slug, v => d.Slug = v, mono: true, name: Loc.T("mcp.server.slug"), placeholder: Existing is null ? "github" : null),
                    Loc.T("mcp.server.slugHint")),
                Ui.Field(Loc.T("mcp.server.timeout"), Ui.Number(d.Timeout, v => d.Timeout = v is { } n ? (int)n : 60, 120, Loc.T("mcp.server.timeout"), integer: true, min: 1),
                    Loc.T("mcp.server.timeoutHint")),
                Ui.LabeledToggle(d.Enabled, v => { d.Enabled = v; Refresh(); }, Loc.T("mcp.server.enabled"))),
            Footer = [Ui.CancelButton(), Ui.AsyncButton(Loc.T("common.save"), () => GuardAsync(() => SaveAsync(d)), ButtonVariant.Primary, enabled: d.IsValid, size: ControlSize.Medium)],
        };
    }

    private Node Headers(Draft d) => Ui.Stack(8,
    [
        .. d.Headers.Select(Node? (h) => new Div
        {
            Key = h.Id.ToString(CultureInfo.InvariantCulture),
            Class = "flex min-w-0 flex-row items-center gap-2",
            Children =
            [
                Ui.TextBox(h.Name, v => { h.Name = v; Refresh(); }, 160, mono: true, name: Loc.T("mcp.server.headerName"), placeholder: "Authorization", readOnly: h.Kept),
                Ui.Secret(h.Value, v => { h.Value = v; Refresh(); }, 260, Loc.T("mcp.server.headerValue"), h.Kept ? Loc.T("mcp.server.headerKept") : "Bearer …", mono: true),
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("mcp.server.removeHeader"), () => { d.Headers.Remove(h); Refresh(); }),
            ],
        }),
        Ui.Row(0, Ui.Button(Loc.T("mcp.server.addHeader"), () => { d.AddHeader("", kept: false); Refresh(); }, icon: LucideIconKind.Plus)),
    ]);

    private async Task SaveAsync(Draft d)
    {
        var body = McpApi.ServerBody(d.Name, d.Slug, d.Url, d.Transport, d.AuthType, d.Enabled, d.Timeout,
            d.Headers.Select(h => new KeyValuePair<string, string?>(h.Name, h.Kept && h.Value.Length == 0 ? null : h.Value)));
        var saved = Existing is null ? await Api.CreateAsync(body) : await Api.UpdateAsync(Existing.Id, body);
        Feedback.Success(Loc.T(Existing is null ? "mcp.server.created" : "mcp.server.saved", ("name", saved.Name)));
        CloseSheet();
    }

    private sealed class HeaderDraft(int id, string name, bool kept)
    {
        public int Id { get; } = id;
        public string Name { get; set; } = name;
        public string Value { get; set; } = "";
        public bool Kept { get; } = kept;
    }

    private sealed class Draft
    {
        private int _ids;

        public Draft(McpServerDto? s)
        {
            if (s is null) return;
            (Name, Slug, Url, Transport, AuthType, Enabled, Timeout) = (s.Name, s.Slug, s.Url, s.Transport, s.AuthType, s.Enabled, s.TimeoutSeconds);
            foreach (var header in s.HeaderNames) AddHeader(header, kept: true);
        }

        public string Name { get; set; } = "";
        public string Slug { get; set; } = "";
        public string Url { get; set; } = "";
        public string Transport { get; set; } = "http";
        public string AuthType { get; set; } = "none";
        public bool Enabled { get; set; } = true;
        public int Timeout { get; set; } = 60;
        public List<HeaderDraft> Headers { get; } = [];

        public bool IsValid => Name.Trim().Length > 0 && Url.Trim().Length > 0
            && (AuthType != "header" || Headers.Any(h => h.Name.Trim().Length > 0 && (h.Value.Length > 0 || h.Kept)));

        public void AddHeader(string name, bool kept) => Headers.Add(new HeaderDraft(_ids++, name, kept));
    }
}
