using Astra.Core.Routing;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using Astra.Desktop.Core.Traces;

namespace Astra.Desktop.Components.Requests;

/// <summary>
/// The small status marks of the request log, built the way <c>web/src/pages/RequestsPage.tsx</c> draws them: the status badge, the
/// reasoning and smart-routing badges, the returned-model and protocol lines. What each says is decided by <see cref="RequestPresentation"/>.
/// </summary>
public static class RequestBadges
{
    private static TraceText T => TraceTexts.FromLoc;

    /// <summary>The status badge (web <c>StatusBadge</c>): spinner on accent while pending, check on green, ban on orange, cross on red.</summary>
    public static Node Status(string status, int? http, string? hint = null)
    {
        var info = RequestPresentation.Status(status, http, hint, T);
        var (variant, icon) = info.Kind switch
        {
            RequestStatusKind.Pending => (BadgeVariant.Secondary, LucideIconKind.LoaderCircle),
            RequestStatusKind.Success => (BadgeVariant.Success, LucideIconKind.CircleCheck),
            RequestStatusKind.Cancelled => (BadgeVariant.Warning, LucideIconKind.Ban),
            _ => (BadgeVariant.Danger, LucideIconKind.CircleX),
        };
        return IconBadge(info.Label, variant, icon, info.Title, info.Kind == RequestStatusKind.Pending ? "animate-spin" : null, "font-medium");
    }

    /// <summary>The "what the client explicitly set" label next to the model name, or null when nothing was recorded (web <c>ReasoningBadge</c>).</summary>
    public static Node? Reasoning(string? effort, string? mode, long? budget)
    {
        var parts = RequestPresentation.ReasoningParts(effort, mode, budget, T);
        return parts.Count == 0
            ? null
            : IconBadge($"{Loc.T("requests.reasoning")}: {string.Join(" · ", parts)}", BadgeVariant.Default, LucideIconKind.Brain,
                $"{Loc.T("requests.reasoning.hint")} {string.Join(" · ", parts)}", null, "max-w-[176px] font-normal");
    }

    /// <summary>How smart routing sent a request to the virtual model, or null for every other request (web <c>RoutingBadge</c>).</summary>
    public static Node? Routing(RoutingReport? routing)
        => RequestPresentation.Routing(routing, T) is { } info
            ? IconBadge(info.Text, info.Ok ? BadgeVariant.Success : BadgeVariant.Warning, info.Ok ? LucideIconKind.CircleCheck : LucideIconKind.CircleAlert, info.Title, null, "max-w-[224px] font-normal")
            : null;

    /// <summary>The model the gateway sent in place of the requested one: "→ upstream", muted (web <c>MappedModel</c>); null when there was none.</summary>
    public static Node? MappedModel(string? requested, string? upstream)
        => RequestPresentation.MappedModel(requested, upstream) is { } mapped
            ? Ui.Tip(RequestPresentation.MappedModelTitle(mapped, T), new Div
            {
                Class = "flex min-w-0 flex-row items-center gap-1 text-[13px] leading-[18.2px] text-muted",
                Children = [Ui.Icon(LucideIconKind.ArrowRight, 12), new Span { Class = "truncate", Children = [mapped] }],
            })
            : null;

    /// <summary>The returned-model line: a check (matches) or arrow (differs) and "一致" / "不一致" when comparable (web <c>ResponseModelTag</c>).</summary>
    public static Node ResponseModel(string? requested, string? upstream, string? response, string status, bool labeled, bool large = false)
    {
        var info = RequestPresentation.ResponseModel(requested, upstream, response, status, labeled, T);
        return Ui.Tip(info.Title, new Div
        {
            Class = Ui.Join("flex min-w-0 flex-row items-center gap-1", large ? "text-[12px] leading-[17px]" : "text-[11px] leading-[15.4px]",
                !info.Comparable ? "text-muted" : info.Matches ? "text-success" : "text-warning"),
            Children =
            [
                info.Comparable ? Ui.Icon(info.Matches ? LucideIconKind.Check : LucideIconKind.ArrowRight, 12) : null,
                new Span { Class = "truncate", Children = [info.Text] },
                info.MatchWord is null ? null : new Span { Class = "shrink-0 text-[10px]", Children = [info.MatchWord] },
            ],
        });
    }

    /// <summary>The protocol line: one protocol, or inbound → upstream in the warning color when the call was translated (web <c>ProtocolTag</c>).</summary>
    public static Node Protocol(string inbound, string? upstream, bool passthrough, bool large = false)
    {
        var info = RequestPresentation.Protocol(inbound, upstream, passthrough);
        var box = new Div
        {
            Class = Ui.Join("flex min-w-0 flex-row items-center", large ? "text-[12px] leading-[17px]" : "text-[11px] leading-[15.4px]", info.Upstream is null ? "gap-1.5 text-muted" : "gap-1 text-warning"),
            Children = [BrandIcon.Protocol(info.Inbound, 11, "currentColor"), new Span { Class = "truncate", Children = [info.Inbound] }],
        };
        if (info.Upstream is not { } to) return box;
        box.Children.Add(Ui.Icon(LucideIconKind.ArrowRight, 11));
        box.Children.Add(BrandIcon.Protocol(to, 11, "currentColor"));
        box.Children.Add(new Span { Class = "truncate", Children = [to] });
        return box;
    }

    /// <summary>The reasoning settings of the detail (web <c>ReasoningValue</c>), or an explicit muted "not recorded".</summary>
    public static Node ReasoningValue(string? effort, string? mode, long? budget)
    {
        var parts = RequestPresentation.ReasoningParts(effort, mode, budget, T);
        return Ui.Tip(Loc.T("requests.reasoning.hint"), parts.Count == 0
            ? Ui.Text(Loc.T("requests.reasoning.notRecorded"), 12, Ink.Muted)
            : Ui.Text(string.Join(" · ", parts), 12));
    }

    private static Node IconBadge(string text, BadgeVariant variant, LucideIconKind icon, string? tip, string? iconClass, string cls)
        => Ui.Tip(tip, new Badge
        {
            Variant = variant,
            Class = Ui.Join("min-h-[22px] min-w-0 gap-1 px-2 py-0 text-[11px]", cls),
            Children = [Ui.Icon(icon, 12, cls: iconClass), new Span { Class = "min-w-0 truncate", Children = [text] }],
        });
}
