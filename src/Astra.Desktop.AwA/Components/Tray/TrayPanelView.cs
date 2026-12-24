using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Tray;
using AwAUI.UI;

namespace Astra.Desktop.Components.Tray;

/// <summary>What the tray panel shows (<see cref="TrayPanelView"/>), all at one moment.</summary>
/// <param name="Prefs">Which sections are on.</param>
/// <param name="State">The service.</param>
/// <param name="Data">The numbers.</param>
/// <param name="Now">The page clock (chart hour, "updated" text).</param>
/// <param name="Zone">The usage time zone's offset.</param>
public sealed record TrayPanelInput(TrayPrefs Prefs, TrayPanelState State, TrayData Data, DateTimeOffset Now, TimeSpan Zone);

/// <summary>
/// The tray panel (web components/tray/TrayPanelView.tsx): service status, today's usage, subscription quota windows and service controls.
/// The same view is the tray popup's content and the live preview on Settings › Tray panel (<see cref="Preview"/>: no close button, the
/// buttons are inert). The overview tab leads with what needs attention (failures, a nearly empty quota), then today's numbers and the
/// tightest quota windows; the Quota / Clients tabs hold the full lists. <see cref="TrayPrefs.Sections"/> decides which blocks (and tabs)
/// appear. All decisions come from <see cref="TrayPanelLogic"/>; this class draws them.
/// </summary>
public sealed partial class TrayPanelView : View
{
    private readonly Ref<Element> _header = new();
    private readonly Ref<Element> _tabs = new();
    private readonly Ref<Element> _body = new();
    private readonly Ref<Element> _footer = new();
    private double _lastHeight;

    /// <summary>What to show.</summary>
    public TrayPanelInput Input { get; set; } = null!;

    /// <summary>The selected tab.</summary>
    public TrayTab Tab { get; set; }

    /// <summary>The Settings preview flavor.</summary>
    public bool Preview { get; set; }

    /// <summary>A header / footer button (web <c>onCommand</c>); null in the preview.</summary>
    public Action<TrayCommand>? Command { get; set; }

    /// <summary>The refresh button.</summary>
    public Action? RefreshRequested { get; set; }

    /// <summary>The copy-address button.</summary>
    public Action? CopyAddress { get; set; }

    /// <summary>A client row was clicked (switch its provider); null = rows are not clickable.</summary>
    public Action<ClientInfoDto>? SwitchClient { get; set; }

    /// <summary>A tab was picked.</summary>
    public Action<TrayTab>? TabChanged { get; set; }

    /// <summary>The height the card wants: header + tabs + the body's full content (not its scroll box) + footer + border (TrayPanelPage's measurement).</summary>
    public Action<double>? HeightChanged { get; set; }

    private TrayPrefs Prefs => Input.Prefs;
    private TrayPanelState State => Input.State;
    private TrayData Data => Input.Data;

    /// <inheritdoc />
    protected override void Attached()
    {
        if (Root is not { } root) return;
        void Laid(UIRoot _) => ReportHeight();
        root.LayoutCompleted += Laid;
        OnDetach(() => root.LayoutCompleted -= Laid);
    }

    private void ReportHeight()
    {
        if (HeightChanged is not { } changed || _body.Current is not { } body) return;
        var height = Height(_header) + Height(_tabs) + body.GetBoundingRect().Height + Height(_footer) + 2;
        if (Math.Abs(height - _lastHeight) < 0.5) return;
        _lastHeight = height;
        changed(height);

        static double Height(Ref<Element> part) => part.Current?.GetBoundingRect().Height ?? 0;
    }

    private void Fire(TrayCommand c) => Command?.Invoke(c);

