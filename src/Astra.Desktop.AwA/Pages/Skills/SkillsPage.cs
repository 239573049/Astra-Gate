using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Library;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Skills;

/// <summary>
/// The Skills page (web <c>SkillsPage</c>): the model owns the query (polled while the page shows) and what must outlive the view — the tab, the
/// search text, the found Skills ticked for migration; the view draws.
/// </summary>
public sealed class SkillsPage : PageViewModel
{
    /// <summary>Creates the page over the app context.</summary>
    public SkillsPage(PageContext context, string? param) : base(AppRoute.Skills, param, context)
    {
        Api = new SkillsApi(context.Api, context.Queries);
        Observe(Api.Library);
    }

    /// <summary>The Skills API (query and commands).</summary>
    public SkillsApi Api { get; }

    /// <summary>The feedback surface (toasts, confirmations).</summary>
    public IFeedback Feedback => Context!.Feedback;

    /// <summary>The tab shown: <c>managed</c> or <c>found</c>.</summary>
    public string Tab { get; set; } = "managed";

    /// <summary>The search text of the managed list.</summary>
    public string Search { get; set; } = "";

    /// <summary>The found Skills ticked for migration; null until the user first touches it (then every one the skills CLI does not manage).</summary>
    public HashSet<string>? Selected { get; set; }

    /// <inheritdoc />
    public override string? Subtitle => Loc.T("skills.subtitle");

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
