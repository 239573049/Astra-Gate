using Astra.Api.Contracts;
using Astra.Core.Privacy;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Privacy;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Privacy;

/// <summary>
/// A view over the privacy policy. Every change sends the complete new policy (<c>PUT /api/privacy</c>) built from the current one; the controls show
/// what is saved, so a refused change is a toast and nothing moves.
/// </summary>
public abstract partial class PolicyView : View
{
    /// <summary>The queries and writes of the page.</summary>
    public PrivacyApi Api { get; set; } = null!;

    /// <summary>Applies <paramref name="change"/> to a copy of the current policy and saves it; false when nothing was saved.</summary>
    protected async Task<bool> EditAsync(Action<PrivacySettings> change)
        => Api.Policy.Data?.Settings is { } current && await GuardAsync(() => Api.UpdateAsync(PrivacyPolicyLogic.With(current, change)));

    /// <summary><see cref="EditAsync"/> for an event handler.</summary>
    protected void Edit(Action<PrivacySettings> change) => _ = EditAsync(change);

    /// <summary>The action's badge (block red, redact orange, otherwise neutral; web <c>PrivacyActionBadge</c>).</summary>
    internal static Node ActionBadge(string action) => Ui.Badge(PrivacyMeta.ActionLabel(action), PrivacyMeta.ActionTone(action));
}

/// <summary>The guard's policy group (web <c>PrivacyPolicyGroup</c>): the guard, "detect only", response restoring, sample recording and the default action.</summary>
public sealed partial class PrivacyPolicyGroupView : PolicyView
{
    /// <inheritdoc />
    protected override Node Render()
    {
        var policy = Use(Api.Policy);
        if (policy.Data?.Settings is not { } s)
            return RowBuilder.Group(Loc.T("settings.privacy"), Loc.T("settings.privacy.footer"),
                policy.Error is { } error ? RowBuilder.NoteLine(error.Message, Ink.Danger) : new Div { Class = "flex justify-center p-4", Children = [Ui.Spinner()] });
        SettingsRow Switch(string key, bool on, Action<PrivacySettings, bool> apply, bool enabled = true)
            => RowBuilder.Row(Loc.T("settings.privacy." + key), Loc.T($"settings.privacy.{key}Hint"), Ui.Toggle(on, v => Edit(n => apply(n, v)), Loc.T("settings.privacy." + key), enabled));
        return RowBuilder.Group(Loc.T("settings.privacy"), Loc.T("settings.privacy.footer"),
            Switch("enabled", s.Enabled, (n, v) => n.Enabled = v),
            Switch("dryRun", s.DryRun, (n, v) => n.DryRun = v, s.Enabled),
            Switch("restore", s.RestoreResponses, (n, v) => n.RestoreResponses = v, s.Enabled),
            Switch("recordSamples", s.RecordSamples, (n, v) => n.RecordSamples = v, s.Enabled),
            Switch("recordFullSamples", s.RecordFullSamples, (n, v) => n.RecordFullSamples = v, s.Enabled && s.RecordSamples),
            RowBuilder.Row(Loc.T("settings.privacy.defaultAction"), null,
                Ui.Choice(PrivacyPolicyLogic.SelectableActions(true).Select(a => (a, PrivacyMeta.ActionLabel(a))), s.DefaultAction, a => Edit(n => n.DefaultAction = a), 144,
                    Loc.T("settings.privacy.defaultAction"), enabled: s.Enabled, size: ControlSize.Medium)));
    }
}

