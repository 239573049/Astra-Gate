using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Mcp;

/// <summary>What a successful test of an upstream MCP server found: the names of its tools.</summary>
public sealed partial class McpToolsSheet : View
{
    /// <summary>The server's name.</summary>
    public string Server { get; set; } = "";

    /// <summary>The test's result.</summary>
    public McpTestResultDto Result { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("mcp.server.testToolsTitle", ("name", Server)),
        Description = Loc.T("mcp.server.testOk", ("count", Result.ToolCount)),
        Body = new Div { Class = "max-h-[360px] overflow-y-auto", Children = [Ui.Stack(2, [.. Result.Tools.Select(Node? (tool) => Ui.Selectable(tool, 12, Ink.Secondary, mono: true))])] },
        Footer = [Ui.CancelButton(Loc.T("common.close"))],
    };
}