    /// <inheritdoc />
    protected override Node Render()
    {
        var busy = State.Activity is not null;
        var up = State.Running && !busy;
        var tabs = TrayPanelLogic.Tabs(Prefs, Data);
        var active = TrayPanelLogic.Active(Tab, tabs);
        return new Div
        {
            Class = Ui.Join("flex w-full flex-col overflow-hidden rounded-[14px] border border-border-strong bg-surface-raised text-[13px] leading-[1.45] text-foreground", Preview ? null : "h-full"),
            Children =
            [
                new Div { Ref = _header, Class = "shrink-0 border-b border-border px-4 pt-3.5 pb-3", Children = [Header(busy)] },
                TrayPanelLogic.ShowTabs(State, tabs) ? new Div { Ref = _tabs, Class = "flex shrink-0 flex-row gap-1 px-3 pt-2.5", Children = [.. tabs.Select(t => TabButton(t, t == active))] } : null,
                new Div
                {
                    Class = "min-h-0 flex-1 overflow-x-hidden overflow-y-auto",
                    Children = [new Div { Ref = _body, Class = "flex flex-col gap-3 px-4 py-3.5", Children = [.. BodyParts(active, busy, up)] }],
                },
                new Div { Ref = _footer, Class = "flex shrink-0 flex-row items-center border-t border-border px-3 py-2.5", Children = [.. Footer(busy)] },
            ],
        };
    }

    private IEnumerable<Node?> BodyParts(TrayTab active, bool busy, bool up)
    {
        if (!State.Running && !busy) return [Stopped()];
        return active switch
        {
            TrayTab.Overview => [Alerts(), Usage(), On(TraySection.Quota) ? QuotaSummary() : null],
            TrayTab.Quota => [QuotaBlock()],
            TrayTab.Clients => [ClientsBlock(!up)],
            _ => throw new ArgumentOutOfRangeException(nameof(active)),
        };
    }

    private bool On(TraySection s) => Prefs.Sections.TryGetValue(s, out var on) && on;

    // ---------- header ----------

    private Node Header(bool busy)
    {
        var address = TrayPanelLogic.Address(Data.Settings, State.Port);
        return new Div
        {
            Class = "flex flex-col",
            Children =
            [
                new Div
                {
                    Class = "flex flex-row items-center",
                    Children =
                    [
                        new Div { Class = "mr-2 flex", Children = [Ui.Dot(busy ? Tone.Orange : State.Running ? Tone.Green : Tone.Red)] },
                        Ui.Text(Loc.T(TrayPanelLogic.StatusKey(State)), 14, weight: Weight.SemiBold, cls: "min-w-0 flex-1"),
                        IconButton(LucideIconKind.Copy, Loc.T("tray.copyAddress"), () => CopyAddress?.Invoke(), enabled: address.Length > 0),
                        IconButton(LucideIconKind.Settings, Loc.T("tray.settings"), () => Fire(TrayCommand.OpenSettings)),
                        IconButton(LucideIconKind.Ellipsis, Loc.T("tray.more"), () => Fire(TrayCommand.Menu)),
                        Preview ? null : IconButton(LucideIconKind.X, Loc.T("common.close"), () => Fire(TrayCommand.Hide)),
                    ],
                },
                address.Length > 0 ? Ui.Text(address, 12, Ink.Secondary, mono: true, cls: "mt-0.5 ml-4") : null,
                State.ApiVersionMismatch || State.UpdateAvailable is not null
                    ? new Div
                    {
                        Class = "mt-2 ml-4 flex flex-row flex-wrap gap-1.5",
                        Children =
                        [
                            State.ApiVersionMismatch ? Pill(Tone.Orange, Ui.Row(4, Ui.Icon(LucideIconKind.TriangleAlert, 12), Ui.Text(Loc.T("tray.mismatch"), 11.5, Ink.Inherit))) : null,
                            State.UpdateAvailable is not null ? Clickable(Pill(Tone.Accent, Ui.Text(Loc.T("tray.update"), 11.5, Ink.Inherit)), () => Fire(TrayCommand.CheckUpdates), null) : null,
                        ],
                    }
                    : null,
            ],
        };
    }

    private static Node Pill(Tone tone, Node content) => new Div { Class = Ui.Join("flex flex-row items-center rounded-[6px] border px-1.5 py-px", TintClass(tone)), Children = [content] };

    /// <summary>A box tinted with a tone: text in the color, border at 45%, fill at 10% (web <c>Pill</c> / <c>Alert</c>).</summary>
    private static string TintClass(Tone tone) => tone switch
    {
        Tone.Red => "border-danger/45 bg-danger/10 text-danger",
        Tone.Orange => "border-warning/45 bg-warning/10 text-warning",
        Tone.Green => "border-success/45 bg-success/10 text-success",
        Tone.Accent => "border-accent/45 bg-accent/10 text-accent",
        Tone.Neutral => "border-secondary/45 bg-secondary/10 text-secondary",
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };

