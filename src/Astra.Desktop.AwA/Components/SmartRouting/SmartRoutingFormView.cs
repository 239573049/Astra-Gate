using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.SmartRouting;
using AwAUI.UI;

namespace Astra.Desktop.Components.SmartRouting;

/// <summary>
/// The Smart routing settings (web <c>SmartRoutingSettings</c>): a small judge model reads a request and it is sent to the model of the grade that fits. Three
/// steps — the judge, the grades and their models, the rules — under a status group with the switch, which is refused until the numbers are complete and saves the
/// page's unsaved changes along with itself. Save / Discard stay on screen while there is something to save.
/// </summary>
public sealed partial class SmartRoutingFormView : View
{
    private readonly Ref<Element> _judge = new(), _grades = new(), _rules = new(), _problems = new();
    private bool _instructionsOpen, _advancedOpen;

    /// <summary>The form being edited.</summary>
    public SmartRoutingFormModel Form { get; set; } = null!;

    /// <summary>The queries of the page (what the grades can use).</summary>
    public SmartRoutingApi Api { get; set; } = null!;

    /// <summary>The clock the "recent decisions" times are read against.</summary>
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    private SmartRoutingDraft Draft => Form.Draft;

    /// <inheritdoc />
    protected override void Attached()
    {
        void Changed(DraftArea area) => Refresh();
        Form.Changed += Changed;
        OnDetach(() => Form.Changed -= Changed);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        // The Save button is at the bottom of a long page and the reasons for a refusal are at its top.
        UseEffect(() =>
        {
            if (Form.Problems.Count > 0) Root?.RequestAfterLayout(() => RoutingUi.Reveal(_problems.Current));
            return null;
        }, Form.Problems);
        return new Div
        {
            Class = "mx-auto w-full max-w-[760px]",
            Children =
            [
                Steps(),
                Status(),
                new Div { Ref = _judge, Children = [Judge()] },
                new Div { Ref = _grades, Children = [Grades()] },
                new Div { Ref = _rules, Children = [Rules()] },
                Form.IsDirty ? SaveBar() : null,
            ],
        };
    }

    private void Edit(Action<SmartRoutingDraft> change) => Form.Edit(DraftArea.None, change);

    // ---- the three steps and the save bar

