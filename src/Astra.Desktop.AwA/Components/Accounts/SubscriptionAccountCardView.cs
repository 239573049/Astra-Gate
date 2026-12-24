using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.PluginUi;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// One account card (web SubscriptionAccountCard.tsx): a top band tinted by the plan family with the status, the proxy mark and the "more" menu; then the
/// name, the kind / source / current line, the one-line status (expiry, cooldown, failure), the compact usage table and, at the bottom, the quota strip — or
/// "signed out" with a re-login button for a lapsed login. A click opens the detail, or toggles the selection once some card is selected; the check box
/// shows on hover and while selecting.
/// </summary>
internal sealed partial class SubscriptionAccountCardView : View
{
    public SubscriptionAccountsModel Model { get; set; } = null!;

    public AccountCardModel Card { get; set; } = null!;

    public ProviderAccountUsageDto? Usage { get; set; }

    public bool Selected { get; set; }

    /// <summary>Some card is selected: every card shows its check box and a click selects.</summary>
    public bool Selecting { get; set; }

    /// <summary>The account's quota is being asked for.</summary>
    public bool QuotaPending { get; set; }

    protected override Node Render()
    {
        var a = Card.Account;
        var face = Ui.Pressable(new Fragment { Children = [Band(), Body()] }, () => Model.Open(Card.Account), Ui.Join(
            "group flex h-full min-h-[292px] min-w-0 flex-col overflow-hidden rounded-panel",
            a.IsCurrent ? "border border-accent" : "hairline border-[0.5px] border-border",
            Selected ? "bg-accent-subtle" : "bg-surface hover:bg-surface-muted",
            Card.State == AccountState.Disabled ? "opacity-55" : null), Card.Name);
        return face;
    }

    // The plan family's gradient (34 % to 8 % alpha at 135°) under the status row and the plan's name; cooling / lapsed: a 3 px edge of the state's color.
    private Node Band()
    {
        var a = Card.Account;
        var (r, g, b) = Card.PlanRgb;
        return new Div
        {
            Class = "relative shrink-0 px-3 pb-3 pt-2.5",
            Style = $"background-image:linear-gradient(135deg, rgba({r},{g},{b},0.34), rgba({r},{g},{b},0.08))",
            Children =
            [
                Card.HasEdge ? new Div { Class = Ui.Join("absolute inset-y-0 left-0 w-[3px]", AccountsUi.FillOf(AccountRules.DotTone(Card.State))) } : null,
                // As tall as the menu's 28 px button, which sets the band's height.
                new Div
                {
                    Class = "flex min-h-7 min-w-0 flex-row items-center gap-1.5",
                    Children =
                    [
                        new Div
                        {
                            Class = Ui.Join("size-5 shrink-0 items-center", Selected || Selecting ? "flex" : "hidden group-hover:flex group-focus-within:flex"),
                            Children = [new Checkbox { Checked = Selected, CheckedChanged = _ => Model.ToggleSelect(Card.Account.Id), Rest = Ui.Named(Loc.T("providers.accounts.select", ("name", Card.Name))) }],
                        },
                        Ui.Row(4, new Div { Class = Ui.Join("size-1.5 shrink-0 rounded-pill", AccountsUi.FillOf(AccountRules.DotTone(Card.State))) }, Ui.Text(Card.StatusText, 11, Ink.Secondary)),
                        string.IsNullOrEmpty(a.HttpProxy)
                            ? null
                            : Ui.Tip($"{Loc.T("providers.accounts.proxyBadge")}: {a.HttpProxy}",
                                new Div { Class = "flex shrink-0 items-center", AriaLabel = Loc.T("providers.accounts.proxyBadge"), Children = [Ui.Icon(LucideIconKind.Globe, 14, Ink.Muted)] }),
                        new Div { Class = "flex-1" },
                        new Div { Class = "-my-1 -mr-1.5 shrink-0", Children = [Menu()] },
                    ],
                },
                AccountsUi.WideTip(Card.Headline, Ui.Text(Card.Headline, 17, AccountsUi.Inline, Weight.Bold, cls: "mt-1.5 leading-[24px] tracking-[0.17px]")),
            ],
        };
    }