    // ---------- tabs ----------

    private Node TabButton(TrayTab tab, bool selected)
    {
        var text = Loc.T(TrayPanelLogic.TabKey(tab));
        var button = Clickable(
            Ui.Text(text, 12.5, selected ? Ink.Foreground : Ink.Secondary, selected ? Weight.Medium : Weight.Normal),
            () => TabChanged?.Invoke(tab), text, Ui.Join("flex h-7 items-center rounded-[7px] px-2.5", selected ? "bg-surface-muted" : null));
        button.Key = tab.ToString();
        return button;
    }

    // ---------- body: stopped ----------

    private Node Stopped() => new Div
    {
        Class = "flex flex-col items-center gap-2 py-6",
        Children =
        [
            Ui.Text(Loc.T("tray.status.stopped"), 13, weight: Weight.Medium),
            Ui.Text(Loc.T("tray.stoppedHint"), 12, Ink.Secondary, wrap: true, cls: "max-w-[260px] text-center"),
            Clickable(
                Ui.Row(6, Ui.Icon(LucideIconKind.Play, 14), Ui.Text(Loc.T("shell.startService"), 13, Ink.Inherit, Weight.Medium)),
                () => Fire(TrayCommand.Start), Loc.T("shell.startService"), "mt-1 flex h-8 items-center rounded-[8px] bg-accent px-3 text-accent-foreground"),
        ],
    };

    // ---------- body: overview ----------

    private Node? Alerts()
    {
        var alerts = TrayPanelLogic.Alerts(Prefs, Data, (k, a) => Loc.T(k, a));
        return alerts.Count == 0 ? null : Ui.Stack(6, [.. alerts.Select(Alert)]);
    }

    private Node Alert(TrayAlert a)
    {
        var cls = Ui.Join("flex w-full flex-row items-center gap-1.5 rounded-[8px] border px-2.5 py-1.5", TintClass(a.Critical ? Tone.Red : Tone.Orange));
        Node line = new Fragment
        {
            Children =
            [
                Ui.Icon(LucideIconKind.TriangleAlert, 14),
                Ui.Text(a.Text, 12.5, Ink.Inherit, cls: "min-w-0 flex-1 text-left"),
                a.OpensQuota ? Ui.Icon(LucideIconKind.ChevronRight, 14) : null,
            ],
        };
        var box = a.OpensQuota ? Clickable(line, () => TabChanged?.Invoke(TrayTab.Quota), a.Text, cls) : new Div { Class = cls, Children = [line] };
        box.Key = a.Text;
        return box;
    }

    private Node? Usage()
    {
        if (!TrayPanelLogic.HasUsage(Prefs)) return null;
        var ago = TrayMath.UpdatedAgo(Data.UpdatedAt, Input.Now, Loc.T("tray.justNow"));
        var head = new Div
        {
            Class = "flex flex-row items-center",
            Children =
            [
                Ui.Text(Loc.T("tray.today"), 13, Ink.Secondary, cls: "min-w-0 flex-1"),
                ago is null ? null : Ui.Text(Loc.T("tray.updated", ("time", ago)), 12, Ink.Muted, cls: "mx-2"),
                IconButton(LucideIconKind.RefreshCw, Loc.T("common.refresh"), () => RefreshRequested?.Invoke(), glyph: 14),
            ],
        };
        if (Data.Summary is not { } s)
            return Ui.Stack(12, head, Data.Error ? Ui.Text(Loc.T("tray.loadFailed"), 12, Ink.Danger) : Ui.Loading());
        var tiles = TrayPanelLogic.Tiles(Prefs, s);
        return Ui.Stack(12,
            head,
            tiles.Count > 0 ? Tiles(tiles) : null,
            On(TraySection.Chart) ? HourlyChart() : null,
            TrayPanelLogic.HasChips(Prefs)
                ? Ui.Wrap(6, 6, [.. TrayPanelLogic.Chips(Prefs, Data, LocalTime.At(Input.Now, Input.Zone), k => Loc.T(k)).Select(Chip)])
                : null);
    }

