using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using Astra.Desktop.Core.Traces;
using AwAUI;
using AwAUI.UI;

namespace Astra.Desktop.Components.Requests;

/// <summary>One part of a composition bar: its label, its tokens and its color class.</summary>
internal sealed record UsageSegment(string Label, long Count, string Fill);

/// <summary>The cards of the request dialog: token composition and the context window. Bars divide existing totals, never add to them.</summary>
public static class RequestDetailParts
{
    /// <summary>Token composition (web <c>TokenUsageSummary</c>).</summary>
    public static Node Usage(UsageSplit usage)
    {
        if (!usage.Reported)
            return Ui.DetailSection(Loc.T("usage.title"), new Div { Class = "rounded-[10px] bg-surface-muted px-3 py-2", Children = [Ui.Note(Loc.T("usage.missing"), Ink.Secondary)] });
        return Ui.DetailSection(Loc.T("usage.title"), Card(
            new Div
            {
                Class = "grid grid-cols-4 gap-3",
                Children =
                [
                    Counter(Loc.T("usage.inputTotal"), TraceFormat.Tokens(usage.Input)), Counter(Loc.T("usage.outputTotal"), TraceFormat.Tokens(usage.Output)),
                    Counter(Loc.T("usage.hitRate"), TraceFormat.Percent(usage.HitRatio)), Counter(Loc.T("usage.reasoning"), TraceFormat.Tokens(usage.Reasoning)),
                ],
            },
            Composition(Loc.T("usage.inputTotal"),
                new(Loc.T("usage.uncachedInput"), usage.UncachedInput, "bg-accent"), new(Loc.T("usage.cacheRead"), usage.Read, "bg-success"), new(Loc.T("usage.cacheWrite"), usage.Write, "bg-warning")),
            Composition(Loc.T("usage.outputTotal"), new(Loc.T("usage.regularOutput"), usage.RegularOutput, "bg-secondary"), new(Loc.T("usage.reasoning"), usage.Reasoning, "bg-accent")),
            Note(Loc.T("usage.totalsHint"))));
    }

    /// <summary>
    /// The context window (web <c>ContextSection</c>): the bar (cached prompt, fresh prompt, output, free), the output against its limit and the
    /// estimated split of the prompt. Null when the row carries no context data.
    /// </summary>
    public static Node? ContextWindow(ContextUsageDto? c)
    {
        if (c is null) return null;
        var lines = new List<Node?>();
        if (c.Window is { } window && c.Fill is { } fill)
        {
            lines.Add(new Div
            {
                Class = "flex flex-row items-end justify-between",
                Children =
                [
                    Ui.Selectable(ContextPresentation.FillText(fill), 22, RequestCells.InkOf(fill), cls: "font-medium tabular-nums"),
                    Ui.Text($"{TraceFormat.Tokens(c.PromptTokens)} / {TraceFormat.Tokens(window)}", 11, Ink.Secondary, cls: "tabular-nums"),
                ],
            });
            lines.Add(Composition(Loc.T("context.title"), [.. ContextPresentation.WindowSegments(c).Select(s => s.Key switch
            {
                "cached" => new UsageSegment(Loc.T("context.cached"), s.Tokens, "bg-success"),
                "fresh" => new UsageSegment(Loc.T("context.fresh"), s.Tokens, "bg-accent"),
                "output" => new UsageSegment(Loc.T("context.output"), s.Tokens, "bg-secondary"),
                _ => new UsageSegment(Loc.T("context.free"), s.Tokens, "bg-surface-muted"),
            })]));
            if (c.PromptTokens > 0) lines.Add(Note(Loc.T("context.cacheShare", ("percent", TraceFormat.Percent((double)c.CacheReadTokens / c.PromptTokens)))));
        }
        else lines.Add(Note(Loc.T("context.unknown")));
        if (c.MaxOutput is { } max and > 0)
            lines.Add(Note(Loc.T("context.outputLimit", ("output", TraceFormat.Tokens(c.OutputTokens)), ("max", TraceFormat.Tokens(max)),
                ("percent", ContextPresentation.FillText((double)c.OutputTokens / max)))));
        if (c.Parts is { } parts && parts.System + parts.Tools + parts.History + parts.Latest > 0)
        {
            lines.Add(Note(Loc.T("context.partsTitle")));
            lines.Add(Composition(Loc.T("context.partsTitle"),
                new(Loc.T("context.part.system"), parts.System, "bg-accent"), new(Loc.T("context.part.tools"), parts.Tools, "bg-warning"),
                new(Loc.T("context.part.history"), parts.History, "bg-success"), new(Loc.T("context.part.latest"), parts.Latest, "bg-secondary")));
            lines.Add(Note(Loc.T("context.partsHint")));
        }
        return Ui.DetailSection(Loc.T("context.title"), Card([.. lines]));
    }

    private static Node Card(params Node?[] lines) => new Div { Class = "hairline min-w-0 rounded-panel border-[0.5px] border-border bg-surface p-4", Children = [.. lines] };

    private static Node Note(string text) => Ui.Note(text, Ink.Secondary, 11, "mt-2");

    private static Node Counter(string label, string value) => new Div
    {
        Class = "min-w-0",
        Children = [Ui.Text(label, 11, Ink.Secondary), Ui.Selectable(value, 17, cls: "font-medium tabular-nums")],
    };

