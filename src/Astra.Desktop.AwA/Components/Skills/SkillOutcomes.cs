using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Skills;

/// <summary>How the result of an action over several Skills is told.</summary>
internal static class SkillOutcomes
{
    /// <summary>The success toast, or how many failed and why the first one did.</summary>
    public static void Report(IFeedback feedback, List<SkillOutcomeDto> outcomes, string success)
    {
        var failed = outcomes.Where(o => !o.Ok).ToList();
        if (failed.Count == 0) feedback.Success(success);
        else feedback.Error(Loc.T("skills.toast.partial", ("ok", outcomes.Count - failed.Count), ("failed", failed.Count), ("reason", failed[0].Reason ?? "")));
    }
}