    // The first step still missing something is the current one; all three done completes the flow. A step jumps to its group.
    private Node Steps()
    {
        var current = !(Form.Saved.Judge.HasApiKey || Draft.ApiKey.Length > 0) ? 0 : Draft.Grades.Any(g => g.Model.Length == 0) ? 1 : Form.IsComplete ? 3 : 2;
        (string Title, Ref<Element> Group)[] steps = [(Loc.T("smartRouting.judge.title"), _judge), (Loc.T("smartRouting.grades.title"), _grades), (Loc.T("smartRouting.rules.title"), _rules)];
        return new Div
        {
            Class = "mx-1 mb-5 flex flex-row",
            Role = Role.List,
            AriaLabel = Loc.T("nav.smartRouting"),
            Children =
            [
                .. steps.Select((step, i) => new Div
                {
                    Key = i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Role = Role.ListItem,
                    Class = i < steps.Length - 1 ? "min-w-0 flex-1" : "shrink-0",
                    Children =
                    [
                        Ui.Pressable(Ui.Stack(12,
                            new Div
                            {
                                Class = "flex flex-row items-center gap-2 pr-2",
                                Children =
                                [
                                    new Div
                                    {
                                        Class = Ui.Join("flex size-7 shrink-0 items-center justify-center rounded-full border text-[12px] font-semibold",
                                            i < current ? "border-accent bg-accent text-accent-foreground" : i == current ? "border-accent bg-surface text-foreground ring-2 ring-accent-subtle" : "border-border bg-surface text-muted"),
                                        Children = [i < current ? Ui.Icon(LucideIconKind.Check) : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)],
                                    },
                                    i == steps.Length - 1 ? null : new Div { Class = Ui.Join("h-0.5 flex-1 rounded-full", i < current ? "bg-accent" : "bg-border") },
                                ],
                            },
                            Ui.Text(step.Title, 13, i < current ? Ink.Secondary : i == current ? Ink.Foreground : Ink.Muted, Weight.Medium)), () => RoutingUi.Reveal(step.Group.Current), "rounded-control", step.Title),
                    ],
                }),
            ],
        };
    }

    private Node SaveBar() => new Div
    {
        Class = Ui.Join(Ui.CardClass, "sticky bottom-3 z-10 flex flex-row items-center gap-3 px-3 py-2"),
        Children =
        [
            Ui.Grow(Form.IsComplete ? new Fragment() : Ui.Note(Loc.T("smartRouting.numberMissing"), Ink.Warning)),
            Ui.Button(Loc.T("smartRouting.discard"), Form.Discard, ButtonVariant.Ghost, size: ControlSize.Medium),
            Ui.Button(Loc.T("common.save"), () => _ = Form.SaveAsync(), ButtonVariant.Primary, loading: Form.IsSaving, enabled: Form.IsComplete, size: ControlSize.Medium),
        ],
    };

    // ---- status and the switch

    private Node Status()
    {
        var saved = Form.Saved;
        var state = RoutingStatus.StateOf(saved);
        var rows = new List<Node?>
        {
            // The switch shows what is saved: it moves when the save succeeded.
            new SettingsRow
            {
                Label = Loc.T("smartRouting.enable"),
                DetailNode = Ui.Row(6, Ui.Dot(RoutingUi.Of(state.Tone)), RoutingUi.Hint(state.Text)),
                Trailing = [Ui.Toggle(saved.Enabled, on => _ = Form.SaveAsync(on), Loc.T("smartRouting.enable"), !Form.IsSaving && Form.IsComplete)],
            },
        };
        if (saved.Enabled)
        {
            rows.Add(RoutingUi.HintRow(Loc.T("smartRouting.use"), Loc.T("smartRouting.useHint"),
                Ui.Selectable(saved.VirtualModel, 12, mono: true),
                Ui.CopyButton(saved.VirtualModel, tip: Loc.T("common.copy"), copied: ok => { if (ok) Form.Feedback.Success(Loc.T("common.copied")); })));
            rows.AddRange(Recent());
        }
        if (Form.Problems.Count > 0)
            rows.Add(new Div { Ref = _problems, Children = [RoutingUi.Inset(Ui.Alert(AlertTone.Danger, Loc.T("smartRouting.problems"), content: Ui.Bullets(Form.Problems, 11)))] });
        return RowBuilder.Group(Loc.T("smartRouting.status"), Loc.T("smartRouting.statusFooter"), [.. rows]);
    }

    // What the last decisions came to. A fallback never fails a request, so without this nobody sees it.
    private IEnumerable<Node?> Recent()
    {
        var recent = RoutingStatus.RecentOf(Form.Saved, Now());
        yield return RoutingUi.HintRow(Loc.T("smartRouting.recent"), recent.Detail);
        if (recent.Failing is { } failing)
            yield return RoutingUi.Inset(Ui.Alert(AlertTone.Warning, failing.Title, content: Ui.Stack(4,
                RoutingUi.Paragraph(failing.Hint), failing.Last is { } last ? RoutingUi.Paragraph(last, Ink.Muted) : null)));
        if (recent.Unreachable.Count > 0)
            yield return RoutingUi.Inset(Ui.Alert(AlertTone.Warning, Loc.T("smartRouting.unreachable.title"), content: Ui.Stack(6,
            [
                .. recent.Unreachable.Select(u => (Node?)new Div
                {
                    Class = "flex flex-row",
                    Children =
                    [
                        new Div { Class = "w-4 shrink-0", Children = [RoutingUi.Paragraph("•")] },
                        Ui.Grow(Ui.Stack(0, RoutingUi.Paragraph(u.Line), u.Fix is { } fix ? RoutingUi.Paragraph(fix, Ink.Muted) : null)),
                    ],
                }),
                recent.ShowUnreachableHint ? RoutingUi.Paragraph(Loc.T("smartRouting.unreachable.hint")) : null,
            ])));
    }

    // ---- 1 the judge

    private Node Judge()
    {
        var saved = Form.Saved;
        var preset = JudgePresets.PresetOf(Draft.Protocol, Draft.BaseUrl);
        // The key is dropped when the address changes to another host (the server does the same), unless a new one is typed.
        var dropped = saved.Judge.HasApiKey && Draft.ApiKey.Length == 0
            && JudgePresets.OriginOf(Draft.BaseUrl, Draft.Protocol, saved.Protocols) != JudgePresets.OriginOf(saved.Judge.BaseUrl ?? "", saved.Judge.Protocol, saved.Protocols);
        var keyHint = dropped ? Loc.T("smartRouting.judge.keyReplace")
            : saved.Judge.HasApiKey ? Loc.T("smartRouting.judge.keySaved", ("mask", saved.Judge.ApiKeyMasked ?? "")) : Loc.T("smartRouting.judge.keyMissing");
        var defaultModel = saved.Protocols.FirstOrDefault(p => p.Id == Draft.Protocol)?.DefaultModel is { Length: > 0 } m ? m : "model";
        return RowBuilder.Group(Loc.T("smartRouting.judge.title"), Loc.T("smartRouting.judge.footer"),
            RoutingUi.HintRow(Loc.T("smartRouting.judge.protocol"), Loc.T($"smartRouting.judge.protocol.{Draft.Protocol}.hint"), Ui.Segmented(
                [(RoutingNames.Typesafe, Loc.T("smartRouting.judge.protocol.typesafe")), (RoutingNames.OpenAi, Loc.T("smartRouting.judge.protocol.openai"))], Draft.Protocol,
                p => { if (p != Draft.Protocol) Form.Edit(DraftArea.Judge, d => d.ChangeProtocol(p, Form.Saved.Protocols)); }, Loc.T("smartRouting.judge.protocol"))),
            Draft.Protocol == RoutingNames.OpenAi ? RoutingUi.Inset(Ui.Alert(AlertTone.Warning, Loc.T("smartRouting.judge.openaiDraft"))) : null,
            RoutingUi.HintRow(Loc.T("smartRouting.judge.service"), null, RoutingUi.Picker(Loc.T("smartRouting.judge.service"),
                [.. JudgePresets.For(Draft.Protocol).Select(p => new Option(p.Id, Loc.T($"smartRouting.preset.{p.Id}"))), new Option(JudgePresets.Custom, Loc.T("smartRouting.preset.custom"))],
                preset, id => Edit(d => d.ChoosePreset(id)), width: 208)),
            preset == JudgePresets.Custom
                ? RoutingUi.HintRow(Loc.T("smartRouting.judge.baseUrl"), Loc.T("smartRouting.judge.baseUrlHint"),
                    PricingUi.TextBox(Draft.BaseUrl, v => Edit(d => d.BaseUrl = v), 288, true, Loc.T("smartRouting.judge.baseUrl"), "https://…"))
                : null,
            RoutingUi.HintRow(Loc.T("smartRouting.judge.apiKey"), keyHint, new TextInput
            {
                Value = Draft.ApiKey, Changed = v => Edit(d => d.ApiKey = v), Width = 288, Name = Loc.T("smartRouting.judge.apiKey"), Mono = true, Masked = true, Size = ControlSize.Medium,
                Placeholder = saved.Judge.HasApiKey && !dropped ? "••••••••" : "sk-…",
            }),
            dropped ? RoutingUi.Inset(Ui.Alert(AlertTone.Warning, Loc.T("smartRouting.judge.keyDropped"))) : null,
            RoutingUi.HintRow(Loc.T("smartRouting.judge.model"), Loc.T("smartRouting.judge.modelHint"),
                PricingUi.TextBox(Draft.Model, v => Edit(d => d.Model = v), 288, true, Loc.T("smartRouting.judge.model"), defaultModel)),
            RoutingUi.HintRow(Loc.T("smartRouting.judge.timeout"), Loc.T("smartRouting.judge.timeoutHint"),
                RoutingUi.Integer(Loc.T("smartRouting.judge.timeout"), Draft.TimeoutMs, v => Edit(d => d.TimeoutMs = v), 100, 200)),
            // What the judge reads, and with which instructions.
            RoutingUi.Inset(Ui.Stack(8,
                Ui.Alert(AlertTone.Info, Loc.T("smartRouting.privacy.title"),
                    content: RoutingUi.Paragraph(Loc.T("smartRouting.privacy.body", ("turns", Draft.ContextTurns ?? 0), ("chars", Draft.MaxChars ?? 0)))),
                Draft.Protocol == RoutingNames.Typesafe ? Ui.Alert(AlertTone.Warning, Loc.T("smartRouting.judge.nonEnglish")) : null,
                RoutingUi.Disclosure(Loc.T("smartRouting.judge.instructions"), _instructionsOpen, open => { _instructionsOpen = open; Refresh(); }, Ui.Stack(8,
                    Ui.Note(Loc.T("smartRouting.judge.instructionsHint"), size: 11),
                    Ui.Area(Draft.Instructions, v => Edit(d => d.Instructions = v), 4, Loc.T("smartRouting.judge.instructions"), saved.DefaultInstructions))))),
            new RoutingTesterView { Tester = Form.Tester });
    }

    // ---- 2 the grades and their models

    private Node Grades()
    {
        var served = Use(Api.Models).Data;
        var choices = RoutingModels.Choices(served ?? [], Use(Api.Groups).Data);
        return RowBuilder.Group(Loc.T("smartRouting.grades.title"), Loc.T("smartRouting.grades.footer"),
        [
            .. Draft.Grades.Select((g, i) => (Node?)Grade(i, g, choices)),
            served is { Count: 0 } ? Ui.Pad(Ui.Note(Loc.T("smartRouting.grade.noModels"), Ink.Warning), 16, 8) : null,
            RowBuilder.ButtonBar(Ui.Button(Loc.T("smartRouting.grade.add"), () => Form.Edit(DraftArea.Grades, d => d.AddGrade()), icon: LucideIconKind.Plus,
                enabled: Draft.Grades.Count < SmartRoutingDraft.MaxGrades)),
        ]);
    }

    private Div Grade(int i, GradeDraft g, IReadOnlyList<ModelChoice> choices)
    {
        var count = Draft.Grades.Count;
        Node Action(LucideIconKind icon, string key, Action<SmartRoutingDraft> change, bool enabled)
            => Ui.IconButton(icon, Loc.T("smartRouting.grade." + key), () => Form.Edit(DraftArea.Grades, change), enabled, size: ControlSize.Medium);
        return new Div
        {
            Key = g.Id,
            Class = "flex flex-col gap-2 px-4 py-3",
            Children =
            [
                Ui.Row(8,
                    Ui.Text((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 11, Ink.Muted, mono: true, cls: "w-4 shrink-0 text-center"),
                    Ui.Grow(PricingUi.TextBox(g.Name, v => Edit(d => d.Grades[i].Name = v), name: Loc.T("smartRouting.grade.name"), placeholder: g.Id)),
                    Draft.FallbackGrade == g.Id ? Ui.Badge(Loc.T("smartRouting.grade.fallbackBadge"), Tone.Accent) : null,
                    Action(LucideIconKind.ArrowUp, "up", d => d.MoveGrade(i, -1), i > 0),
                    Action(LucideIconKind.ArrowDown, "down", d => d.MoveGrade(i, 1), i < count - 1),
                    Action(LucideIconKind.Trash2, "remove", d => d.RemoveGrade(i), count > SmartRoutingDraft.MinGrades)),
                Ui.Area(g.Description, v => Edit(d => d.Grades[i].Description = v), 2, Loc.T("smartRouting.grade.description"), Loc.T("smartRouting.grade.descriptionPlaceholder")),
                RoutingUi.Picker(Loc.T("smartRouting.grade.model"), [.. RoutingModels.OptionsFor(choices, g).Select(c => new Option(c.Value, c.Label, c.Detail))],
                    g.Model.Length > 0 ? JudgePresets.ChoiceOf(g.ProviderId, g.Model) : null, v => Edit(d => d.ChooseModel(i, v)), Loc.T("smartRouting.grade.pickModel")),
            ],
        };
    }

    // ---- 3 the rules

    private Node Rules()
    {
        SettingsRow Rule(string key, Node editor) => RoutingUi.HintRow(Loc.T("smartRouting.rules." + key), Loc.T($"smartRouting.rules.{key}Hint"), editor);
        Node Whole(string key, int? value, Action<SmartRoutingDraft, int?> set, int step, int floor)
            => RoutingUi.Integer(Loc.T("smartRouting.rules." + key), value, v => Edit(d => set(d, v)), step, floor);
        return RowBuilder.Group(Loc.T("smartRouting.rules.title"), Loc.T("smartRouting.rules.footer"),
            RoutingUi.HintRow(Loc.T("smartRouting.rules.mode"), Loc.T($"smartRouting.rules.mode.{Draft.Mode}.hint"), Ui.Segmented(
                [(RoutingNames.Session, Loc.T("smartRouting.rules.mode.session")), (RoutingNames.Turn, Loc.T("smartRouting.rules.mode.turn"))], Draft.Mode,
                m => Edit(d => d.Mode = m), Loc.T("smartRouting.rules.mode"))),
            Draft.Mode == RoutingNames.Session ? Rule("ttl", Whole("ttl", Draft.SessionTtlMinutes, (d, v) => d.SessionTtlMinutes = v, 1, 1)) : null,
            Rule("fallback", RoutingUi.Picker(Loc.T("smartRouting.rules.fallback"), [.. Draft.Grades.Select(g => new Option(g.Id, g.DisplayName))], Draft.FallbackGrade,
                id => Form.Edit(DraftArea.Grades, d => d.FallbackGrade = id), width: 176)),
            Rule("minConfidence", RoutingUi.Number(Loc.T("smartRouting.rules.minConfidence"), RoutingUi.Exact(Draft.MinConfidence), v => Edit(d => d.MinConfidence = (double?)v), 0.05m, 0)),
            Rule("contextTurns", Whole("contextTurns", Draft.ContextTurns, (d, v) => d.ContextTurns = v, 1, 0)),
            Rule("maxChars", Whole("maxChars", Draft.MaxChars, (d, v) => d.MaxChars = v, 500, 500)),
            RoutingUi.Inset(RoutingUi.Disclosure(Loc.T("smartRouting.rules.advanced"), _advancedOpen, open => { _advancedOpen = open; Refresh(); },
                Rule("virtualModel", PricingUi.TextBox(Draft.VirtualModel, v => Edit(d => d.VirtualModel = v), 224, true, Loc.T("smartRouting.rules.virtualModel"))))));
    }
}
