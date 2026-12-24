using Astra.Api.Contracts;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// The master side of the Clients page in the desktop's compact layout: a 228 px card that fills the page's height — a search field and an All / Enabled /
/// Needs-attention filter on top, then single-line 30 px rows in their own scroll area, grouped by install state in the catalog order. A row shows the
/// client's mark, name, version (or "↑ latest" when an update is available) and one trailing mark: a spinner while an install runs, an orange dot when
/// drifted, shadowed or unreadable, a check when enabled. The "not detected" group starts folded (<see cref="ClientsLogic.IsCollapsible"/>); a search or
/// a filter shows every match unfolded.
/// </summary>
public sealed partial class ClientListView : View
{
    // The folding groups the user opened.
    private readonly HashSet<ClientGroup> _open = [];
    private ClientFilter _filter = ClientFilter.All;
    private string _query = "";

    /// <summary>The clients; null while loading.</summary>
    public IReadOnlyList<ClientInfoDto>? Clients { get; set; }

    /// <summary>Nothing has arrived yet.</summary>
    public bool Loading { get; set; }

    /// <summary>The kind highlighted.</summary>
    public string Selected { get; set; } = "";

    /// <summary>A row was picked.</summary>
    public Action<string>? OnSelect { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var all = Clients ?? [];
        (string, string) Filter(ClientFilter filter, string key, Func<ClientInfoDto, bool> matches) => (filter.ToString(), Loc.T(key, ("count", all.Count(matches))));
        return new Div
        {
            Class = Ui.CardClass + " flex w-[228px] shrink-0 flex-col self-stretch",
            Children =
            [
                new Div
                {
                    Class = "flex shrink-0 flex-col gap-1.5 px-2 pb-1.5 pt-2",
                    Children =
                    [
                        Ui.Search(_query, text =>
                        {
                            _query = text;
                            Refresh();
                        }, null, Loc.T("clients.search")),
                        Ui.Segmented(
                            [
                                Filter(ClientFilter.All, "clients.filter.all", c => ClientsLogic.GroupOf(c) == ClientGroup.Installed),
                                Filter(ClientFilter.Enabled, "clients.filter.enabled", c => c.Enabled),
                                Filter(ClientFilter.Attention, "clients.filter.attention", ClientsLogic.NeedsAttention),
                            ], _filter.ToString(), value =>
                            {
                                _filter = Enum.Parse<ClientFilter>(value);
                                Refresh();
                            }, Loc.T("clients.filter.label"), fullWidth: true),
                    ],
                },
                new Div { Class = "h-px shrink-0 bg-border-subtle" },
                new Div { Class = "flex min-h-0 flex-1 flex-col overflow-y-auto overflow-x-hidden pb-1.5 pt-0.5", Children = [.. Rows()] },
            ],
        };
    }

    private IEnumerable<Node> Rows()
    {
        if (Loading) yield return new Div { Class = "p-2", Children = [Ui.Loading(6)] };
        var narrowed = _filter != ClientFilter.All || _query.Trim().Length > 0;
        var shown = 0;
        foreach (var group in ClientsLogic.Groups(Clients))
        {
            var items = group.Items.Where(c => ClientsLogic.Matches(c, _filter, _query)).ToList();
            if (items.Count == 0) continue;
            shown += items.Count;
            var title = Loc.T(group.TitleKey) + " · " + items.Count;
            var expanded = narrowed || ClientsLogic.IsExpanded(group, Selected, _open);
            yield return ClientsLogic.IsCollapsible(group.Group) && !narrowed ? Fold(group.Group, title, expanded) : new Div
            {
                Key = "group-" + group.Group, Class = "shrink-0 px-3.5 pb-[3px] pt-2", Children = [Ui.Text(title, 11, Ink.Muted, Weight.Medium)],
            };
            if (!expanded) continue;
            foreach (var client in items) yield return Item(client);
        }
        if (!Loading && Clients is { Count: > 0 } && shown == 0) yield return new Div { Class = "px-3.5 py-3", Children = [Ui.Text(Loc.T("clients.filter.empty"), 12, Ink.Muted)] };
    }

    /// <summary>The heading of a folding group: a press opens or closes it.</summary>
    private Div Fold(ClientGroup group, string title, bool expanded) => new()
    {
        Key = "group-" + group,
        Class = "mx-1 shrink-0",
        Children =
        [
            Ui.Pressable(Ui.Row(4, Ui.Icon(expanded ? LucideIconKind.ChevronDown : LucideIconKind.ChevronRight, 12, Ink.Muted), Ui.Text(title, 11, Ink.Muted, Weight.Medium)), () =>
            {
                if (!_open.Remove(group)) _open.Add(group);
                Refresh();
            }, "rounded-control px-2.5 pb-1 pt-[7px] hover:bg-surface-muted", Loc.T(expanded ? "clients.group.collapse" : "clients.group.expand", ("group", title))),
        ],
    };

    private Div Item(ClientInfoDto client)
    {
        var active = client.Kind == Selected;
        var name = ClientCatalog.Name(client.Kind, client.Name);
        var icon = BrandIcon.Client(client.Kind, 18, fallbackName: client.Name);
        return new Div
        {
            Key = client.Kind,
            Class = "mx-1.5 shrink-0",
            Children =
            [
                Ui.Pressable(new Div
                {
                    Class = "flex h-[30px] min-w-0 flex-row items-center gap-2 px-2",
                    Children =
                    [
                        ClientsLogic.GroupOf(client) != ClientGroup.Installed && !active ? new Div { Class = "shrink-0 opacity-60", Children = [icon] } : icon,
                        Ui.Grow(Ui.Text(name, 12.5, weight: active ? Weight.Medium : Weight.Normal)),
                        Version(client),
                        new Div { Class = "flex w-3.5 shrink-0 items-center justify-center", Children = [Mark(client, name)] },
                    ],
                }, () => OnSelect?.Invoke(client.Kind), active ? "rounded-control bg-accent/14" : "rounded-control hover:bg-surface-muted", name),
            ],
        };
    }

    private static Node? Version(ClientInfoDto client)
    {
        if (ClientsLogic.UpdateOf(client) is { } update) return Ui.Tip(Loc.T("clients.updateTo", ("version", update)), Ui.Text("↑ " + update, 11, Ink.Warning, cls: "max-w-[76px] shrink-0"));
        return ClientsLogic.VersionOf(client) is { } version ? Ui.Text(version, 11, Ink.Muted, cls: "max-w-[76px] shrink-0") : null;
    }

    // One trailing mark in a 14 px box, so names and versions line up.
    private static Node? Mark(ClientInfoDto client, string name)
    {
        if (client.Install?.Busy == true) return Ui.Spinner(12);
        if (client.Status == "drifted") return Ui.Tip(Loc.T("clients.drifted"), Ui.Dot(Tone.Orange));
        if (ClientsLogic.IsShadowed(client)) return Ui.Tip(Loc.T("clients.shadowedBadge"), Ui.Dot(Tone.Orange));
        if (client.Repairs is { Count: > 0 }) return Ui.Tip(Loc.T("clients.repair.title", ("name", name)), Ui.Dot(Tone.Orange));
        return client.Enabled ? new Div { AriaLabel = Loc.T("clients.enabled"), Class = "flex", Children = [Ui.Icon(LucideIconKind.Check, 13, Ink.Success, "[stroke-width:2.5]")] } : null;
    }
}
