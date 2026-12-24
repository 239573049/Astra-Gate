using Astra.Api.Contracts;
using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// The webhook editor (web <c>WebhookSheet</c>): name, platform, address, the bot's signing secret for Feishu / DingTalk, timeout, custom headers, and the
/// enabled / proxy / signed switches. Which fields show depends on the platform (<see cref="WebhookDraft"/>). A secret is only ever sent when typed.
/// Closes with the generated secret of a new generic webhook.
/// </summary>
public sealed partial class WebhookEditorSheet : SettingsPart
{
    private const int NameLength = 64;
    private readonly Dictionary<HeaderDraft, string> _headerKeys = [];
    private WebhookDraft? _draft;
    private bool _saving;

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>The webhook edited; null = a new one.</summary>
    public WebhookDto? Hook { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var draft = _draft ??= new WebhookDraft(Hook);
        SettingsRow Switch(string key, string? detail, bool on, Action<bool> set) => RowBuilder.Row(Loc.T(key), detail, Ui.Toggle(on, v => Set(() => set(v)), Loc.T(key)));
        return new Sheet
        {
            Title = Loc.T(draft.IsNew ? "alerts.webhooks.add" : "alerts.webhooks.edit"),
            Width = 540,
            Body = Ui.Stack(16,
                Ui.Field(Loc.T("alerts.webhooks.name"), Ui.TextBox(draft.Name, t => Set(() => draft.Name = t.Length > NameLength ? t[..NameLength] : t), name: Loc.T("alerts.webhooks.name"))),
                Ui.Field(Loc.T("alerts.webhooks.format"),
                    Ui.Choice(WebhookDraft.Formats.Select(f => (f, WebhookDraft.FormatLabel(f).Text)), draft.Format, f => Set(() => draft.ChangeFormat(f)), null, Loc.T("alerts.webhooks.format")),
                    WebhookDraft.FormatHint(draft.Format).Text),
                Ui.Field(Loc.T("alerts.webhooks.url"),
                    Ui.TextBox(draft.Url, t => Set(() => draft.Url = t), name: Loc.T("alerts.webhooks.url"), placeholder: WebhookDraft.UrlExample(draft.Format), mono: true)),
                draft.BotSecretVisible
                    ? Ui.Field(Loc.T("alerts.webhooks.botSecret"),
                        Ui.Secret(draft.BotSecret, t => draft.BotSecret = t, name: Loc.T("alerts.webhooks.botSecret"), placeholder: draft.BotSecretKept?.Text ?? "SEC…", mono: true),
                        Loc.T("alerts.webhooks.botSecretHint"))
                    : null,
                Ui.Field(Loc.T("alerts.webhooks.timeout"), Ui.Number(draft.TimeoutSec, v => draft.TimeoutSec = v, null, Loc.T("alerts.webhooks.timeout"), min: 1)),
                Ui.Field(Loc.T("alerts.webhooks.headers"),
                    Ui.Stack(8, [.. draft.Headers.Select(h => Header(draft, h)), new Div
                    {
                        Class = "flex",
                        Children = [Ui.Button(Loc.T("alerts.webhooks.addHeader"), () => Set(() => draft.Headers.Add(new HeaderDraft("", "", false))), icon: LucideIconKind.Plus)],
                    }]),
                    Loc.T("alerts.webhooks.headersHint")),
                Ui.Card(Ui.Divided(
                [
                    Switch("alerts.webhooks.enabled", null, draft.Enabled, v => draft.Enabled = v),
                    Switch("alerts.webhooks.useProxy", Loc.T("alerts.webhooks.useProxyHint"), draft.UseProxy, v => draft.UseProxy = v),
                    draft.SignedVisible ? Switch("alerts.webhooks.signed", draft.SignedHint.Text, draft.Signed, v => draft.Signed = v) : null,
                ]))),
            Footer = [Ui.CancelButton(), Ui.Button(Loc.T("common.save"), Save, ButtonVariant.Primary, loading: _saving, enabled: draft.CanSave, size: ControlSize.Medium)],
        };
    }

    private void Set(Action change)
    {
        change();
        Refresh();
    }

    private Node Header(WebhookDraft draft, HeaderDraft header)
    {
        // A header has no id of its own; removing one must not move another's typed text.
        if (!_headerKeys.TryGetValue(header, out var key)) _headerKeys[header] = key = "header" + _headerKeys.Count;
        return new Div
        {
            Key = key,
            Class = "grid grid-cols-[1fr_1.4fr_auto] items-center gap-2",
            Children =
            [
                Ui.TextBox(header.Name, t => header.Name = t, name: Loc.T("alerts.webhooks.headerName"), placeholder: Loc.T("alerts.webhooks.headerName"), mono: true),
                Ui.TextBox(header.Value, t => header.Value = t, name: Loc.T("alerts.webhooks.headerValue"),
                    placeholder: Loc.T(header.Stored ? "alerts.webhooks.headerKept" : "alerts.webhooks.headerValue"), mono: true),
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Set(() => draft.Headers.Remove(header))),
            ],
        };
    }

    private async void Save()
    {
        if (_saving) return;
        var draft = _draft!;
        Set(() => _saving = true);
        if (draft.IsNew)
        {
            if (await TryAsync(() => Api.CreateWebhookAsync(draft.CreateBody())) is { } created) CloseSheet(created.Secret);
        }
        else if (await TryAsync(() => Api.UpdateWebhookAsync(draft.Hook!.Id, draft.UpdateBody())) is not null)
        {
            CloseSheet();
            Success(Loc.T("common.saved"));
        }
        Set(() => _saving = false);
    }
}

