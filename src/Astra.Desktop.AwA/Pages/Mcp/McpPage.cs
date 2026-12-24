using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Mcp;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Mcp;

/// <summary>The MCP gateway page (web <c>McpPage</c>): the model owns the queries (settings, servers, calls, polled while the page shows); the view draws.</summary>
public sealed class McpPage : PageViewModel
{
    /// <summary>Creates the page over the app context.</summary>
    public McpPage(PageContext context, string? param) : base(AppRoute.Mcp, param, context)
    {
        Api = new McpApi(context.Api, context.Queries);
        ClientApi = new ClientMcpApi(context.Api, context.Queries);
        Tokens = context.Tokens.Tokens;
        Observe(Api.Settings);
        Observe(Api.Servers);
        Observe(Api.Calls);
        Observe(ClientApi.Entries);
        Observe(ClientApi.Servers);
        Observe(Tokens);
    }

    /// <summary>The MCP gateway's API (queries and commands).</summary>
    public McpApi Api { get; }

    /// <summary>What the page writes into clients: the gateway entry and the user's own servers (issue #34).</summary>
    public ClientMcpApi ClientApi { get; }

    /// <summary>The tokens, for the "apply to clients" token picker.</summary>
    public Query<List<TokenDto>> Tokens { get; }

    /// <summary>The feedback surface (toasts, confirmations).</summary>
    public IFeedback Feedback => Context!.Feedback;

    /// <summary>Goes to the Tools page (the built-in server's settings).</summary>
    public void OpenTools() => Context!.Navigator.Navigate(nameof(AppRoute.Tools));

    /// <inheritdoc />
    public override string? Subtitle => Loc.T("mcp.subtitle");

    /// <inheritdoc />
    public override async Task WhenSettledAsync(CancellationToken ct = default)
    {
        for (var i = 0; i < 2; i++)
        {
            await Context!.Queries.WhenIdleAsync(ct: ct);
            await Task.Delay(40, ct);
        }
    }
}
