using System.Globalization;
using Astra.Api.Contracts;
using Astra.Core.Requests;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using AwAUI;
using ScrollController = AwAUI.UI.ScrollController;

namespace Astra.Desktop.Components.Traces;

/// <summary>What the activity feed asks of its page: names, the clock and what a click / hover / the content switch does.</summary>
/// <param name="NameOf">A provider's and an account's display names (the route line).</param>
/// <param name="NowMs">The page clock in Unix ms (a running request's elapsed time).</param>
/// <param name="Hover">The pointer entered a card (null: left the feed); the canvas highlights its path.</param>
/// <param name="Open">Opens a request's trace.</param>
/// <param name="SetContent">Turns conversation content recording on or off (the <c>traceContent</c> setting).</param>
/// <param name="ClientLabel">A client kind's display name (icon fallback).</param>
public sealed record ActivityRailActions(Func<string?, string?, (string Provider, string? Account)> NameOf, Func<double> NowMs,
    Action<ActivityItem?> Hover, Action<string> Open, Action<bool> SetContent, Func<string?, string> ClientLabel);

/// <summary>
/// The activity feed beside the topology (activity.tsx <c>ActivityRail</c>): one card per request — why it was sent (the user's prompt or which tool results), the route it
/// took (each account or provider, a refusal with its status and why it moved on) and what came back (thinking time and size, the start of the reply, each tool call with its
/// arguments as key / value pairs). The header's switch flips the <c>traceContent</c> setting; a card under the pointer highlights its path on the canvas. A card is
/// rebuilt only when what it shows changes; a running one's elapsed time ticks with the page.
/// </summary>
public sealed partial class ActivityRailView : View
{
    // New requests come in on top: anchored to the card in view, the feed would scroll away from them.
    private readonly ScrollController _scroll = new() { ScrollAnchoring = false };

    /// <summary>What the feed asks of its page.</summary>
    public ActivityRailActions Actions { get; set; } = null!;

    /// <summary>The requests, newest first.</summary>
    public IReadOnlyList<ActivityItem> Items { get; set; } = [];

    /// <summary>Whether conversation content is recorded.</summary>
    public bool ContentOn { get; set; }

    /// <summary>Whether the switch may be used (the settings are read, no save runs).</summary>
    public bool ContentReady { get; set; }

    /// <summary>The card whose path the canvas lights.</summary>
    public string? Highlighted { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var p = TracePalette.Current;
        var now = Actions.NowMs();
        var list = new Div { Class = "flex min-w-0 flex-col gap-2 p-2.5" };
        if (!ContentOn && Items.Any(i => !i.Live && i.Tools.Any(c => string.IsNullOrEmpty(c.Arguments))))
            list.Children.Add(new Div { Key = "off", Class = "rounded-control bg-surface-muted px-2.5 py-2 text-[11.5px] text-secondary", Children = [Loc.T("traces.activity.contentOff")] });
        if (Items.Count == 0)
            list.Children.Add(new Div { Key = "empty", Class = "px-1 py-6 text-center text-[12.5px] text-secondary", Children = [Loc.T("traces.activity.empty")] });
        foreach (var item in Items)
        {
            var pending = item.Request.Status == "pending";
            list.Children.Add(new ActivityCard
            {
                Key = item.Id, Actions = Actions, Card = new ActivityCardModel(item, Signature(item)), Highlighted = item.Id == Highlighted,
                Elapsed = TraceFormat.Ms(pending ? Math.Max(0, now - item.Request.StartedAtUtc.ToUnixTimeMilliseconds()) : item.Request.TotalMs),
            });
        }
        return new Div
        {
            Class = "flex min-h-0 w-[360px] shrink-0 flex-col overflow-hidden rounded-panel border bg-surface",
            Style = $"border-color:{TracePalette.Css(p.Separator)}",
            Children =
            [
                new Div
                {
                    Class = "flex shrink-0 flex-row items-center gap-2 px-3 py-2",
                    Children =
                    [
                        Ui.Grow(Ui.Stack(0, Ui.Text(Loc.T("traces.activity.title"), 13, weight: Weight.SemiBold), Ui.Text(Loc.T("traces.activity.hint"), 11, Ink.Secondary))),
                        Ui.Tip(Loc.T("traces.activity.contentHint"), new Div
                        {
                            Class = "flex shrink-0 flex-row items-center gap-2",
                            Children = [Ui.Text(Loc.T("traces.activity.content"), 12), Ui.Toggle(ContentOn, Actions.SetContent, Loc.T("traces.activity.content"), ContentReady)],
                        }, Side.Bottom),
                    ],
                },
                Ui.Divider(),
                new Div { Class = "min-h-0 flex-1 overflow-x-hidden overflow-y-auto", ScrollController = _scroll, OnPointerLeave = _ => Actions.Hover(null), Children = [list] },
            ],
        };
    }