/// <summary>Shows a generated webhook secret once (web <c>SecretSheet</c>): it is never fetched again, so the sheet says so and offers copying it.</summary>
public sealed partial class WebhookSecretSheet : SettingsPart
{
    /// <summary>The secret.</summary>
    public string Secret { get; set; } = "";

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("alerts.webhooks.secretTitle"),
        Description = Loc.T("alerts.webhooks.secretShown"),
        Body = Ui.CodeBox(Secret),
        Footer =
        [
            Ui.Button(Loc.T("common.copy"), () => Copy(Secret), size: ControlSize.Medium),
            Ui.Button(Loc.T("common.done"), () => CloseSheet(), ButtonVariant.Primary, size: ControlSize.Medium),
        ],
    };
}

/// <summary>A webhook's delivery history (web <c>DeliveriesSheet</c>): each delivery expands to its payload, the receiver's answer and a redeliver button.</summary>
public sealed partial class DeliveriesSheet : SettingsPart
{
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>The webhook.</summary>
    public WebhookDto Hook { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var query = Use(Api.Deliveries(Hook.Id));
        return new Sheet
        {
            Title = $"{Loc.T("alerts.webhooks.deliveries")} · {Hook.Name}",
            Width = 640,
            Body = query.Data switch
            {
                null => query.IsError ? Ui.ErrorText(ErrorText(query.Error!)) : Ui.Loading(4),
                [] => Ui.Note(Loc.T("alerts.delivery.empty")),
                var deliveries => new Div { Class = "flex flex-col border-b border-border", Children = [.. deliveries.Select(Delivery)] },
            },
        };
    }

    private Node Delivery(WebhookDeliveryDto d)
    {
        var open = _open.Contains(d.Id);
        void Toggle()
        {
            if (!_open.Remove(d.Id)) _open.Add(d.Id);
            Refresh();
        }
        var outcome = WebhookLogic.Outcome(d);
        var header = new Div
        {
            Class = "flex cursor-pointer flex-row items-center gap-2 py-2 outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring",
            Role = Role.Button,
            TabIndex = 0,
            OnClick = _ => Toggle(),
            OnKeyDown = e =>
            {
                if (e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                Toggle();
            },
            Children =
            [
                Ui.Grow(Ui.Wrap(8, 4,
                    Ui.Badge(Loc.T("alerts.delivery.status." + d.Status), WebhookLogic.StatusTone(d.Status)),
                    Ui.Text(WebhookLogic.EventName(d.Event).Text, 11),
                    Ui.Text(SettingsFormat.DateTime(d.CreatedAt, Loc.Language), 11, Ink.Muted),
                    outcome == "" ? null : Ui.Text(outcome, 11, Ink.Muted),
                    Ui.Text(WebhookLogic.Attempts(d, Loc.Language).Text, 11, Ink.Muted))),
                Ui.Icon(LucideIconKind.ChevronDown, 16, Ink.Muted, open ? "shrink-0 rotate-180 transition-transform" : "shrink-0 transition-transform"),
            ],
        };
        header.Attributes["aria-expanded"] = open ? "true" : "false";
        return new Div
        {
            Key = d.Id,
            Class = "border-t border-border",
            Children = [header, new ArcSpringDisclosure { IsOpen = open, Children = [open ? Detail(d) : null] }],
        };
    }

    private Node Detail(WebhookDeliveryDto d) => new Div
    {
        Class = "flex min-w-0 flex-col items-stretch gap-2 pt-1 pb-4",
        Children =
        [
            Ui.Note(Loc.T("alerts.delivery.payload")),
            new Div { Class = "select-text", Children = [new CodeBlock { Code = JsonText.Indented(d.Payload), Language = "json" }] },
            string.IsNullOrEmpty(d.ResponseSnippet) ? null : Ui.Note(Loc.T("alerts.delivery.response")),
            string.IsNullOrEmpty(d.ResponseSnippet) ? null : new Div { Class = "select-text", Children = [new CodeBlock { Code = d.ResponseSnippet, Language = "text" }] },
            d.Status == "pending" ? null : new Div { Class = "flex", Children = [Ui.AsyncButton(Loc.T("alerts.delivery.redeliver"), () => RedeliverAsync(d.Id))] },
        ],
    };

    private async Task RedeliverAsync(string id)
    {
        if (await TryAsync(() => Api.RedeliverAsync(id)) is not null) Success(Loc.T("alerts.delivery.redelivered"));
    }
}