    private static Node Composition(string label, params UsageSegment[] segments)
    {
        var bar = new Div { Role = Role.Image, AriaLabel = label, Class = "flex h-1.5 flex-row overflow-hidden rounded-full bg-surface-muted" };
        foreach (var s in segments.Where(s => s.Count > 0)) bar.Children.Add(new Div { Key = s.Label, Class = Ui.Join("h-full min-w-0", s.Fill), Style = $"flex:{s.Count} 1 0" });
        return new Div
        {
            Class = "mt-3 min-w-0",
            Children =
            [
                bar,
                new Div
                {
                    Class = "mt-1 flex flex-row flex-wrap gap-x-4 gap-y-1",
                    Children =
                    [
                        .. segments.Select(s => new Div
                        {
                            Key = s.Label,
                            Class = "flex flex-row items-center gap-1.5",
                            Children = [new Div { Class = Ui.Join("size-1.5 shrink-0 rounded-full", s.Fill) }, Ui.Selectable($"{s.Label} {TraceFormat.Tokens(s.Count)}", 11, Ink.Secondary, cls: "tabular-nums")],
                        }),
                    ],
                },
            ],
        };
    }
}

/// <summary>A piece of JSON (or any text) on a card: its language and a copy button over the selectable monospace lines, which scroll past 420 px.</summary>
public sealed partial class CodePanel : Component
{
    // Coloring costs a span per token: a longer text stays plain.
    private const int MaxColored = 100_000;
    private string? _source;
    private bool _dark;
    private IReadOnlyList<TextHighlightSpan> _spans = [];

    /// <summary>The text.</summary>
    public string Code { get; set; } = "";

    /// <inheritdoc />
    protected override Node Build()
    {
        var dark = ArcThemeManager.Appearance == ArcAppearance.Dark;
        if (_source != Code || _dark != dark)
        {
            (_source, _dark) = (Code, dark);
            _spans = Code.Length <= MaxColored && Code.AsSpan().TrimStart() is ['{' or '[', ..] ? Colors(Code, dark) : [];
        }
        return new Div
        {
            Class = "min-w-0 overflow-hidden rounded-panel border border-border bg-surface",
            Children =
            [
                new Div
                {
                    Class = "flex flex-row items-center justify-between border-b border-border bg-surface-muted px-4 py-1.5",
                    Children = [Ui.Text("json", 11, Ink.Secondary, mono: true), Ui.CopyButton(Code, Loc.T("common.copy"))],
                },
                new Div
                {
                    Class = "max-h-[420px] overflow-auto px-4 py-3",
                    Children = [new SelectableTextBlock(Code) { Class = "select-text font-mono text-[12px] leading-[20px] whitespace-pre text-foreground", HighlightSpans = _spans }],
                },
            ],
        };
    }

    // JSON only: property names, strings, numbers and the three words.
    private static List<TextHighlightSpan> Colors(string code, bool dark)
    {
        var name = Color.Parse(dark ? "#7ab7ff" : "#0550ae");
        var text = Color.Parse(dark ? "#7ee2a8" : "#116329");
        var number = Color.Parse(dark ? "#ffb86b" : "#953800");
        var word = Color.Parse(dark ? "#ff9ac1" : "#a6266e");
        var spans = new List<TextHighlightSpan>();
        for (var i = 0; i < code.Length;)
        {
            var start = i;
            var c = code[i];
            if (c == '"')
            {
                for (i++; i < code.Length && code[i] != '"'; i++)
                    if (code[i] == '\\') i++;
                i = Math.Min(i + 1, code.Length);
                var after = i;
                while (after < code.Length && code[after] == ' ') after++;
                spans.Add(new TextHighlightSpan(start, i, Foreground: after < code.Length && code[after] == ':' ? name : text));
            }
            else if (char.IsAsciiDigit(c) || c == '-')
            {
                while (i < code.Length && (char.IsAsciiLetterOrDigit(code[i]) || code[i] is '.' or '-' or '+')) i++;
                spans.Add(new TextHighlightSpan(start, i, Foreground: number));
            }
            else if (char.IsAsciiLetter(c))
            {
                while (i < code.Length && char.IsAsciiLetter(code[i])) i++;
                spans.Add(new TextHighlightSpan(start, i, Foreground: word));
            }
            else i++;
        }
        return spans;
    }
}

/// <summary>One captured body (web <c>RequestBodyPanel</c>): the preview the detail carries, and for a cut one a "load all" that fetches the whole part as plain text.</summary>
public sealed partial class RequestBodyPanel : View
{
    /// <summary>The whole body, fetched on request.</summary>
    public RequestBodyViewModel Body { get; set; } = null!;

    /// <summary>What the detail carried.</summary>
    public string Preview { get; set; } = "";

    /// <summary>The part's full size in bytes.</summary>
    public long? Size { get; set; }

    /// <summary>Where previews are cut.</summary>
    public long? Limit { get; set; }

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        Watch(Body.Query);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        // Cut bodies are plain text: no pretty-printing or coloring, which is what made large bodies cost hundreds of MB.
        if (!RequestPresentation.IsTruncated(Size, Limit)) return new CodePanel { Code = RequestFormat.Pretty(Preview) };
        var q = Body.Query;
        var whole = q.HasData ? q.Data : null;
        var note = Ui.Note(Loc.T("requests.body.truncated", ("shown", RequestFormat.Bytes(Limit!.Value)), ("total", RequestFormat.Bytes(Size!.Value))), Ink.Secondary);
        return Ui.Stack(8,
            Ui.Split(note, whole is null ? Ui.Button(Loc.T("requests.body.loadAll"), Body.LoadAll, loading: q.IsFetching && q.Enabled) : null),
            q.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), q.Error?.Message) : null,
            Plain(whole ?? Preview));
    }

    private static Node Plain(string text) => new Div
    {
        Class = "max-h-[420px] overflow-auto rounded-[10px] bg-surface-muted p-3",
        Children = [new SelectableTextBlock(text) { Class = "select-text font-mono text-[11px] leading-[16.5px] whitespace-pre text-foreground" }],
    };
}
