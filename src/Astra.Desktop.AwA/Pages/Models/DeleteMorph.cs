using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Pages.Models;

/// <summary>A destructive action that confirms in place (web <c>DeleteMorph</c>): Arc's confirm morph instead of a separate dialog.</summary>
internal static class DeleteMorph
{
    /// <summary>A delete button that asks <paramref name="prompt"/> and runs <paramref name="confirm"/>; an exception becomes its error state with a retry.</summary>
    public static Node Create(string prompt, Func<Task> confirm) => new ConfirmMorph
    {
        Label = Loc.T("common.delete"),
        Icon = Lucide.Document(LucideIconKind.Trash2),
        Prompt = prompt,
        ConfirmLabel = Loc.T("common.delete"),
        CancelLabel = Loc.T("common.cancel"),
        PendingLabel = Loc.T("common.deleting"),
        DoneLabel = Loc.T("common.deleted"),
        ErrorLabel = Loc.T("common.error"),
        RetryLabel = Loc.T("common.retry"),
        ConfirmAction = confirm,
    };
}