    /// <summary>Everything a card shows except its elapsed time and highlight: a change rebuilds it.</summary>
    private string Signature(ActivityItem i)
    {
        var r = i.Request;
        return string.Join('\u0001', i.Live, r.Status, r.HttpStatus, r.Stage, r.RequestedModel, i.Step, i.FinishReason, i.ErrorMessage, i.Reply,
            i.Cause?.Kind, i.Cause?.Prompt, string.Join(',', i.Cause?.ToolResults.Select(x => $"{x.Name}/{x.Error}/{x.Chars}") ?? []),
            string.Join(',', i.Attempts.Select(a => $"{a.ProviderId}/{a.AccountId}/{a.Status}/{a.EndMs}/{a.Retry}/{Actions.NameOf(a.ProviderId ?? r.ProviderId, a.AccountId)}")),
            string.Join(',', i.Tools.Select(c => $"{c.Name}/{c.Arguments?.Length}")),
            Math.Round((i.ThinkMs ?? 0) / 1000), Math.Round((i.TextMs ?? 0) / 1000), i.ThinkChars, i.TextChars, r.TotalInputTokens, r.TotalOutputTokens,
            Actions.NameOf(r.ProviderId, r.AccountId));
    }
}

/// <summary>A request with what its card shows of it: equal while that is the same, however often the feed was fetched again.</summary>
internal sealed class ActivityCardModel(ActivityItem item, string signature) : IEquatable<ActivityCardModel>
{
    /// <summary>The request.</summary>
    public ActivityItem Item { get; } = item;

    private string Signature { get; } = signature;

    public bool Equals(ActivityCardModel? other) => other is not null && other.Item.Id == Item.Id && other.Signature == Signature;

    public override bool Equals(object? obj) => Equals(obj as ActivityCardModel);

    public override int GetHashCode() => Signature.GetHashCode(StringComparison.Ordinal);
}

/// <summary>One request of the feed.</summary>
internal sealed partial class ActivityCard : View
{
    private readonly HashSet<int> _closed = [];

    /// <summary>What the feed asks of its page.</summary>
    public ActivityRailActions Actions { get; set; } = null!;

    /// <summary>The request.</summary>
    public ActivityCardModel Card { get; set; } = null!;

    /// <summary>Its path is lit on the canvas.</summary>
    public bool Highlighted { get; set; }

    /// <summary>How long it took, or has been running.</summary>
    public string Elapsed { get; set; } = "";

    /// <inheritdoc />
    protected override Node Render()
    {
        var p = TracePalette.Current;
        var item = Card.Item;
        var pending = item.Request.Status == "pending";
        var card = new Div
        {
            // the highlight is an inner ring, so that a card does not change its size under the pointer
            Class = "flex min-w-0 shrink-0 flex-col gap-2 rounded-[11px] border p-2.5",
            Style = $"background:{TracePalette.Css(p.SurfaceSolid)};border-color:{TracePalette.Css(Highlighted ? p.Accent : pending ? TracePalette.WithAlpha(p.Accent, 0.45) : p.Separator)}"
                + (Highlighted ? $";box-shadow:inset 0 0 0 1px {TracePalette.Css(p.Accent)}" : ""),
            OnPointerEnter = _ => Actions.Hover(Card.Item),
            Children = [Head(item, pending, p), Cause(item, p), Route(item, pending, p), Output(item, pending), pending ? null : Foot(item, p)],
        };
        card.Attributes["data-activity"] = item.Id;
        return card;
    }