/// <summary>
/// The detection-rules tab (web <c>PrivacyRulesPanel</c>): the action of each built-in category and the custom rules (switch, delete, add from a template or
/// by hand).
/// </summary>
public sealed partial class PrivacyRulesView : PolicyView
{
    /// <summary>The app's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var policy = Use(Api.Policy);
        if (policy.Data is not { } data) return policy.IsError ? new Fragment() : new Div { Class = "flex justify-center py-4", Children = [Ui.Spinner()] };
        return new Div { Class = "mx-auto w-full max-w-[720px]", Children = [Categories(data), new Div { Class = "mt-9", Children = [CustomRules(data.Settings)] }] };
    }

    private SettingsGroup Categories(PrivacyPolicyDto policy)
    {
        var s = policy.Settings;
        return RowBuilder.Group(Loc.T("settings.privacy.categories"), null, [.. PrivacyPolicyLogic.Categories(policy.Rules).Select(category =>
        {
            var action = PrivacyPolicyLogic.ActionOf(s, category);
            var row = RowBuilder.Row(PrivacyMeta.CategoryLabel(category), PrivacyPolicyLogic.Description(policy.Rules, category),
                action == PrivacyActions.Off
                    ? Ui.Badge(PrivacyMeta.ActionLabel("off"))
                    : Ui.Choice(PrivacyPolicyLogic.SelectableActions(false).Select(a => (a, PrivacyMeta.ActionLabel(a))), action, a => Edit(n => n.CategoryActions[category] = a), 144,
                        PrivacyMeta.CategoryLabel(category), enabled: s.Enabled, size: ControlSize.Medium),
                PrivacyPolicyLogic.IsOff(s, category)
                    ? Ui.Button(Loc.T("settings.privacy.enableCategory"), () => Edit(n => n.CategoryActions[category] = PrivacyPolicyLogic.EnabledAction(n)), ButtonVariant.Ghost, enabled: s.Enabled)
                    : null);
            row.Key = category;
            return (Node?)row;
        })]);
    }

    private SettingsGroup CustomRules(PrivacySettings s) => RowBuilder.Group(Loc.T("settings.privacy.customRules"), null,
    [
        s.CustomRules.Count == 0 ? RowBuilder.Line(Ui.Note(Loc.T("settings.privacy.noCustomRules"), Ink.Secondary), 16) : null,
        .. s.CustomRules.Select(rule => (Node?)new SettingsRow
        {
            Key = rule.Id,
            Label = rule.Name,
            Detail = rule.Pattern,
            Trailing =
            [
                Ui.Toggle(rule.Enabled, on => Edit(n => n.CustomRules.ForEach(r => { if (r.Id == rule.Id) r.Enabled = on; })), rule.Name, s.Enabled),
                Ui.IconButton(LucideIconKind.Trash2, $"{Loc.T("common.delete")} {rule.Name}", () => _ = RemoveAsync(rule)),
            ],
        }),
        RowBuilder.Line(Ui.Button(Loc.T("settings.privacy.addRule"), Add, icon: LucideIconKind.Plus, enabled: s.Enabled)),
    ]);

    private async Task RemoveAsync(PrivacyCustomRule rule)
    {
        if (await Overlays.ConfirmAsync(Loc.T("settings.privacy.deleteRuleConfirm", ("name", rule.Name)), null, Loc.T("common.delete"), destructive: true))
            await EditAsync(n => n.CustomRules.RemoveAll(r => r.Id == rule.Id));
    }

    private void Add() => _ = Overlays.ShowAsync(() => new AddRuleSheet { Context = Context, Save = rule => EditAsync(n => n.CustomRules.Add(rule)) });
}

/// <summary>
/// Adds a custom detection rule (web <c>AddRuleSheet</c>): pick a template to start from, then name it and edit the pattern. The pattern is checked before it is
/// sent; the server validates again.
/// </summary>
public sealed partial class AddRuleSheet : View
{
    private string _template = "", _name = "", _pattern = "";
    private bool _saving;

