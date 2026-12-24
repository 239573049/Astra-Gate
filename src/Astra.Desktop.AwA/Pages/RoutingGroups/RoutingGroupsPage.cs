using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.RoutingGroups;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.RoutingGroups;

/// <summary>
/// The Routing groups page (web <c>RoutingGroupsPage</c>): the model owns the queries (the groups, and their live status polled every 10 s while the page
/// shows); the view draws.
/// </summary>
public sealed class RoutingGroupsPage : PageViewModel
{
    /// <summary>Creates the page over the app context.</summary>
    public RoutingGroupsPage(PageContext context, string? param) : base(AppRoute.RoutingGroups, param, context)
    {
        Api = new RoutingGroupsApi(context.Api, context.Queries);
        Observe(Api.Groups);
        Observe(Api.Status);
        Observe(Api.Models);
    }

    /// <summary>The groups' API (queries and commands).</summary>
    public RoutingGroupsApi Api { get; }

    /// <summary>The feedback surface (toasts, confirmations).</summary>
    public IFeedback Feedback => Context!.Feedback;

    /// <inheritdoc />
    public override string? Subtitle => Loc.T("routingGroups.subtitle");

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