    private Div Head(ActivityItem item, bool pending, TracePalette p)
    {
        var r = item.Request;
        var failed = !pending && r.Status != "success";
        return new Div
        {
            Class = "flex min-w-0 flex-row items-center gap-[7px]",
            Children =
            [
                string.IsNullOrEmpty(r.ClientKind) ? null : BrandIcon.Client(r.ClientKind, 16, fallbackName: Actions.ClientLabel(r.ClientKind)),
                Ui.Text(TraceFormat.ShortModel(r.RequestedModel), 12, weight: Weight.SemiBold),
                item.Step is { } step ? Ui.Text("#" + step.ToString(CultureInfo.InvariantCulture), 12, Ink.Secondary, cls: "shrink-0") : null,
                new Div
                {
                    Class = "flex min-w-0 flex-1 flex-row items-center gap-1",
                    Children = pending ? [TraceUi.LivePulse(), TraceUi.Text(TraceAnalysis.StageText(r, TraceTexts.FromLoc), 11, p.Accent)]
                        : !failed ? []
                        :
                        [
                            new Span
                            {
                                Class = "rounded-[9px] border px-1.5 text-[11px]", Style = $"color:{TracePalette.Css(p.Red)};border-color:{TracePalette.Css(p.Red)}",
                                Children = [r.HttpStatus is { } http and not 0 ? http.ToString(CultureInfo.InvariantCulture) : Loc.T("traces.live.failed")],
                            },
                        ],
                },
                Ui.Text(Elapsed, 11.5, Ink.Secondary, cls: "shrink-0 tabular-nums"),
                item.Live && pending ? null : OpenButton(item.Id),
            ],
        };
    }

    private Node OpenButton(string id)
    {
        var label = Loc.T("traces.activity.open");
        var button = new Button
        {
            AriaLabel = label,
            Class = "flex shrink-0 cursor-pointer items-center justify-center rounded-[6px] border-0 bg-transparent p-0.5 text-secondary outline-none hover:bg-surface-muted focus-visible:ring-2 focus-visible:ring-focus-ring",
            OnClick = _ => Actions.Open(id),
            Children = [Ui.Icon(LucideIconKind.ArrowUpRight, 14)],
        };
        button.Attributes["type"] = "button";
        return Ui.Tip(label, button);
    }

    private static Div? Cause(ActivityItem item, TracePalette p)
    {
        if (item.Cause is not { } cause) return null;
        if (cause.Kind == "user")
            return Line(Loc.T("traces.activity.cause"), Ui.Stack(6, Chip("user", Loc.T("traces.cause.user"), p),
                string.IsNullOrEmpty(cause.Prompt) ? null : new Div { Class = "line-clamp-3 min-w-0 text-[12px] break-words", Children = [cause.Prompt] }));
        return Line(Loc.T("traces.activity.cause"), Ui.Wrap(6, 4,
        [
            Chip("result", Loc.T("traces.cause.tool_result"), p),
            .. cause.ToolResults.Select(x => (Node?)new Div
            {
                Class = "flex min-w-0 flex-row items-center gap-1 text-[11.5px]",
                Children =
                [
                    Ui.Text(x.Name ?? "?", 11.5),
                    TraceUi.Text(x.Error == true ? "✕" : "✓", 11.5, x.Error == true ? p.Red : p.Green, Weight.Bold),
                    Ui.Text(Loc.T("traces.cause.chars", ("count", TraceFormat.Tokens(x.Chars, true))), 11.5, Ink.Secondary, cls: "shrink-0"),
                ],
            }),
        ]));
    }