    private Node Body()
    {
        var a = Card.Account;
        return new Div
        {
            Class = "flex min-h-0 min-w-0 flex-1 flex-col px-3 pb-3 pt-2.5",
            Children =
            [
                AccountsUi.WideTip(Card.Name, Ui.Text(Card.Name, 13, AccountsUi.Inline, Weight.Medium)),
                // ● current · kind · source, and the failover position on hover at the right.
                new Div
                {
                    Class = "mt-0.5 flex min-w-0 flex-row items-center gap-1",
                    Children =
                    [
                        a.IsCurrent ? Ui.Text("● " + Loc.T("providers.subscription.current"), 11, Ink.Success, cls: "shrink-0") : null,
                        a.IsCurrent ? Ui.Text("·", 11, Ink.Muted, cls: "shrink-0") : null,
                        Ui.Text(Card.KindText, 11, Ink.Muted, cls: "shrink-0"),
                        Ui.Text(Card.SourceText is { } source ? "· " + source : "", 11, Ink.Muted, cls: "flex-1"),
                        Ui.Text(Card.OrderText, 11, Ink.Muted, cls: "shrink-0 opacity-0 group-hover:opacity-100"),
                    ],
                },
                new Div
                {
                    Class = "mt-1.5 min-h-7 min-w-0",
                    Children = [Card.ShowMeta && Card.Meta is { } text ? AccountsUi.WideTip(text, Ui.Text(text, 11, AccountsUi.InkOf(Card.MetaTone), wrap: true, cls: "line-clamp-2 leading-[15px]")) : null],
                },
                new Div { Class = "mb-auto mt-3 border-t border-border-subtle pt-2", Children = [new AccountUsageStatsView { Usage = Usage, Compact = true, ValueColor = AccountsUi.Inline }] },
                Card.State == AccountState.Dead ? SignedOut() : QuotaStrip(),
            ],
        };
    }

    private Node SignedOut() => new Div
    {
        Class = "mt-2",
        Children =
        [
            Ui.Split(Ui.Text(Loc.T("providers.accounts.signedOut"), 11, Ink.Muted),
                Card.IsKey ? null : Ui.Button(Loc.T("providers.subscription.relogin"), () => _ = Model.StartLoginAsync(Card.Account.Id))),
        ],
    };

    // Up to two segmented bars; the reset time is the tooltip (web QuotaStrip).
    private Node? QuotaStrip()
    {
        if (Card.Quota.Count == 0) return null;
        var strip = new Div { Class = Ui.Join("mt-2 flex min-w-0 flex-col gap-2", QuotaPending ? "opacity-60" : null) };
        foreach (var bar in Card.Quota)
            strip.Children.Add(AccountsUi.WideTip(bar.Reset, new Div
            {
                Class = "min-w-0",
                Children = [Ui.Split(Ui.Text(bar.Label, 11, Ink.Secondary), Ui.Text($"{bar.Percent}%", 11, Ink.Secondary, mono: true)), AccountsUi.Segments(bar)],
            }));
        return strip;
    }

    private Node Menu()
    {
        var items = Card.Menu.Select(item => new MenuItem(item.Label, IconOf(item.Id), () => _ = Model.RunAsync(item.Id, Card.Account, Card.Index), item.Destructive, item.SeparatorBefore, item.Enabled)).ToList();
        // Plugin commands go before the last entry (signing out) like the console's.
        items.InsertRange(Math.Max(0, items.Count - 1), PluginShell.MenuItems("provider.account.row",
            () => new JsonObject { ["providerId"] = Card.Account.ProviderId, ["accountId"] = Card.Account.Id }));
        return Ui.Menu(new ArcButton
        {
            Variant = ButtonVariant.Ghost,
            Size = ControlSize.Small,
            Class = "size-7 px-0",
            Rest = Ui.Named(Loc.T("common.more")),
            Children = [Ui.Icon(LucideIconKind.Ellipsis, 16)],
        }, items);
    }

    /// <summary>The icon of a menu entry (web: the entries' icons; "relogin" has none).</summary>
    internal static LucideIconKind? IconOf(string id) => id switch
    {
        "activate" => LucideIconKind.ArrowRightLeft,
        "toggle" => LucideIconKind.Power,
        "up" => LucideIconKind.ArrowUp,
        "down" => LucideIconKind.ArrowDown,
        "quota" => LucideIconKind.Gauge,
        "refresh" => LucideIconKind.RotateCcw,
        "remove" => LucideIconKind.Trash2,
        _ => null,
    };
}
