using Astra.Api.Contracts;
using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// The alert-rule editor (web <c>RuleSheet</c>). The server's event descriptors drive it: picking an event shows that event's condition fields (a number, a
/// choice, a text), the subjects it can be scoped to (providers, subscription accounts or tokens), the webhooks that receive it, how often to repeat, the
/// cooldown, and whether to tell when it recovers.
/// </summary>
public sealed partial class RuleSheet : SettingsPart
{
    private const int NameLength = 64;
    private RuleDraft? _draft;
    private bool _saving;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>The rule edited; null = a new one.</summary>
    public AlertRuleDto? Rule { get; set; }

    /// <summary>The events a rule can watch.</summary>
    public IReadOnlyList<AlertEventDto> Events { get; set; } = [];

    /// <summary>The webhooks that can receive it.</summary>
    public IReadOnlyList<WebhookDto> Webhooks { get; set; } = [];

    /// <inheritdoc />
    protected override Node Render()
    {
        var draft = _draft ??= new RuleDraft(Rule, Events, Webhooks);
        var evt = Events.FirstOrDefault(e => e.Id == draft.EventId);
        var notify = Loc.T("alerts.rules.notifyResolved");
        return new Sheet
        {
            Title = Loc.T(draft.IsNew ? "alerts.rules.add" : "alerts.rules.edit"),
            Width = 560,
            Body = Ui.Stack(16,
            [
                Ui.Field(Loc.T("alerts.rules.name"), Ui.TextBox(draft.Name, t => Set(() => draft.Name = t.Length > NameLength ? t[..NameLength] : t), name: Loc.T("alerts.rules.name"))),
                Ui.Field(Loc.T("alerts.rules.event"),
                    Ui.Choice(Events.Select(e => (e.Id, AlertLogic.EventName(e.Id).Text)), draft.EventId, id => Set(() => draft.ChangeEvent(id, Events)), null, Loc.T("alerts.rules.event")),
                    evt is null ? null : AlertLogic.EventHint(evt.Id).Text),
                .. (evt?.Params ?? []).Select(p => Parameter(draft, evt!.Id, p)),
                evt is null ? null : Subjects(draft, evt),
                Ui.Field(Loc.T("alerts.rules.webhooks"), Webhooks.Count == 0
                    ? Ui.Note(Loc.T("alerts.rules.noWebhooks"))
                    : Ui.Chips(Webhooks.Select(w => (w.Id, w.Name)), draft.WebhookIds, ids => Set(() => Replace(draft.WebhookIds, ids)), Loc.T("alerts.rules.webhooks"))),
                new Div
                {
                    Class = "grid grid-cols-2 gap-4",
                    Children =
                    [
                        // Empty = null: tell once.
                        Ui.Field(Loc.T("alerts.rules.repeat"), Ui.Number(draft.Repeat, v => draft.Repeat = v is > 0 ? v : null, null, Loc.T("alerts.rules.repeat"), min: 1), Loc.T("alerts.rules.repeatHint")),
                        Ui.Field(Loc.T("alerts.rules.cooldown"), Ui.Number(draft.Cooldown, v => draft.Cooldown = v, null, Loc.T("alerts.rules.cooldown"), min: 0), Loc.T("alerts.rules.cooldownHint")),
                    ],
                },
                Ui.Card(RowBuilder.Row(notify, null, Ui.Toggle(draft.NotifyResolved, on => Set(() => draft.NotifyResolved = on), notify))),
            ]),
            Footer = [Ui.CancelButton(), Ui.Button(Loc.T("common.save"), Save, ButtonVariant.Primary, loading: _saving, enabled: draft.CanSave, size: ControlSize.Medium)],
        };
    }

    private void Set(Action change)
    {
        change();
        Refresh();
    }

    private static void Replace(List<string> list, IReadOnlyList<string> values)
    {
        list.Clear();
        list.AddRange(values);
    }

    // One of the event's condition fields.
    private Node Parameter(RuleDraft draft, string evt, AlertParamDto p)
    {
        var label = AlertLogic.ParamLabel(p.Name).Text;
        var value = draft.Condition.GetValueOrDefault(p.Name);
        var field = Ui.Field(label, p.Kind switch
        {
            "number" => Ui.Number(value as decimal?, v => draft.Condition[p.Name] = v, null, label, min: 0),
            "choice" => Ui.Choice((p.Choices ?? []).Select(c => (c, AlertLogic.ChoiceLabel(p.Name, c).Text)), value as string, v => Set(() => draft.Condition[p.Name] = v), null, label),
            _ => Ui.TextBox(value as string, v => draft.Condition[p.Name] = v, name: label, placeholder: AlertLogic.ParamPlaceholder(p.Name).Text, mono: true),
        });
        field.Key = $"{evt}/{p.Name}";
        return field;
    }

    private Node Subjects(RuleDraft draft, AlertEventDto evt)
    {
        var providers = Use(Api.Providers).Data ?? [];
        var tokens = Use(Api.Tokens).Data ?? [];
        // Subscription accounts are listed per provider; they are watched while the editor is open.
        var accounts = new Dictionary<string, List<ProviderAccountDto>>();
        if (evt.SubjectType == "account")
        {
            foreach (var (id, _) in AlertLogic.SubscriptionProviders(providers))
            {
                if (Use(Api.Accounts(id)).Data is { } list) accounts[id] = list;
            }
        }
        var options = AlertLogic.WithOrphans(AlertLogic.SubjectOptions(evt.SubjectType, providers, tokens, accounts), draft.Subjects);
        return Ui.Field($"{Loc.T("alerts.rules.subjects")} · {AlertLogic.SubjectLabel(evt.SubjectType).Text}", Ui.Stack(8,
            Ui.Segmented([("all", Loc.T("alerts.rules.subjectsAll")), ("only", Loc.T("alerts.rules.subjectsOnly"))], draft.OnlySelected ? "only" : "all",
                v => Set(() => draft.OnlySelected = v == "only"), Loc.T("alerts.rules.subjects")),
            draft.OnlySelected ? Ui.Chips(options.Select(o => (o.Value, o.Label)), draft.Subjects, ids => Set(() => Replace(draft.Subjects, ids)), Loc.T("alerts.rules.subjects")) : null));
    }

    private async void Save()
    {
        if (_saving) return;
        var draft = _draft!;
        Set(() => _saving = true);
        var ok = await TryAsync(async () =>
        {
            if (draft.IsNew) await Api.CreateRuleAsync(draft.Body());
            else await Api.UpdateRuleAsync(draft.Rule!.Id, draft.Body());
        });
        Set(() => _saving = false);
        if (!ok) return;
        CloseSheet(true);
        Success(Loc.T("common.saved"));
    }
}