    private Div? Route(ActivityItem item, bool pending, TracePalette p)
    {
        var r = item.Request;
        IReadOnlyList<RequestAttempt> attempts = item.Attempts.Count > 0 ? item.Attempts
            : !string.IsNullOrEmpty(r.ProviderId) ? [new RequestAttempt(r.ProviderId, null, r.AccountId, r.HttpStatus, null, 0, r.TotalMs, null)] : [];
        if (attempts.Count == 0) return null;
        var hops = new List<Node?>();
        for (var i = 0; i < attempts.Count; i++)
        {
            var a = attempts[i];
            var prev = i > 0 ? attempts[i - 1] : null;
            var (provider, account) = Actions.NameOf(a.ProviderId ?? r.ProviderId, a.AccountId);
            var providerChanged = prev is null || (prev.ProviderId ?? r.ProviderId) != (a.ProviderId ?? r.ProviderId);
            var text = providerChanged || account is null ? string.Join(" · ", new[] { provider, account }.Where(x => !string.IsNullOrEmpty(x))) : account;
            var bad = TopologyBuilder.AttemptFailed(a) && (i < attempts.Count - 1 || !pending);
            var running = pending && (a.Status ?? 0) == 0 && a.EndMs is null;
            if (prev is not null) hops.Add(TraceUi.Text((TopologyBuilder.SwitchReason(prev.Retry, TraceTexts.FromLoc) ?? "") + " →", 11, p.Orange, cls: "shrink-0"));
            hops.Add(new Div
            {
                Class = "flex min-w-0 max-w-full flex-row items-center gap-1 rounded-[7px] border px-1.5 leading-[16px]",
                Style = $"border-color:{TracePalette.Css(bad ? p.Red : running ? p.Accent : p.Separator)}",
                Children =
                [
                    running ? TraceUi.LivePulse() : TraceUi.Dot(bad ? p.Red : p.Green, 6),
                    Ui.Text(text, 11.5),
                    bad ? TraceUi.Text(a.Status is { } s and not 0 ? s.ToString(CultureInfo.InvariantCulture) : Loc.T("traces.cause.failed"), 11.5, p.Red, Weight.SemiBold, "shrink-0") : null,
                ],
            });
        }
        return Line(Loc.T("traces.activity.route"), Ui.Wrap(6, 4, [.. hops]));
    }

    private Div? Output(ActivityItem item, bool pending)
    {
        var p = TracePalette.Current;
        var parts = new List<Node?>();
        if (item.ThinkMs is > 0 || item.ThinkChars is > 0)
            parts.Add(ChipLine("think", Loc.T("traces.output.think"), item.ThinkChars is > 0
                ? Loc.T("traces.output.thinkLine", ("time", TraceFormat.Ms(item.ThinkMs ?? 0)), ("chars", TraceFormat.Tokens(item.ThinkChars, true))) : TraceFormat.Ms(item.ThinkMs ?? 0), p));
        if (!string.IsNullOrEmpty(item.Reply) || item.TextChars is > 0 || item.TextMs is > 0)
        {
            parts.Add(ChipLine("text", Loc.T("traces.output.text"),
                item.TextChars is > 0 ? Loc.T("traces.cause.chars", ("count", TraceFormat.Tokens(item.TextChars, true))) : item.TextMs is > 0 ? TraceFormat.Ms(item.TextMs) : null, p));
            if (!string.IsNullOrEmpty(item.Reply)) parts.Add(new Div { Class = "line-clamp-4 min-w-0 text-[12px] break-words", Children = [item.Reply] });
        }
        for (var k = 0; k < item.Tools.Count; k++) parts.Add(ToolCall(item, k, p));
        if (parts.Count == 0 && pending && TraceAnalysis.LivePhaseOf(item.Request) != LivePhase.Arriving) parts.Add(Ui.Text(Loc.T("traces.output.waiting"), 11.5, Ink.Secondary));
        return parts.Count == 0 ? null : Line(Loc.T("traces.activity.output"), Ui.Stack(6, [.. parts]));
    }

    private static Div Foot(ActivityItem item, TracePalette p)
    {
        var r = item.Request;
        string?[] parts =
        [
            item.FinishReason is { } finish ? Loc.T("traces.finish." + finish) : null,
            Loc.T("traces.activity.tokens", ("input", TraceFormat.Tokens(r.TotalInputTokens, true)), ("output", TraceFormat.Tokens(r.TotalOutputTokens, true))),
        ];
        return new Div
        {
            Class = "flex min-w-0 flex-col gap-0.5 border-t pt-1.5",
            Style = $"border-color:{TracePalette.Css(p.Separator)}",
            Children =
            [
                Ui.Text(string.Join(" · ", parts.Where(x => !string.IsNullOrEmpty(x))), 11, Ink.Secondary),
                r.Status != "success" && !string.IsNullOrEmpty(item.ErrorMessage)
                    ? new Div { Class = "line-clamp-2 min-w-0 text-[11px] break-words", Style = $"color:{TracePalette.Css(p.Red)}", Children = [item.ErrorMessage] } : null,
            ],
        };
    }

