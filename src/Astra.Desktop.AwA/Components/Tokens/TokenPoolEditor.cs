using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Tokens;

namespace Astra.Desktop.Components.Tokens;

/// <summary>What the pool editor reads from the app: the providers, the saved pool's live health, accounts and the health wording.</summary>
/// <param name="Providers">Every provider (disabled ones included, so a disabled member still shows).</param>
/// <param name="Health">Live health of the saved pool's members, by provider id.</param>
/// <param name="Accounts">The accounts query of an account-based provider.</param>
/// <param name="HealthText">The health badge text for a state and its "until" instant.</param>
public sealed record PoolEditorContext(
    IReadOnlyList<ProviderDto> Providers,
    IReadOnlyDictionary<string, PoolMemberHealthDto> Health,
    Func<string, Query<List<ProviderAccountDto>>> Accounts,
    Func<string, DateTimeOffset?, string> HealthText);

/// <summary>
/// The provider pool of a token's direct calls (web <c>TokenPoolEditor</c>): strategy, members in order (drag a grip, or Alt / Ctrl + arrow on it, to
/// reorder), their weight / tier / account and live health, the expected traffic share, sticky sessions and failover. One member is a plain direct
/// provider. The logic (drafts, shares, tones) is <see cref="PoolDrafts"/>; the form that shows it holds the draft.
/// </summary>
public sealed partial class TokenPoolEditor : View
{
    // The web's share colors: the accent, then success, warning and three fixed hues.
    private static readonly string[] ShareColors = ["var(--arc-accent)", "#34c759", "#ff9f0a", "#af52de", "#5ac8fa", "#ff2d55"];

    private readonly AwAUI.UI.Ref<Element> _list = new();
    private Drag? _drag;

    /// <summary>The pool as edited so far.</summary>
    public PoolDraft? Draft { get; set; }

    /// <summary>What it reads from the app.</summary>
    public PoolEditorContext? Context { get; set; }

    /// <summary>Raised with the new pool after each edit.</summary>
    public Action<PoolDraft>? Changed { get; set; }

    /// <summary>Told when a drag starts and ends: Escape ends the drag meanwhile, not the sheet around the editor.</summary>
    public Action<bool>? Dragging { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (Draft is not { } draft || Context is not { } context) return new Fragment();
        var pooled = draft.Members.Count > 1;
        var addable = context.Providers.Where(p => p.Enabled && draft.Members.All(m => m.ProviderId != p.Id)).ToList();
        var noModels = draft.Members.Select(m => Provider(m.ProviderId)).Where(p => p is { ModelCount: 0 }).Select(p => p!.Name).ToList();
        return Ui.Stack(12,
            pooled
                ? Ui.Stack(6,
                    Ui.Segmented(PoolStrategies.All.Select(s => (s, Loc.T(PoolStrategies.NameKey(s)))), draft.Strategy, s => Changed?.Invoke(draft with { Strategy = s }), Loc.T("tokens.pool.strategy"), fullWidth: true),
                    Ui.Note(Loc.T(PoolStrategies.HintKey(draft.Strategy)), Ink.Secondary))
                : null,
            draft.Members.Count == 0 ? Ui.Note(Loc.T("tokens.pool.empty")) : Members(draft, context, pooled),
            // Picking one adds it and leaves the select empty again.
            addable.Count == 0 ? null : new Div
            {
                Key = "add-" + draft.Members.Count.ToString(CultureInfo.InvariantCulture),
                Children = [Ui.Choice(addable.Select(p => (p.Id, p.Name)), null, id => Changed?.Invoke(draft with { Members = [.. draft.Members, new PoolDraftMember(id, null, 1, 1)] }), null, Loc.T("tokens.pool.add"), Loc.T("tokens.pool.add"))],
            },
            noModels.Count == 0 ? null : Ui.Note(Loc.T("tokens.pool.noModels", ("providers", string.Join(", ", noModels))), Ink.Warning),
            pooled ? Shares(draft) : null,
            pooled ? Toggles(draft) : null);
    }

    private ProviderDto? Provider(string id) => Context?.Providers.FirstOrDefault(p => p.Id == id);

    private string NameOf(string id) => Provider(id)?.Name ?? id;

    // ---------- members ----------

    private Node Members(PoolDraft draft, PoolEditorContext context, bool pooled) => new Div
    {
        Ref = _list,
        Role = Role.List,
        AriaLabel = Loc.T("tokens.pool.title"),
        Class = "min-w-0 overflow-hidden rounded-[10px] border border-border-subtle",
        Children = [.. draft.Members.Select((m, i) => Member(draft, context, m, i, pooled))],
    };

