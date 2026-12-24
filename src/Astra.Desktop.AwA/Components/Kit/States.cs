using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Kit;

/// <summary>What a page shows instead of its content: nothing yet, a failure, still loading.</summary>
public static partial class Ui
{
    /// <summary>Web <c>EmptyState</c>: an icon, a headline, a sentence on what to do and an action, with generous padding.</summary>
    public static Node Empty(string title, string? detail = null, LucideIconKind icon = LucideIconKind.Inbox, params Node?[] actions)
        => EmptyBody(title, detail, Icon(icon, 20), actions);

    /// <summary>An empty state with its own icon (a client's logo).</summary>
    public static Node Empty(string title, string? detail, Node icon, params Node?[] actions) => EmptyBody(title, detail, icon, actions);

    /// <summary>A failed load: the message and, with <paramref name="retry"/>, a Retry button.</summary>
    public static Node ErrorState(string? message, Action? retry = null, string? title = null)
        => EmptyBody(title ?? Loc.T("common.error"), message, Icon(LucideIconKind.CircleAlert, 20, Ink.Danger), retry is null ? null : Button(Loc.T("common.retry"), retry));

    /// <summary>Web <c>Spinner</c>: placeholder lines while a page's data loads.</summary>
    public static Node Loading(int lines = 2) => new Skeleton { Shape = SkeletonShape.Text, Lines = lines };

    private static Node EmptyBody(string title, string? detail, Node icon, params Node?[] actions)
        => new Div
        {
            Class = "flex min-w-0 flex-col items-center justify-center gap-2 px-6 py-12 text-center",
            Children =
            [
                new Div { Class = "flex size-12 items-center justify-center rounded-control border border-border bg-surface-muted text-secondary", Children = [icon] },
                new Div { Class = Join("mt-1 max-w-72 text-[15px] font-semibold text-foreground", KitStyle.HasCjk(title) ? null : "text-balance"), Children = [title] },
                string.IsNullOrEmpty(detail) ? null : new Div { Class = Join("max-w-72 whitespace-pre-wrap text-[13px] text-secondary", KitStyle.HasCjk(detail) ? null : "text-balance"), Children = [detail] },
                actions.Any(a => a is not null) ? new Div { Class = "mt-2 flex flex-row flex-wrap justify-center gap-2", Children = [.. actions] } : null,
            ],
        };
}