    /// <summary>The app's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>Saves the new rule; true on success.</summary>
    public Func<PrivacyCustomRule, Task<bool>>? Save { get; set; }

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("settings.privacy.addRule"),
        Width = 480,
        Body = Ui.Stack(12,
            Ui.Field(Loc.T("settings.privacy.ruleTemplates"),
                Ui.Choice([("", Loc.T("settings.privacy.ruleTemplateNone")), .. PrivacyRuleTemplates.All.Select(t => (t.Id, Loc.T(t.NameKey)))], _template, Pick, null,
                    Loc.T("settings.privacy.ruleTemplates"), size: ControlSize.Medium),
                Loc.T("settings.privacy.ruleTemplatesHint")),
            Ui.Field(Loc.T("settings.privacy.ruleName"),
                Ui.TextBox(_name, v => { _name = v; Refresh(); }, name: Loc.T("settings.privacy.ruleName"), size: ControlSize.Medium, autoFocus: true)),
            Ui.Field(Loc.T("settings.privacy.rulePattern"),
                Ui.Area(_pattern, v => { _pattern = v; Refresh(); }, 4, Loc.T("settings.privacy.rulePattern"), mono: true, height: 110),
                Loc.T("settings.privacy.rulePatternHint"))),
        Footer =
        [
            Ui.CancelButton(),
            Ui.Button(Loc.T("common.create"), Submit, ButtonVariant.Primary, loading: _saving, enabled: _name.Trim() != "" && _pattern.Trim() != "", size: ControlSize.Medium),
        ],
    };

    private void Pick(string id)
    {
        _template = id;
        if (PrivacyRuleTemplates.Find(id) is { } template) (_name, _pattern) = (Loc.T(template.NameKey), template.Pattern);
        Refresh();
    }

    private async void Submit()
    {
        if (_saving || PrivacyPolicyLogic.NewRule(_name, _pattern, Context.Clock.Now) is not { } rule || Save is not { } save) return;
        if (!PrivacyPolicyLogic.TryValidatePattern(rule.Pattern, out var error))
        {
            Overlays.Error($"{Loc.T("settings.privacy.invalidPattern")}: {error}");
            return;
        }
        _saving = true;
        Refresh();
        var saved = await save(rule);
        _saving = false;
        Refresh();
        if (saved) CloseSheet();
    }
}

/// <summary>
/// The tester tab (web <c>DryRunTester</c>): runs a text through the current policy as if the guard were on, touching no real request, and lists what it would
/// block or redact.
/// </summary>
public sealed partial class DryRunTesterView : PolicyView
{
    private string _text = "";
    private bool _running;
    private PrivacyDryRunResultDto? _result;

    /// <inheritdoc />
    protected override Node Render()
    {
        var on = Use(Api.Policy).Data?.Settings.Enabled ?? false;
        return new Div
        {
            Class = "mx-auto w-full max-w-[680px]",
            Children =
            [
                RowBuilder.Group(Loc.T("settings.privacy.tester"), Loc.T("settings.privacy.testerHint"), Ui.Pad(Ui.Stack(12,
                    Ui.Area(_text, v => { _text = v; Refresh(); }, 4, Loc.T("settings.privacy.tester"), Loc.T("settings.privacy.testerPlaceholder"), mono: true, height: 110),
                    new Div { Class = "flex", Children = [Ui.Button(Loc.T("settings.privacy.runTest"), Run, icon: LucideIconKind.ShieldCheck, loading: _running, enabled: on && _text.Trim() != "", size: ControlSize.Medium)] },
                    _result is { } result ? Result(result) : null))),
            ],
        };
    }

    private async void Run()
    {
        if (_running) return;
        // Neither a pending run nor a failed one shows the previous result.
        (_running, _result) = (true, null);
        Refresh();
        PrivacyDryRunResultDto? result = null;
        await GuardAsync(async () => result = await Api.DryRunAsync(_text));
        (_running, _result) = (false, result);
        Refresh();
    }

    private static Node Result(PrivacyDryRunResultDto r) => new Div
    {
        Class = "hairline rounded-[8px] border-[0.5px] border-border px-3 py-2",
        Children =
        [
            Ui.Stack(8,
            [
                Ui.Row(8, [.. PrivacyEventRows.DryRunBadges(r).Select(b => (Node?)Ui.Badge(b.Text.Text, b.Tone))]),
                .. r.Hits.Select(h => (Node?)Ui.Wrap(8, 2,
                    ActionBadge(h.Action),
                    Ui.Text($"{PrivacyMeta.CategoryLabel(h.Category)} · {h.RuleId} × {h.Count}", 11),
                    h.Samples.Count == 0 ? null : Ui.Text(PrivacyEventRows.Samples(h), 11, Ink.Muted, wrap: true, mono: true))),
                // What a real request would carry: the input with the placeholders (stable per value) in place of the matches.
                r.MaskedText is { Length: > 0 } ? Ui.Text(Loc.T("settings.privacy.maskedText"), 11, Ink.Muted) : null,
                r.MaskedText is { Length: > 0 } masked ? Ui.Selectable(masked, 11, mono: true) : null,
            ]),
        ],
    };
}