    private Node Member(PoolDraft draft, PoolEditorContext context, PoolDraftMember member, int index, bool pooled)
    {
        var provider = Provider(member.ProviderId);
        var name = NameOf(member.ProviderId);
        var live = context.Health.GetValueOrDefault(member.ProviderId);
        var health = PoolDrafts.EffectiveState(provider, live);
        void Set(PoolDraftMember next) => Changed?.Invoke(draft with { Members = [.. draft.Members.Select(m => m.ProviderId == next.ProviderId ? next : m)] });
        return new Div
        {
            Key = member.ProviderId,
            Role = Role.ListItem,
            Class = Ui.Join("flex min-w-0 flex-row flex-wrap items-center gap-x-2 gap-y-1.5 px-2.5 py-2", index > 0 ? "border-t border-border-subtle" : null, _drag?.From == index ? "relative z-10 bg-surface-raised shadow-raised" : null),
            Style = _drag is { } drag && drag.ShiftOf(index) is var shift and not 0 ? $"transform:translateY({KitStyle.Px(shift)})" : null,
            Children =
            [
                Grip(index, name),
                provider is null ? null : BrandIcon.Provider(provider.Name, provider.Icon, 20),
                new Div
                {
                    Class = "flex min-w-0 flex-1 flex-row items-center gap-2",
                    Children =
                    [
                        Ui.Text(name, weight: Weight.Medium),
                        !pooled || draft.Strategy != PoolStrategies.Failover ? null
                            : index == 0 ? Ui.Badge(Loc.T("tokens.pool.primary"), Tone.Accent) : Ui.Badge(Loc.T("tokens.pool.backup", ("n", index))),
                        health is null ? null : Ui.Badge(context.HealthText(health, live?.Until), TokenViews.ToTone(PoolDrafts.ToneOf(health))),
                    ],
                },
                pooled && draft.Strategy is PoolStrategies.Weighted or PoolStrategies.Tiered
                    ? Small(84, Loc.T("tokens.pool.weight"), member.Weight, null, v => Set(member with { Weight = Math.Max(1, v) }))
                    : null,
                pooled && draft.Strategy == PoolStrategies.Tiered
                    ? Ui.Choice(Tiers.Select(n => (n, Loc.T("tokens.pool.tierN", ("n", n)))), member.Tier.ToString(CultureInfo.InvariantCulture),
                        v => Set(member with { Tier = int.Parse(v, CultureInfo.InvariantCulture) }), 96, Loc.T("tokens.pool.tier"))
                    : null,
                // The account of a subscription or plugin sign-in: "default" or one of them.
                provider is not null && PoolDrafts.IsAccountBased(provider.AuthScheme)
                    ? new QueryHost<List<ProviderAccountDto>>
                    {
                        Query = context.Accounts(provider.Id),
                        Content = q => Ui.Choice([("", Loc.T("clients.accountDefault")), .. (q.Data ?? []).Select(a => (a.Id, a.DisplayName.Length > 0 ? a.DisplayName : a.Id))],
                            member.AccountId ?? "", v => Set(member with { AccountId = v.Length == 0 ? null : v }), 150, Loc.T("tokens.directAccount")),
                    }
                    : null,
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("tokens.pool.remove", ("provider", name)), () => Changed?.Invoke(draft with { Members = [.. draft.Members.Where(m => m.ProviderId != member.ProviderId)] })),
            ],
        };
    }

    private static readonly string[] Tiers = ["1", "2", "3"];

    private static Node Small(double width, string name, int value, int? max, Action<int> changed) => Ui.Sized(width, new NumberField
    {
        Value = value, Min = 1, Max = max, Step = 1, Precision = 0, Size = ControlSize.Small, AllowNegative = false, Rest = Ui.Named(name), ValueChanged = v => changed((int)v),
    });

    // ---------- reordering ----------

    /// <summary>A row being dragged by its grip: where it was, how far it moved, the rows' tops and heights at the start.</summary>
    private sealed record Drag(long Pointer, int From, double StartY, double Offset, IReadOnlyList<(double Top, double Height)> Rows)
    {
        /// <summary>Where the row would land: once its leading edge is past the middle of a neighbour it takes its place.</summary>
        public int To
        {
            get
            {
                var top = Rows[From].Top + Offset;
                var bottom = top + Rows[From].Height;
                var to = From;
                while (to > 0 && top < Rows[to - 1].Top + Rows[to - 1].Height / 2) to--;
                while (to < Rows.Count - 1 && bottom > Rows[to + 1].Top + Rows[to + 1].Height / 2) to++;
                return to;
            }
        }

        /// <summary>How far row <paramref name="index"/> is drawn from its place.</summary>
        public double ShiftOf(int index) => index == From ? Offset
            : index > From && index <= To ? -Rows[From].Height
            : index < From && index >= To ? Rows[From].Height
            : 0;
    }

    private Node Grip(int index, string name)
    {
        return new Div
        {
            TabIndex = 0,
            Role = Role.Button,
            AriaLabel = Loc.T("tokens.pool.title") + " · " + name,
            Class = "flex size-4 shrink-0 cursor-grab touch-none items-center justify-center rounded-[4px] text-muted outline-none hover:text-foreground focus-visible:ring-2 focus-visible:ring-focus-ring active:cursor-grabbing",
            OnPointerDown = e =>
            {
                if (e.Button != AwAUI.Platform.PointerButtons.Left || _list.Current is not { } list) return;
                if (e.CurrentTarget is not Element grip) return;
                grip.SetPointerCapture(e.PointerId);
                grip.Focus();   // for Escape
                Dragging?.Invoke(true);
                _drag = new Drag(e.PointerId, index, e.Position.Y, 0, [.. list.Children.Select(r => r.GetBoundingClientRect()).Select(b => ((double)b.Y, (double)b.Height))]);
                Refresh();
            },
            OnPointerMove = e =>
            {
                if (_drag is not { } drag || drag.Pointer != e.PointerId) return;
                // Within the list's box: the row does not leave it.
                var row = drag.Rows[drag.From];
                var offset = Math.Clamp(e.Position.Y - drag.StartY, drag.Rows[0].Top - row.Top, drag.Rows[^1].Top + drag.Rows[^1].Height - row.Top - row.Height);
                _drag = drag with { Offset = offset };
                Refresh();
            },
            OnPointerUp = e =>
            {
                if (_drag is not { } drag || drag.Pointer != e.PointerId) return;
                EndDrag();
                Move(drag.From, drag.To);
            },
            OnPointerCancel = _ => EndDrag(),
            OnKeyDown = e =>
            {
                if (e.Key == "Escape" && _drag is not null)
                {
                    e.PreventDefault();
                    EndDrag();
                    return;
                }
                var step = e.Key switch { "ArrowUp" => -1, "ArrowDown" => 1, _ => 0 };
                if (step == 0 || (e.Modifiers & (AwAUI.Platform.KeyModifiers.Alt | AwAUI.Platform.KeyModifiers.Control)) == 0) return;
                e.PreventDefault();
                Move(index, index + step);
            },
            Children = [Ui.Icon(LucideIconKind.GripVertical, 14)],
        };
    }

    private void EndDrag()
    {
        _drag = null;
        Dragging?.Invoke(false);
        Refresh();
    }

    private void Move(int from, int to)
    {
        if (Draft is not { } draft || from == to || to < 0 || to >= draft.Members.Count) return;
        var members = draft.Members.ToList();
        var moved = members[from];
        members.RemoveAt(from);
        members.Insert(to, moved);
        Changed?.Invoke(draft with { Members = members });
    }

    // ---------- expected share, sticky, failover ----------

    private Node Shares(PoolDraft draft)
    {
        var shares = PoolDrafts.ExpectedShares(draft);
        return Ui.Stack(6,
            Ui.Split(Ui.Text(Loc.T("tokens.pool.share"), 12, Ink.Secondary, Weight.Medium), Ui.Text(Loc.T("tokens.pool.shareHint"), 12, Ink.Muted)),
            new Div
            {
                Class = "flex h-2 min-w-0 flex-row gap-0.5 overflow-hidden rounded-[4px] bg-surface-muted",
                Children =
                [
                    .. draft.Members.Select((m, i) => (m, i)).Where(x => shares[x.i] > 0)
                        .Select(x => new Div { Key = x.m.ProviderId, Class = "h-full min-w-0 rounded-[2px]", Style = FormattableString.Invariant($"flex:{shares[x.i]:0.####} 1 0;background:{Color(x.i)}") }),
                ],
            },
            Ui.Wrap(12, 4,
            [
                .. draft.Members.Select((m, i) => new Div
                {
                    Key = m.ProviderId,
                    Class = "flex min-w-0 flex-row items-center gap-1.5",
                    Children =
                    [
                        new Div { Class = "size-2 shrink-0 rounded-[2px]", Style = "background:" + Color(i) },
                        Ui.Text(NameOf(m.ProviderId), 12, Ink.Secondary),
                        Ui.Text(Math.Round(shares[i] * 100, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%", 12, weight: Weight.SemiBold, cls: "tabular-nums"),
                        shares[i] == 0 ? Ui.Text(Loc.T("tokens.pool.standby"), 12, Ink.Muted) : null,
                    ],
                }),
            ]));
    }

    private static string Color(int index) => ShareColors[index % ShareColors.Length];

    private Node Toggles(PoolDraft draft)
    {
        static Node Line(string label, string hint, bool on, Action<bool> changed)
            => Ui.Split(Ui.Stack(2, Ui.Text(label), Ui.Note(hint)), Ui.Toggle(on, changed, label), 12, top: true);
        return Ui.Stack(8,
            Line(Loc.T("tokens.pool.sticky"), Loc.T("tokens.pool.stickyHint"), draft.Sticky == "session", on => Changed?.Invoke(draft with { Sticky = on ? "session" : "off" })),
            Line(Loc.T("tokens.pool.failover"), Loc.T("tokens.pool.failoverHint"), draft.Failover, on => Changed?.Invoke(draft with { Failover = on })),
            draft.Failover
                ? Ui.Split(Ui.Text(Loc.T("tokens.pool.maxAttempts")), Small(84, Loc.T("tokens.pool.maxAttempts"), draft.MaxAttempts, 5, v => Changed?.Invoke(draft with { MaxAttempts = v })))
                : null);
    }
}
