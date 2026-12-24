using Astra.Desktop.Core.Currency;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;

namespace Astra.Desktop.Components.Overview;

/// <summary>
/// A · the thermal receipt (web <c>ReceiptBill</c> in <c>components/bill/BillArt.tsx</c>): 372 px of paper with torn edges, monospace text, the providers
/// and their models, the totals and a barcode of the bill number. It is what "save" and "copy" render, so it holds nothing but the picture (the teeth stay
/// transparent in the PNG).
/// </summary>
public sealed partial class ReceiptBillView : Component
{
    /// <summary>The shaped bill.</summary>
    public BillView? View { get; set; }

    /// <inheritdoc />
    protected override string? GlobalStyleSheet => BillStyleSheet.Receipt;

    /// <inheritdoc />
    protected override Node Build()
    {
        if (View is not { } v) return new Fragment();
        return new Div
        {
            Class = "bill-rc",
            Children =
            [
                BillShapes.Zigzag(up: true),
                new Div
                {
                    Class = "paper",
                    Children =
                    [
                        Box("head", new Div { Class = "logo", Role = Role.Image, AriaLabel = "Astra Gate", Children = [new Image { Source = AppAssets.Logo, Style = "display:block;width:100%;height:100%;object-fit:cover" }] },
                            Line("brand", "ASTRA GATE"), Line("sub", Loc.T("bill.subtitle"))),
                        Dash(),
                        Box(null, Pair("bill.field.date", $"{v.Date} {v.Weekday}"), Pair("bill.field.window", v.Window), Pair("bill.field.number", v.Number),
                            Pair("bill.field.currency", DisplayMoney.Current.Code)),
                        Dash(),
                        v.Providers.Count == 0 ? Line("none", Loc.T("bill.empty")) : null,
                        .. v.Providers.Select(Provider),
                        Box("dbl"),
                        Box(null, Pair("bill.field.requests", Loc.T("bill.count", ("count", v.Requests))), Pair("bill.field.successRate", v.SuccessRate),
                            Pair("bill.field.input", v.InputTokens), Pair("bill.field.output", v.OutputTokens)),
                        Dash(),
                        Box("total", Line("total-k", Loc.T("bill.total")), Line("total-v", v.Total)),
                        Line("note", Loc.T("bill.estimate")),
                        BillShapes.Barcode(),
                        Line("code", v.Number.Replace("-", " ", StringComparison.Ordinal)),
                        Line("thanks", Loc.T("bill.thanks")),
                        Line("note site", "astra-gate.si"),
                    ],
                },
                BillShapes.Zigzag(up: false),
            ],
        };
    }

    private static Node Provider(BillProviderBlock p)
    {
        var block = Box("prov",
        [
            Box("prov-h", Line("m-n", "■ " + p.Upper), Line("prov-n", Loc.T("bill.count", ("count", p.Requests)))),
            .. p.Models.Select(m =>
            {
                var line = Box("m", Box("m-l", Line("m-n", m.Name), Line("m-c", m.Cost)),
                    Line("m-s", Loc.T("bill.modelLine", ("requests", m.Requests), ("input", m.Input), ("output", m.Output))));
                line.Key = m.Name;
                return line;
            }),
            Box("sum", Line(null, Loc.T("bill.subtotal")), BillShapes.Rule(BillShapes.Filler, 1.5f, 1.5f, 1.5f, "fill"), Line(null, p.Cost)),
        ]);
        block.Key = p.Id;
        return block;
    }

    private static Node Dash() => BillShapes.Rule(BillShapes.ReceiptInk, 1.5f, 3, 3);

    private static Node Pair(string key, string value) => Box("kv", Line("kv-k", Loc.T(key)), Line(null, value));

    internal static Node Box(string? cls, params Node?[] children) => new Div { Class = cls, Children = [.. children] };

    internal static Node Line(string? cls, string text) => new Div { Class = cls, Children = [text] };
}
