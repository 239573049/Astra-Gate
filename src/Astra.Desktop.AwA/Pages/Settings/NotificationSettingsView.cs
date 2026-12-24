using Astra.Api.Contracts;
using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// Settings › Notifications (web <c>NotificationSettings</c>): the alerts firing right now, the webhooks that receive notifications and the rules that decide
/// what is sent. Every editor is a sheet with its own state.
/// </summary>
public sealed partial class NotificationSettingsView : SettingsPart
{
    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        // Read here so the rule editor opens with them.
        Use(Api.AlertEvents);
        var webhooks = Use(Api.Webhooks).Data;
        return new Fragment
        {
            Children =
            [
                RowBuilder.Group(Loc.T("alerts.firing"), null, [.. Rows(Use(Api.FiringAlerts), "alerts.firing.empty", FiringRow)]),
                RowBuilder.Group(Loc.T("alerts.webhooks"), Loc.T("alerts.webhooks.hint"),
                [
                    .. Rows(Use(Api.Webhooks), "alerts.webhooks.empty", WebhookRow),
                    RowBuilder.Line(Ui.Button(Loc.T("alerts.webhooks.add"), () => EditWebhook(null), icon: LucideIconKind.Plus)),
                ]),
                RowBuilder.Group(Loc.T("alerts.rules"), Loc.T("alerts.rules.hint"),
                [
                    .. Rows(Use(Api.AlertRules), "alerts.rules.empty", rule => RuleRow(rule, webhooks ?? [])),
                    RowBuilder.Line(Ui.Button(Loc.T("alerts.rules.add"), () => EditRule(null), icon: LucideIconKind.Plus)),
                ]),
            ],
        };
    }

    // A list's rows; before it has data the spinner while loading and the error once the load failed (never an endless spinner).
    private static IEnumerable<Node> Rows<T>(Query<List<T>> query, string emptyKey, Func<T, Node> row)
    {
        if (query.Data is not { } items) return [Ui.Pad(query.IsError ? Ui.Text(ErrorText(query.Error!), 12, Ink.Danger, wrap: true) : Ui.Spinner())];
        return items.Count == 0 ? [new SettingsRow { LabelNode = Ui.Text(Loc.T(emptyKey), ink: Ink.Muted) }] : items.Select(row);
    }

    private static Node FiringRow(AlertStateDto s) => new SettingsRow
    {
        Key = $"{s.RuleId}/{s.SubjectId}",
        Icon = Ui.Icon(LucideIconKind.BellRing, 16, Ink.Danger),
        Label = $"{AlertLogic.EventName(s.Event).Text} · {s.SubjectName}",
        Detail = $"{s.RuleName} · {SettingsFormat.DateTime(s.ChangedAt, Loc.Language)}",
    };

    // ---- webhooks

    private Node WebhookRow(WebhookDto hook) => new SettingsRow
    {
        Key = hook.Id,
        Icon = Ui.Icon(LucideIconKind.Webhook, 16, Ink.Muted),
        LabelNode = Ui.Row(8, [Ui.Text(hook.Name), .. WebhookLogic.Badges(hook).Select(b => Ui.Badge(b.Text.Text, b.Tone))]),
        DetailNode = Ui.Selectable(hook.Url, 11, Ink.Secondary, mono: true, wrap: false),
        Trailing =
        [
            Ui.AsyncButton(Loc.T("alerts.webhooks.test"), () => TestAsync(hook), icon: LucideIconKind.FlaskConical),
            Ui.Menu(Loc.T("common.more"), LucideIconKind.Ellipsis,
            [
                new MenuItem(Loc.T("alerts.webhooks.edit"), LucideIconKind.Pencil, () => EditWebhook(hook)),
                new MenuItem(Loc.T("alerts.webhooks.deliveries"), LucideIconKind.ListChecks, () => _ = Overlays.ShowAsync(() => new DeliveriesSheet { Context = Context, Api = Api, Hook = hook })),
                new MenuItem(Loc.T("alerts.webhooks.resetSecret"), LucideIconKind.KeyRound, () => ResetSecret(hook)),
                new MenuItem(Loc.T("common.delete"), LucideIconKind.Trash2, () => DeleteWebhook(hook), Destructive: true, SeparatorBefore: true),
            ]),
        ],
    };

    private async void EditWebhook(WebhookDto? hook)
    {
        // A new generic webhook answers with the secret Astra signs with, shown once.
        if (await Overlays.ShowAsync<string>(() => new WebhookEditorSheet { Context = Context, Api = Api, Hook = hook }) is { Length: > 0 } secret) ShowSecret(secret);
    }

    private void ShowSecret(string secret) => _ = Overlays.ShowAsync(() => new WebhookSecretSheet { Context = Context, Secret = secret });

    private async Task TestAsync(WebhookDto hook)
    {
        if (await TryAsync(() => Api.TestWebhookAsync(hook.Id)) is { } delivery) Toast(WebhookLogic.TestToast(delivery));
    }

    private async void ResetSecret(WebhookDto hook)
    {
        if (!await ConfirmAsync(Loc.T("alerts.webhooks.resetSecretConfirm", ("name", hook.Name)), Loc.T("alerts.webhooks.resetSecretDetail"), Loc.T("alerts.webhooks.resetSecret"), true)) return;
        if (await TryAsync(() => Api.ResetWebhookSecretAsync(hook.Id)) is { Secret: { } secret }) ShowSecret(secret);
    }

    private async void DeleteWebhook(WebhookDto hook)
    {
        if (!await ConfirmAsync(Loc.T("alerts.webhooks.deleteConfirm", ("name", hook.Name)), Loc.T("alerts.webhooks.deleteDetail"), Loc.T("common.delete"), true)) return;
        if (await TryAsync(() => Api.DeleteWebhookAsync(hook.Id))) Success(Loc.T("alerts.webhooks.deleted", ("name", hook.Name)));
    }

    // ---- rules

    private Node RuleRow(AlertRuleDto rule, IReadOnlyList<WebhookDto> webhooks)
    {
        var receivers = string.Join(", ", rule.WebhookIds.Select(id => webhooks.FirstOrDefault(w => w.Id == id)?.Name ?? id));
        return new SettingsRow
        {
            Key = rule.Id,
            Icon = Ui.Icon(LucideIconKind.BellRing, 16, Ink.Muted),
            LabelNode = Ui.Row(8, Ui.Text(rule.Name),
                rule.Firing > 0 ? Ui.Badge(Loc.T("alerts.rules.firing", ("count", rule.Firing)), Tone.Red) : null,
                rule.Enabled ? null : Ui.Badge(Loc.T("alerts.rules.disabledBadge"), Tone.Orange)),
            Detail = $"{AlertLogic.EventName(rule.Event).Text} → {(receivers == "" ? "—" : receivers)}",
            Trailing =
            [
                Ui.Toggle(rule.Enabled, on => _ = TryAsync(() => Api.UpdateRuleAsync(rule.Id, JsonPatch.Of(("enabled", on)))), Loc.T("alerts.rules.enabled")),
                Ui.Menu(Loc.T("common.more"), LucideIconKind.Ellipsis,
                [
                    new MenuItem(Loc.T("alerts.rules.edit"), LucideIconKind.Pencil, () => EditRule(rule)),
                    new MenuItem(Loc.T("common.delete"), LucideIconKind.Trash2, () => DeleteRule(rule), Destructive: true, SeparatorBefore: true),
                ]),
            ],
        };
    }

    private void EditRule(AlertRuleDto? rule)
    {
        var (events, webhooks) = (Api.AlertEvents.Data ?? [], Api.Webhooks.Data ?? []);
        _ = Overlays.ShowAsync(() => new RuleSheet { Context = Context, Api = Api, Rule = rule, Events = events, Webhooks = webhooks });
    }

    private async void DeleteRule(AlertRuleDto rule)
    {
        if (!await ConfirmAsync(Loc.T("alerts.rules.deleteConfirm", ("name", rule.Name)), null, Loc.T("common.delete"), true)) return;
        if (await TryAsync(() => Api.DeleteRuleAsync(rule.Id))) Success(Loc.T("alerts.rules.deleted", ("name", rule.Name)));
    }
}
