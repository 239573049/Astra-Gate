using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.SmartRouting;

namespace Astra.Desktop.Components.SmartRouting;

/// <summary>
/// "Try it" (web <c>Tester</c>): judges a sample text with the settings as they are on screen (unsaved) and shows what the judge would choose, how confident it
/// was, and whether a real request would have waited that long.
/// </summary>
internal sealed partial class RoutingTesterView : View
{
    public SmartRoutingTester Tester { get; set; } = null!;

    protected override void Attached() => Watch(Tester);

    protected override Node Render() => Ui.Pad(Ui.Stack(8,
        Ui.Text(Loc.T("smartRouting.test.title")),
        Ui.Note(Loc.T("smartRouting.test.hint"), size: 11),
        Ui.Area(Tester.Text, v => Tester.Text = v, 3, Loc.T("smartRouting.test.title"), Loc.T("smartRouting.test.placeholder")),
        new Div
        {
            Class = "flex justify-end",
            Children = [Ui.Button(Loc.T("smartRouting.test.run"), () => _ = Tester.RunAsync(), loading: Tester.IsRunning, enabled: Tester.CanRun)],
        },
        Outcome()));

    private Node? Outcome()
    {
        if (Tester.Errors.Count > 0) return Ui.Alert(AlertTone.Danger, Loc.T("smartRouting.problems"), content: Ui.Bullets(Tester.Errors, 11));
        return Tester.Result is { } r ? r.Ok ? Success(r) : Failure(r) : null;
    }

    private Node Success(SmartRoutingTestDto r)
    {
        var confident = r.Confident == true;
        var percent = (int)Math.Floor((r.Confidence ?? 0) * 100 + 0.5);
        var slow = Loc.T("smartRouting.test.slow", ("ms", r.LatencyMs), ("limit", r.LimitMs)) + (r.NewConnection ? " " + Loc.T("smartRouting.test.connecting") : "");
        return Ui.Alert(confident && !Tester.IsSlow ? AlertTone.Success : AlertTone.Warning, Loc.T("smartRouting.test.result", ("grade", r.GradeName ?? r.Grade ?? "")), content: Ui.Stack(2,
            RoutingUi.Paragraph(string.IsNullOrEmpty(r.Model) ? Loc.T("smartRouting.test.noModel") : Loc.T("smartRouting.test.model", ("model", r.Model))),
            RoutingUi.Paragraph($"{Loc.T("smartRouting.test.confidence", ("percent", percent))} · {Loc.T(confident ? "smartRouting.test.confident" : "smartRouting.test.notConfident")}"),
            Tester.IsSlow ? RoutingUi.Paragraph(slow, Ink.Warning) : null,
            RoutingUi.Paragraph(Loc.T("smartRouting.test.meta", ("ms", r.LatencyMs), ("input", r.InputTokens), ("output", r.OutputTokens), ("model", r.JudgeModel ?? "")), Ink.Muted)));
    }

    private static Node Failure(SmartRoutingTestDto r) => Ui.Alert(AlertTone.Danger, Loc.T("smartRouting.test.failed", ("reason", RoutingTexts.ReasonText(r.Failure))), content: Ui.Stack(4,
        string.IsNullOrEmpty(r.Message) ? null : RoutingUi.Paragraph(r.Message),
        r.Failure == "timeout" && r.NewConnection ? RoutingUi.Paragraph(Loc.T("smartRouting.test.connecting")) : null));
}