    // Hairlines between the tiles: a 1px gap over a border-colored, rounded, clipped box.
    private static Node Tiles(List<(string LabelKey, string Value)> tiles) => new Div
    {
        Class = "flex flex-row gap-px overflow-hidden rounded-[10px] bg-border",
        Children =
        [
            .. tiles.Select(t => new Div
            {
                Key = t.LabelKey,
                Class = "flex min-w-0 flex-1 basis-0 flex-col gap-0.5 bg-surface-muted px-3 py-2.5",
                Children = [Ui.Text(Loc.T(t.LabelKey), 12, Ink.Secondary), Ui.Tip(t.Value, Ui.Text(t.Value, 20, weight: Weight.SemiBold, cls: "leading-[25px]"))],
            }),
        ],
    };

    private Node HourlyChart()
    {
        var now = LocalTime.At(Input.Now, Input.Zone);
        var bars = TrayMath.HourlyRequests(Data.Hourly, now);
        var peak = Math.Max(1, bars.Count == 0 ? 1 : bars.Max(b => b.Value));
        var hour = now.Now.Hour;
        return new Div
        {
            Class = "kit-tip-columns flex h-16 flex-row gap-[3px]",
            Role = Role.Image,
            AriaLabel = Loc.T("tray.chartLabel"),
            Children = [.. bars.Select((b, h) => Bar(b.Value, h))],
        };

        // The whole column takes the pointer, so a low bar's hour is as easy to read as a high one's.
        Node Bar(long value, int h) => new Tooltip
        {
            Key = h.ToString(CultureInfo.InvariantCulture),
            Content = Loc.T("tray.hourBar", ("hour", $"{h:00}:00"), ("count", value)),
            DelayMs = 100,
            Children =
            [
                new Div
                {
                    Class = "flex w-full flex-col justify-end",
                    Children =
                    [
                        new Div
                        {
                            Class = Ui.Join("w-full rounded-[2px]", h == hour ? "bg-accent" : value > 0 ? "bg-foreground/32" : "bg-border", h > hour ? "opacity-50" : null),
                            Style = $"height:{KitStyle.Px(TrayPanelLogic.BarHeight(value, peak))}",
                        },
                    ],
                },
            ],
        };
    }

    private static Node Chip(TrayChip chip)
    {
        var box = new Div
        {
            Key = chip.Label,
            Class = "flex min-w-0 flex-row items-center gap-1.5 rounded-[7px] border border-border px-2 py-0.5",
            Children =
            [
                Ui.Text(chip.Label, 12, Ink.Secondary),
                Ui.Row(4,
                    chip.Up is { } up ? Ui.Icon(up ? LucideIconKind.ArrowUpRight : LucideIconKind.ArrowDownRight, 12) : null,
                    Ui.Text(chip.Value, 12, weight: Weight.Medium, cls: "max-w-[170px]"),
                    chip.Share is { } share ? Ui.Text("· " + share, 12, weight: Weight.Medium, cls: "shrink-0") : null),
            ],
        };
        return Ui.Tip(chip.Tooltip, box);
    }

    // ---------- quota ----------

    private static Node TopRule(Node content) => new Div { Class = "border-t border-border pt-3", Children = [content] };

    /// <summary>The overview's teaser: the few windows closest to running out; the Quota tab has everything.</summary>
    private Node? QuotaSummary()
    {
        if (Data.Plans.Count == 0) return Data.HasSubscriptions ? TopRule(Ui.Text(Loc.T("tray.quotaPending"), 12, Ink.Muted)) : null;
        var rows = TrayMath.TightestRows(Data.Plans, 3);
        var more = TrayPanelLogic.RowCount(Data.Plans) > rows.Count;
        return TopRule(Ui.Stack(8,
        [
            Ui.Split(
                Ui.Text(Loc.T("tray.quotaTightest"), 12, Ink.Secondary),
                more ? Clickable(Ui.Row(2, Ui.Text(Loc.T("tray.viewAll"), 12, Ink.Secondary), Ui.Icon(LucideIconKind.ChevronRight, 12, Ink.Secondary)), () => TabChanged?.Invoke(TrayTab.Quota), null) : null),
            .. rows.Select((r, i) => (Node?)new Div
            {
                Key = i.ToString(CultureInfo.InvariantCulture),
                Class = "grid grid-cols-[minmax(0,1fr)_64px_40px_60px] items-center gap-2",
                Children =
                [
                    Ui.Row(6, BrandIcon.Provider(r.Plan.ProviderName, r.Plan.ProviderIcon, 14), Ui.Text(r.Plan.ProviderName, 12.5, weight: Weight.Medium), Ui.Text(TrayMath.RowName(r.Row), 12.5, Ink.Secondary)),
                    .. Cells(r.Row),
                ],
            }),
        ]));
    }

