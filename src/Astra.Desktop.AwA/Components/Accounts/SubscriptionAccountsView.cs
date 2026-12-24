using System.ComponentModel;
using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// The "accounts" tab of a subscription provider (web SubscriptionAccounts.tsx, plan §5.4), embedded by the provider detail page. A pool line (counts, the
/// provider's proxy, the switching mode) and its explanation; a toolbar (search, status chips, batch import, export, "add account" menu); a note about a
/// local codex / Copilot login; the card grid (or the loading / empty / no-match states); the usage hint and footnote; the bulk bar while cards are
/// selected; the client policy group; the Claude bridge; and the detail, import, proxy-login and login sheets. On a provider that is not an
/// <c>oauth-subscription</c> it shows nothing, like the web component. Give it the provider's id as <c>Key</c>.
/// </summary>
public sealed partial class SubscriptionAccountsView : View
{
    private readonly List<ModelSheet> _sheets = [];
    private SubscriptionAccountsModel? _model;

    /// <summary>The provider; a newer copy of the same one keeps the view's state.</summary>
    public ProviderDto Provider { get; set; } = null!;

    /// <summary>What the view may use of the app.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The state and actions behind the view (scenes and tests drive it).</summary>
    public SubscriptionAccountsModel Model => _model ??= new SubscriptionAccountsModel(new AccountsApi(Context.Api, Context.Queries), Provider, Context.Feedback, Context.Clock, url =>
    {
        OpenUrl(url);
        return Task.CompletedTask;
    });

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var model = Model;
        Watch(model);
        OnDetach(model.Activate().Dispose);
        _sheets.Clear();
        _sheets.Add(new ModelSheet(() => model.DetailId is not null, () => Overlays, () => new SubscriptionAccountDetailSheet { Model = model }, () => model.DetailId = null));
        _sheets.Add(new ModelSheet(() => model.ImportMode is not null && model.ImportInfo.Data is not null, () => Overlays,
            () => new AccountImportSheet { Model = model, Mode = model.ImportMode!.Value, Info = model.ImportInfo.Data! }, () => model.ImportMode = null));
        _sheets.Add(new ModelSheet(() => model.ProxyLoginOpen, () => Overlays, () => new ProxyLoginSheet { Model = model }, () => model.ProxyLoginOpen = false));
        _sheets.Add(new ModelSheet(() => model.LoginOpen, () => Overlays, () => new LoginSheet { Model = model }, model.CloseLogin));
        void Changed(object? sender, PropertyChangedEventArgs e) => UiThread.Post(SyncSheets);
        model.PropertyChanged += Changed;
        OnDetach(() =>
        {
            model.PropertyChanged -= Changed;
            // The sheets belong to this tab: they go with it.
            model.DetailId = null;
            model.ImportMode = null;
            model.ProxyLoginOpen = false;
            if (model.LoginOpen) model.CloseLogin();
        });
        SyncSheets();
    }

    private void SyncSheets()
    {
        if (!IsMounted) return;
        foreach (var sheet in _sheets) _ = sheet.SyncAsync();
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var model = Model;
        if (!ReferenceEquals(model.Provider, Provider)) UiThread.Post(() => model.UpdateProvider(Provider));
        if (!model.IsSubscription) return new Fragment();
        // The counts too: a cooldown that ran out since the last poll changes them without new data.
        var accounts = Use(model.Accounts, list => (list, model.Stats));
        var usage = Use(model.Usage, data => (data, model.Stats));
        var policy = Use(model.Policy).Data;
        var info = Use(model.ImportInfo).Data;
        if (model.LocalCodex is { } codex) Use(codex);
        if (model.LocalCopilot is { } copilot) Use(copilot);
        var any = model.List.Count > 0;
        return new Div
        {
            Class = "flex min-w-0 flex-col",
            Children =
            [
                Ui.Card(Ui.Pad(Ui.Split(Pool(), policy is null
                    ? null
                    : Ui.Choice(SubscriptionAccountsModel.SwitchModeOptions(), policy.SwitchMode, mode => _ = model.SetSwitchModeAsync(mode), 170, Loc.T("providers.subscription.policy.switchMode")), 16),
                    12, 8), cls: "mb-3"),
                policy is null ? null : AccountsUi.Note(SubscriptionAccountsModel.SwitchModeDetail(policy.SwitchMode), cls: "mx-1 mb-3 -mt-1"),
                Toolbar(info, any),
                model.LocalNote is { } note ? AccountsUi.Note(note, cls: "mx-1 mb-2") : null,
                Cards(accounts.IsLoading || (!accounts.HasData && !accounts.IsError), any),
                usage.IsError ? new Div { Class = "mt-3", Children = [AccountsUi.Failure(Loc.T("providers.usage.error"), AccountRules.ErrorText(usage.Error))] } : null,
                any ? new Div { Class = "mt-3", Children = [AccountUsageStatsView.Hint(usage.Data?.TimeZone)] } : null,
                AccountsUi.Note(Loc.T("providers.subscription.footer"), cls: "mx-1 mt-2"),
                model.Selecting ? BulkBar() : null,
                new SubscriptionPolicyView { Key = "policy", Api = model.Api, Feedback = model.Feedback, Provider = Provider },
                // "Through the claude program" (linked update 36) shows itself for the Claude subscription only.
                new ClaudeBridgeGroupView { Key = "bridge", Context = Context, Provider = Provider },
            ],
        };
    }

    private Node Pool()
    {
        var (total, usable, cooling, dead) = Model.Stats;
        return Ui.Wrap(12, 4,
            Ui.Text(Loc.T("providers.accounts.statTotal", ("n", total)), 12, AccountsUi.Inline, Weight.Medium),
            Ui.Text(Loc.T("providers.accounts.statUsable", ("n", usable)), 12, Ink.Success),
            cooling > 0 ? Ui.Text(Loc.T("providers.accounts.statCooling", ("n", cooling)), 12, Ink.Warning) : null,
            dead > 0 ? Ui.Text(Loc.T("providers.accounts.statDead", ("n", dead)), 12, Ink.Danger) : null,
            Ui.Text(Model.ProviderProxyText, 11, Ink.Muted));
    }

    private Node Toolbar(AccountImportInfoDto? info, bool any) => new Div
    {
        Class = "mb-2 flex min-w-0 flex-row items-center gap-2",
        Children =
        [
            Ui.Search(Model.Search, v => Model.Search = v, 208, Loc.T("providers.accounts.search")),
            new Div
            {
                Class = "flex min-w-0 flex-1 flex-row flex-wrap items-center gap-1",
                Role = Role.Group,
                AriaLabel = Loc.T("providers.accounts.filterLabel"),
                Children = [.. AccountCards.Chips(Model.List, Model.Now).Select(c => Chip(c.Filter, c.Label, c.Count))],
            },
            info?.Supported == true ? Ui.Button(Loc.T("providers.accounts.batchImport"), () => Model.ImportMode = ImportMode.Batch, icon: LucideIconKind.ListPlus) : null,
            info?.Supported == true && any ? Ui.Button(Loc.T("providers.accounts.export"), () => _ = ExportAsync(), icon: LucideIconKind.Upload) : null,
            AddMenu(),
        ],
    };

    // A status chip (web: rounded-full px-2.5 py-0.5 text-[11.5px], pressed = fill + primary text, the count muted).
    private Node Chip(AccountFilter filter, string label, int count)
    {
        var pressed = Model.Filter == filter;
        var chip = Ui.Pressable(
            Ui.Row(4, Ui.Text(label, 11.5, pressed ? Ink.Foreground : Ink.Secondary), Ui.Text(count.ToString(CultureInfo.InvariantCulture), 11.5, Ink.Muted)),
            () => Model.Filter = filter, pressed ? "rounded-pill bg-surface-muted px-2.5 py-0.5" : "rounded-pill px-2.5 py-0.5 hover:bg-surface-muted", label);
        chip.Key = filter.ToString();
        return chip;
    }

    private Node AddMenu() => Ui.Menu(new ArcButton
    {
        Variant = ButtonVariant.Secondary,
        Size = ControlSize.Small,
        Children = [Ui.Icon(LucideIconKind.Plus), Loc.T("providers.accounts.add"), Ui.Icon(LucideIconKind.ChevronDown, 12, Ink.Muted)],
    }, Model.AddMenu.Select(item => new MenuItem(item.Label, item.Id switch
    {
        "login" => LucideIconKind.LogIn,
        "codex" or "copilot" => LucideIconKind.Download,
        "apikey" => LucideIconKind.KeyRound,
        _ => null,
    }, () => _ = Model.AddAsync(item.Id), SeparatorBefore: item.SeparatorBefore)));

    private Node Cards(bool loading, bool any)
    {
        if (loading) return new Div { Class = "my-4", Children = [Ui.Loading()] };
        if (!any) return EmptyButton();
        var cards = Model.Cards();
        if (cards.Count == 0) return AccountsUi.Centered(Loc.T("providers.accounts.noMatch"));
        return new Div
        {
            Class = "grid grid-cols-[repeat(auto-fill,minmax(190px,1fr))] gap-3",
            Children =
            [
                .. cards.Select(card => new SubscriptionAccountCardView
                {
                    Key = card.Account.Id,
                    Model = Model,
                    Card = card,
                    Usage = Model.UsageOf(card.Account.Id),
                    Selected = Model.Selected.Contains(card.Account.Id),
                    Selecting = Model.Selecting,
                    QuotaPending = Model.QuotaPending == card.Account.Id,
                }),
            ],
        };
    }

    // No account yet: a dashed button that starts a login (web: border-dashed, "none" + "+ log in" in the accent).
    private Node EmptyButton() => Ui.Pressable(
        new Div
        {
            Class = "flex flex-col items-center gap-1",
            Children =
            [
                Ui.Text(Loc.T("providers.subscription.none"), 12, Ink.Secondary),
                Ui.Row(4, Ui.Icon(LucideIconKind.Plus, 14, Ink.Accent), Ui.Text(Loc.T("providers.subscription.login"), 12, Ink.Accent)),
            ],
        }, () => _ = Model.StartLoginAsync(), "rounded-panel border border-dashed border-border px-4 py-6 hover:border-accent", Loc.T("providers.subscription.login"));

    // The bulk bar (web: card sticky bottom-3 z-10) stays at the viewport's bottom while the list runs past it.
    private Node BulkBar()
    {
        var idle = !Model.BulkBusy;
        return new Div
        {
            Key = "bulk",
            Class = "hairline sticky bottom-3 z-10 mt-3 min-w-0 rounded-panel border-[0.5px] border-border bg-surface-raised px-3 py-1.5 shadow-floating",
            Children =
            [
                Ui.Split(Ui.Text(Loc.T("providers.accounts.selected", ("n", Model.Selected.Count)), 12, Ink.Secondary), Ui.Row(6,
                    Ui.Button(Loc.T("providers.subscription.enable"), () => _ = Model.BulkEnableAsync(true), icon: LucideIconKind.Power, enabled: idle),
                    Ui.Button(Loc.T("providers.subscription.disable"), () => _ = Model.BulkEnableAsync(false), enabled: idle),
                    Ui.Button(Loc.T("providers.subscription.quotaRefresh"), () => _ = Model.BulkQuotaAsync(), enabled: idle),
                    Ui.Button(Loc.T("common.delete"), () => _ = Model.BulkDeleteAsync(), icon: LucideIconKind.Trash2, enabled: idle, cls: "text-danger"),
                    Ui.Button(Loc.T("providers.accounts.clearSelection"), Model.ClearSelection, ButtonVariant.Ghost))),
            ],
        };
    }

    private async Task ExportAsync()
    {
        if (await Model.ExportAsync() is not { } exported) return;
        if (!await Platform.Clipboard.SetTextAsync(exported.Text))
        {
            Model.Feedback.Error(Loc.T("providers.accounts.exportCopyFailed"));
            return;
        }
        Model.Feedback.Success(Loc.T("providers.accounts.exportDone", ("n", exported.Count)) +
            (exported.Skipped > 0 ? Loc.T("providers.accounts.exportSkipped", ("n", exported.Skipped)) : ""));
    }
}
