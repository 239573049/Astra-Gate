using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using static Astra.Desktop.Components.Overview.ReceiptBillView;

namespace Astra.Desktop.Components.Overview;

/// <summary>
/// E · the comic page (web <c>MangaBill</c> in <c>components/bill/BillArt.tsx</c>): the Astra line-art face with a speech bubble, a black title strip, one
/// inked panel per provider, the total on a screen tone with a red "settled" seal. The outermost box is the 628 px frame (the 620 px page plus its 8 px
/// hard shadow), which is what "save" and "copy" render.
/// </summary>
public sealed partial class MangaBillView : Component
{
    /// <summary>The shaped bill.</summary>
    public BillView? View { get; set; }

    /// <inheritdoc />
    protected override string? GlobalStyleSheet => BillStyleSheet.Manga;

    /// <inheritdoc />
    protected override Node Build()
    {
        if (View is not { } v) return new Fragment();
        return Box("bill-mg-frame", Box("bill-mg",
            Box("top",
                new Div { Class = "face", Role = Role.Image, AriaLabel = "Astra Gate", Children = [new Image { Source = AppAssets.Logo, Style = "display:block;width:100%;height:100%;object-fit:cover" }] },
                Box("say",
                    Kicker(Loc.T("bill.manga.kicker"), "No." + v.Date.Replace("-", "", StringComparison.Ordinal)),
                    Bubble(v),
                    Kicker($"{v.DateShort} {v.Weekday}", Loc.T("bill.manga.until", ("time", v.Until))))),
            Box("strip", Line("strip-t", Loc.T("bill.title")), Line("strip-f", Loc.T("bill.manga.strip", ("requests", v.Requests), ("tokens", v.TokensCompact)))),
            v.Providers.Count == 0 ? Line("none", Loc.T("bill.empty")) : Box("grid2", [.. v.Providers.Select(Panel)]),
            Box("tot",
                BillShapes.Halftone(),
                Box("tot-in", Line("tot-k", Loc.T("bill.total")), Line("tot-v", v.Total), Line("tot-s", Loc.T("bill.manga.facts", ("requests", v.Requests), ("rate", v.SuccessRate)))),
                Box("seal", Box("ring"), Line("seal-w", "ASTRA"), Line("seal-w", "GATE"), Line("seal-s", Loc.T("bill.manga.seal")))),
            Box("ft", Line(null, Loc.T("bill.estimate")), Line(null, "astra-gate.si"))));
    }

    private static Node Kicker(string left, string right) => Box("kicker", Line(null, left), Line(null, right));

    /// <summary>"今天一共花掉 $6.36！" over the leader's line, or the empty day's line. The translation is split around its {total} slot so the amount alone is red.</summary>
    private static Node Bubble(BillView v)
    {
        if (v.Top is not { } top) return Box("bubble", BillShapes.Tail(), Line(null, Loc.T("bill.manga.sayEmpty")));
        var parts = Loc.T("bill.manga.say", ("total", "\0")).Split('\0');
        return Box("bubble",
            BillShapes.Tail(),
            new Div { Children = [new Span { Children = [parts[0]] }, new Span { Class = "amount", Children = [v.Total] }, new Span { Children = [parts.Length > 1 ? parts[1] : ""] }] },
            Line(null, Loc.T("bill.manga.top", ("provider", top.Name), ("share", top.Share))));
    }

    private static Node Panel(BillProviderBlock p)
    {
        var panel = Box("panel",
        [
            Box("panel-h", Line("grow", p.Name), Line("panel-c", p.Cost)),
            .. p.Models.Select((m, i) =>
            {
                var row = Box(null,
                    i == 0 ? null : BillShapes.Rule(BillShapes.MangaInk, 2, 6, 4),
                    Box("mr", Box("mr-l", Line("grow", m.Name), Line("fixed-w", m.Cost)),
                        Line("mr-s", Loc.T("bill.modelLine", ("requests", m.Requests), ("input", m.Input), ("output", m.Output)))));
                row.Key = m.Name;
                return row;
            }),
        ]);
        panel.Key = p.Id;
        return panel;
    }
}