    private Node? QuotaBlock()
    {
        if (Data.Plans.Count == 0 && !Data.HasSubscriptions) return null;
        return Ui.Stack(8,
        [
            new Div
            {
                Class = "grid grid-cols-[minmax(0,1fr)_48px_72px] items-center gap-2",
                Children =
                [
                    Ui.Text(Loc.T("tray.quota"), 12, Ink.Secondary),
                    Ui.Text(Loc.T("tray.quotaRemaining"), 12, Ink.Secondary, cls: "text-right"),
                    Ui.Text(Loc.T("tray.quotaReset"), 12, Ink.Secondary, cls: "text-right"),
                ],
            },
            Data.Plans.Count == 0 ? Ui.Text(Loc.T("tray.quotaPending"), 12, Ink.Muted) : null,
            .. Data.Plans.Select((plan, i) => (Node?)new Div
            {
                Key = i.ToString(CultureInfo.InvariantCulture),
                Class = "flex flex-col gap-1",
                Children =
                [
                    Ui.Row(8,
                        BrandIcon.Provider(plan.ProviderName, plan.ProviderIcon, 16),
                        Ui.Text(plan.ProviderName, 13, weight: Weight.Medium),
                        TrayPanelLogic.ShowAccount(Data.Plans, plan) ? Ui.Text(plan.AccountName, 12, Ink.Muted) : null),
                    .. plan.Rows.Select((row, j) => new Div
                    {
                        Key = j.ToString(CultureInfo.InvariantCulture),
                        Class = "ml-6 grid grid-cols-[52px_minmax(0,1fr)_48px_72px] items-center gap-2",
                        Children = [Ui.Tip(TrayMath.RowName(row), Ui.Text(TrayMath.RowName(row), 12.5, Ink.Secondary)), .. Cells(row)],
                    }),
                ],
            }),
        ]);
    }

    /// <summary>Meter, remaining share and reset time of one row: three cells of the caller's grid (a balance's amount takes the last two).</summary>
    private IEnumerable<Node> Cells(TrayQuotaRow row)
    {
        yield return row.Remaining is { } remaining
            ? new Div
            {
                Class = "h-1.5 overflow-hidden rounded-[3px] bg-surface-muted",
                Children =
                [
                    new Div
                    {
                        Class = Ui.Join("h-full rounded-[3px]", TrayMath.Tone(remaining) switch
                        {
                            QuotaTone.Red => "bg-danger",
                            QuotaTone.Orange => "bg-warning",
                            _ => "bg-success",
                        }),
                        Style = string.Create(CultureInfo.InvariantCulture, $"width:{Math.Clamp(remaining, 0, 100):0.##}%"),
                    },
                ],
            }
            : new Div();
        if (row.Amount is { } amount)
        {
            yield return Ui.Text(QuotaText.FormatAmount(amount.Value, amount.Unit), 12.5, weight: Weight.Medium, cls: "col-span-2 text-right");
            yield break;
        }
        yield return Ui.Text(row.Remaining is { } r ? TrayMath.Percent(r) : StatsFormat.Dash, 12.5, weight: Weight.Medium, cls: "text-right");
        yield return Ui.Text(TrayMath.ResetsIn(row.ResetsAt, Input.Now) ?? StatsFormat.Dash, 12.5, Ink.Secondary, cls: "text-right");
    }

    // ---------- clients ----------

    private Node? ClientsBlock(bool disabled)
    {
        var clients = Data.Clients.Where(c => c.Enabled).ToList();
        if (clients.Count == 0) return null;
        return Ui.Stack(4, [Ui.Text(Loc.T("tray.clients"), 12, Ink.Secondary, cls: "mb-0.5"), .. clients.Select(c => (Node?)ClientRow(c, disabled))]);
    }

