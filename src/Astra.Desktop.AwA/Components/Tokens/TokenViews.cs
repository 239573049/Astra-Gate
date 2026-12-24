using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Tokens;

namespace Astra.Desktop.Components.Tokens;

/// <summary>Small pieces of the token rows: a budget's bar and the usage table (web <c>LimitBar</c>, <c>StatsTable</c>).</summary>
public static class TokenViews
{
    /// <summary>The dot and badge tone of a pool member's health.</summary>
    public static Tone ToTone(HealthTone tone) => tone switch
    {
        HealthTone.Green => Tone.Green,
        HealthTone.Orange => Tone.Orange,
        HealthTone.Red => Tone.Red,
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };

    /// <summary>One budget: its name, used / limit, the bar and when it starts over.</summary>
    public static Node LimitBar(string key, LimitBarModel bar) => new Div
    {
        Key = key,
        Class = "min-w-0",
        Children =
        [
            new Div { Class = "mb-1 min-w-0", Children = [Ui.Split(Ui.Text(bar.Label, 11.5, Ink.Secondary), Ui.Text(bar.UsedText, 11.5, cls: "tabular-nums"))] },
            new Div
            {
                Class = "h-1.5 overflow-hidden rounded-[3px] bg-surface",
                Role = Role.ProgressBar,
                AriaLabel = bar.Label + " " + bar.UsedText,
                Children =
                [
                    new Div
                    {
                        Class = Ui.Join("h-full rounded-[3px]", bar.Tone switch
                        {
                            LimitTone.Accent => "bg-accent",
                            LimitTone.Warning => "bg-warning",
                            LimitTone.Danger => "bg-danger",
                            _ => throw new ArgumentOutOfRangeException(nameof(bar)),
                        }),
                        Style = FormattableString.Invariant($"width:{bar.Percent}%"),
                    },
                ],
            },
            bar.ResetText is null ? null : Ui.Text(bar.ResetText, 10.5, Ink.Muted, cls: "mt-1"),
        ],
    };

    /// <summary>Today's and lifetime usage side by side: a line per period.</summary>
    public static Node StatsTable(IReadOnlyList<StatsTableRow> rows)
    {
        Node Head(string text, string? tip = null) => new Div { Class = "flex min-w-0 justify-end border-b border-border-subtle px-3 py-1.5", Children = [Ui.Tip(tip, Ui.Text(text, 12, Ink.Muted))] };
        Node Cell(string text, Ink ink = Ink.Foreground, Weight weight = Weight.Normal, string? tip = null, bool first = false)
            => new Div { Class = first ? "px-3 py-1.5" : "flex justify-end px-3 py-1.5", Children = [Ui.Tip(tip, Ui.Text(text, 12, ink, weight, cls: "whitespace-nowrap tabular-nums"))] };
        return new Div
        {
            Class = "min-w-0 overflow-x-auto rounded-[10px] bg-surface",
            Children =
            [
                new Div
                {
                    Class = "grid w-full grid-cols-[repeat(7,auto)]",
                    Children =
                    [
                        Head(""), Head(Loc.T("tokens.cost")), Head(Loc.T("tokens.requests")), Head(Loc.T("tokens.tokens")), Head(Loc.T("tokens.inOut")), Head(Loc.T("tokens.cacheHit")),
                        Head(Loc.T("tokens.tps"), Loc.T("tokens.tpsContext")),
                        .. rows.SelectMany(r => (Node[])
                        [
                            Cell(r.Label, Ink.Secondary, Weight.Medium, first: true), Cell(r.Cost, weight: Weight.SemiBold), Cell(r.Requests), Cell(r.Tokens), Cell(r.InOut, Ink.Secondary),
                            Cell(r.CacheHit, tip: r.CacheHitTip), Cell(r.Tps),
                        ]),
                    ],
                },
            ],
        };
    }
}