    /// <summary>A tool call: chip, name and its headline argument; click to fold the arguments (key / value pairs, or the raw text) away.</summary>
    private Node ToolCall(ActivityItem item, int index, TracePalette p)
    {
        var call = item.Tools[index];
        var chip = Chip("tool", Loc.T("traces.output.tool"), p);
        var name = Ui.Text(call.Name, 12, weight: Weight.SemiBold, cls: "shrink-0 max-w-[60%]");
        if (ActivityFeed.Arguments(call.Arguments) is not { } args)
            // a live item's arguments arrive with its stored row: say nothing about them yet
            return new Div { Class = "flex min-w-0 flex-row items-center gap-1.5", Children = [chip, name, item.Live ? null : Ui.Text(Loc.T("traces.output.noArgs"), 11, Ink.Secondary)] };
        var open = !_closed.Contains(index);
        var head = new Button
        {
            Class = "flex w-full min-w-0 cursor-pointer flex-row items-center gap-1.5 rounded-[8px] border-0 bg-transparent px-1.5 py-1 text-left text-foreground outline-none focus-visible:ring-2 focus-visible:ring-focus-ring",
            AriaLabel = call.Name,
            OnClick = _ =>
            {
                if (!_closed.Remove(index)) _closed.Add(index);
                Refresh();
            },
            Children = [chip, name, Ui.Text(ActivityFeed.Headline(call.Arguments) ?? "", 11, Ink.Secondary, mono: true, cls: "flex-1"), Ui.Text(open ? "▾" : "▸", 12, Ink.Secondary, cls: "shrink-0")],
        };
        head.Attributes["type"] = "button";
        head.Attributes["aria-expanded"] = open ? "true" : "false";
        return new Div
        {
            Class = "min-w-0 rounded-[8px] bg-surface-muted",
            Children =
            [
                head,
                !open ? null : new Div
                {
                    Class = "mx-1.5 mb-1.5 min-w-0 rounded-[6px] px-2 py-1.5 font-mono text-[11px] leading-[15px]",
                    Style = $"background:{TracePalette.Css(p.SurfaceSolid)}",
                    Children =
                    [
                        args switch
                        {
                            ToolArguments.Pairs { Items: var pairs } => PairsGrid(pairs),
                            ToolArguments.Raw { Text: var raw } => new Div { Class = "line-clamp-[10] min-w-0 whitespace-pre-wrap break-words", Children = [raw] },
                        },
                    ],
                },
            ],
        };
    }

    private static Div PairsGrid(IReadOnlyList<(string Key, string Value)> pairs)
    {
        var grid = new Div { Class = "grid min-w-0 grid-cols-[auto_minmax(0,1fr)] gap-x-2.5 gap-y-0.5" };
        foreach (var (key, value) in pairs)
        {
            grid.Children.Add(new Div { Key = "k:" + key, Class = "whitespace-nowrap text-secondary", Children = [key] });
            grid.Children.Add(new Div { Key = "v:" + key, Class = "line-clamp-[10] min-w-0 whitespace-pre-wrap break-words", Children = [value] });
        }
        return grid;
    }

    private static Div Line(string label, Node content) => new()
    {
        Class = "flex min-w-0 flex-row items-start gap-2",
        Children = [new Div { Class = "mt-0.5 w-[30px] shrink-0 whitespace-nowrap text-[11px] text-secondary", Children = [label] }, new Div { Class = "min-w-0 flex-1", Children = [content] }],
    };

    private static Node ChipLine(string tone, string chip, string? detail, TracePalette p)
        => Ui.Row(6, Chip(tone, chip, p), string.IsNullOrEmpty(detail) ? null : Ui.Text(detail, 11.5, Ink.Secondary));

    /// <summary>A colored chip (activity.tsx <c>Chip</c>): user cyan, tool result green outline, thinking accent-2, text accent, tool green.</summary>
    private static Span Chip(string tone, string text, TracePalette p)
    {
        var (background, ink, edge) = tone switch
        {
            "user" => (TracePalette.Cyan, TracePalette.Ink, (Color?)null),
            "result" => (Color.Transparent, p.Green, p.Green),
            "think" => (p.Accent2, Color.White, null),
            "text" => (p.Accent, Color.White, null),
            _ => (p.Green, TracePalette.Ink, null),
        };
        return new Span
        {
            Class = "inline-flex h-[18px] shrink-0 items-center self-start rounded-[5px] px-1.5 text-[11px] font-semibold whitespace-nowrap",
            Style = $"background:{TracePalette.Css(background)};color:{TracePalette.Css(ink)}" + (edge is { } line ? $";box-shadow:inset 0 0 0 1px {TracePalette.Css(line)}" : ""),
            Children = [text],
        };
    }
}