    private ElementNode ClientRow(ClientInfoDto c, bool disabled)
    {
        const string Row = "-mx-2 flex h-8 flex-row items-center rounded-[8px] px-2";
        Node line = new Fragment
        {
            Children =
            [
                BrandCatalog.Client(c.Kind) is null ? null : new Div { Class = "mr-2 flex shrink-0", Children = [BrandIcon.Client(c.Kind, 16, glyph: true)] },
                Ui.Text(c.Name, 13, cls: "min-w-0 flex-1 text-left"),
                Ui.Text(TrayPanelLogic.ProviderName(Data.Providers, c.ProviderId, Loc.T("tray.unbound")), 12, Ink.Secondary, cls: "ml-2 max-w-[150px]"),
                SwitchClient is null ? null : Ui.Icon(LucideIconKind.ChevronsUpDown, 14, Ink.Muted, "ml-2"),
            ],
        };
        var row = SwitchClient is null
            ? new Div { Class = Row, Children = [line] }
            : Clickable(line, () => SwitchClient?.Invoke(c), Loc.T("tray.switchProvider", ("client", c.Name)), Ui.Join(Row, "hover:bg-surface-muted"), !disabled);
        row.Key = c.Kind;
        return row;
    }

    // ---------- footer ----------

    private IEnumerable<Node?> Footer(bool busy) =>
    [
        .. State.Running
            ? new[]
            {
                IconButton(LucideIconKind.RotateCcw, Loc.T("tray.restart"), () => Fire(TrayCommand.Restart), !busy, cls: "mr-1"),
                IconButton(LucideIconKind.Ban, Loc.T("tray.stop"), () => Fire(TrayCommand.Stop), !busy),
            }
            : [IconButton(LucideIconKind.Play, Loc.T("shell.startService"), () => Fire(TrayCommand.Start), !busy)],
        new Div { Class = "flex-1" },
        Clickable(Ui.Text(Loc.T("tray.quit"), 13, Ink.Secondary), () => Fire(TrayCommand.Quit), Loc.T("tray.quit"), "mr-1 flex h-8 items-center rounded-[8px] px-2.5 hover:bg-surface-muted"),
        Clickable(
            Ui.Row(6, Ui.Text(Loc.T("tray.open"), 13, weight: Weight.Medium), Ui.Icon(LucideIconKind.ArrowUpRight, 14)),
            () => Fire(TrayCommand.Open), Loc.T("tray.open"), "flex h-8 items-center rounded-[8px] border border-border-strong px-3 hover:bg-surface-muted"),
    ];

    // ---------- small pieces (a compact menu-bar surface with sizes of its own, which Arc's controls do not come in) ----------

    /// <summary>A clickable area; the default cursor, like the web's <c>cursor-default</c> (a menu-bar surface, not a page).</summary>
    private static ElementNode Clickable(Node content, Action onClick, string? label, string? cls = null, bool enabled = true) => new AwAUI.UI.Button
    {
        Class = Ui.Join(
            "m-0 cursor-default p-0 text-inherit outline-none focus-visible:ring-2 focus-visible:ring-focus-ring",
            cls?.Contains("border", StringComparison.Ordinal) == true ? null : "border-0",
            cls?.Split(' ').Any(c => c.StartsWith("bg-", StringComparison.Ordinal)) == true ? null : "bg-transparent",
            cls, enabled ? null : "opacity-40"),
        AriaLabel = label,
        Disabled = !enabled,
        OnClick = _ => onClick(),
        Children = [content],
    };

    /// <summary>The 32px square icon button (web <c>IconButton</c>: 8px radius, secondary glyph).</summary>
    private static Node IconButton(LucideIconKind icon, string label, Action onClick, bool enabled = true, double glyph = 16, string? cls = null)
        => Ui.Tip(label, Clickable(Ui.Icon(icon, glyph, Ink.Secondary), onClick, label, Ui.Join("flex size-8 shrink-0 items-center justify-center rounded-[8px] hover:bg-surface-muted", cls), enabled));
}
