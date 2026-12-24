using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.RoutingGroups;

namespace Astra.Desktop.Components.RoutingGroups;

/// <summary>
/// The add / edit sheet of a routing group (web <c>GroupSheet</c>): name, model id suffix (fixed once saved), routing and "stays", the members in order
/// (arrow buttons where the web drags) with a weight under the weight mode, a picker for each further model or group, and the switches. A refused save
/// lists every reason in the sheet.
/// </summary>
public sealed partial class RoutingGroupSheet : View
{
    private RoutingGroupDraft? _draft;
    private List<string> _problems = [];

    /// <summary>The groups' API.</summary>
    public RoutingGroupsApi Api { get; set; } = null!;

    /// <summary>The group to edit; null = a new one.</summary>
    public RoutingGroupDto? Existing { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var d = _draft ??= Existing is null ? new RoutingGroupDraft() : new RoutingGroupDraft(Existing);
        var models = Use(Api.Models).Data ?? [];
        var groups = Use(Api.Groups).Data ?? [];
        return new Sheet
        {
            Title = Existing is null ? Loc.T("routingGroups.addTitle") : Loc.T("routingGroups.editTitle", ("name", Existing.Name)),
            Width = 600,
            Body = Ui.Stack(16,
                Ui.Field(Loc.T("routingGroups.name"), Ui.TextBox(d.Name, v => { d.SetName(v); Refresh(); }, name: Loc.T("routingGroups.name"), placeholder: "Opus anywhere")),
                Ui.Field(Loc.T("routingGroups.slug"), Ui.TextBox(d.Slug, v =>
                    {
                        d.SlugTouched = true;
                        d.Slug = v;
                        Refresh();
                    }, mono: true, name: Loc.T("routingGroups.slug"), placeholder: "opus-anywhere", enabled: Existing is null),
                    Existing is null ? Loc.T("routingGroups.slugHint", ("model", "group/" + (d.Slug.Length > 0 ? d.Slug : "…"))) : Loc.T("routingGroups.slugLocked")),
                Ui.Field(Loc.T("routingGroups.modeLabel"),
                    Ui.Choice(RoutingGroupDraft.Modes.Select(m => (m, Loc.T("routingGroups.mode." + m))), d.Mode, v => { d.Mode = v; Refresh(); }, null, Loc.T("routingGroups.modeLabel")),
                    Loc.T("routingGroups.mode." + d.Mode + ".hint")),
                Ui.Field(Loc.T("routingGroups.staysLabel"),
                    Ui.Choice(RoutingGroupDraft.StaysOptions.Select(s => (s, Loc.T("routingGroups.stays." + s))), d.Stays, v => { d.Stays = v; Refresh(); }, null, Loc.T("routingGroups.staysLabel")),
                    Loc.T("routingGroups.stays." + d.Stays + ".hint")),
                Ui.Stack(8,
                    Ui.Text(Loc.T("routingGroups.membersTitle"), 12, Ink.Secondary, Weight.Medium),
                    Ui.Note(Loc.T("routingGroups.membersHint"), size: 11),
                    Members(d, models),
                    Pickers(d, models, groups)),
                Ui.Stack(6, Ui.LabeledToggle(d.Listed, v => { d.Listed = v; Refresh(); }, Loc.T("routingGroups.listed")), Ui.Note(Loc.T("routingGroups.listedHint"), size: 11)),
                Ui.LabeledToggle(d.Enabled, v => { d.Enabled = v; Refresh(); }, Loc.T("routingGroups.enabled")),
                _problems.Count == 0 ? null : Ui.Stack(6, Ui.Text(Loc.T("routingGroups.refused"), 12, Ink.Danger, Weight.Medium), Ui.Bullets(_problems, ink: Ink.Danger))),
            Footer = [Ui.CancelButton(), Ui.AsyncButton(Loc.T("common.save"), () => SaveAsync(d), ButtonVariant.Primary, enabled: d.IsValid, size: ControlSize.Medium)],
        };
    }

    private static string NameOf(RoutingGroupMemberDto m, List<RoutingModelDto> models) => !string.IsNullOrEmpty(m.Group)
        ? "group/" + m.Group
        : $"{models.FirstOrDefault(x => x.ProviderId == m.Provider && x.Id == m.Model)?.ProviderName ?? m.Provider} · {m.Model}";

    private Node Members(RoutingGroupDraft d, List<RoutingModelDto> models) => new Div
    {
        Class = "hairline overflow-hidden rounded-control border-[0.5px] border-border",
        Children = [d.Members.Count == 0 ? Ui.Pad(Ui.Note(Loc.T("routingGroups.noMembers")), 10, 8) : Ui.Divided(d.Members.Select((m, i) => MemberRow(d, m, i, NameOf(m, models))))],
    };

    private Node MemberRow(RoutingGroupDraft d, RoutingGroupMemberDto m, int at, string name) => new Div
    {
        Key = RoutingGroupDraft.KeyOf(m),
        Class = "px-2.5 py-1.5",
        Children =
        [
            Ui.Split(Ui.Text(name, 13), Ui.Row(6,
                d.Mode == "weight"
                    ? Ui.Number(m.Weight, v =>
                    {
                        d.Members[at] = m with { Weight = (int)Math.Clamp(v ?? 1, 1, 1000) };
                    }, 86, $"{name}: {Loc.T("routingGroups.weight")}", integer: true, min: 1, max: 1000)
                    : null,
                Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("routingGroups.moveUp"), () => Move(d, at, at - 1), enabled: at > 0),
                Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("routingGroups.moveDown"), () => Move(d, at, at + 1), enabled: at < d.Members.Count - 1),
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("routingGroups.remove", ("name", name)), () => { d.Members.RemoveAt(at); Refresh(); }))),
        ],
    };

    private void Move(RoutingGroupDraft d, int at, int to)
    {
        (d.Members[at], d.Members[to]) = (d.Members[to], d.Members[at]);
        Refresh();
    }

    // Each picker adds what is picked and shows its caption again.
    private Node Pickers(RoutingGroupDraft d, List<RoutingModelDto> models, List<RoutingGroupDto> groups)
    {
        var taken = d.Members.Select(RoutingGroupDraft.KeyOf).ToHashSet();
        var modelOptions = models.Where(m => !taken.Contains($"{m.ProviderId}/{m.Id}")).Select(m => ($"{m.ProviderId}/{m.Id}", $"{m.ProviderName} · {m.Id}")).ToList();
        var groupOptions = groups.Where(g => g.Id != Existing?.Id && !taken.Contains("group/" + g.Slug)).Select(g => (g.Slug, $"group/{g.Slug} · {g.Name}")).ToList();
        void Add(RoutingGroupMemberDto member)
        {
            d.Members.Add(member);
            Refresh();
        }
        return new Div
        {
            Class = "grid grid-cols-2 gap-2",
            Children =
            [
                new Div
                {
                    Class = "min-w-0",
                    Children =
                    [
                        Ui.Choice(modelOptions, null, key =>
                        {
                            if (models.FirstOrDefault(m => $"{m.ProviderId}/{m.Id}" == key) is { } picked) Add(new RoutingGroupMemberDto(picked.ProviderId, picked.Id, null, 1));
                        }, null, Loc.T("routingGroups.addModel"), Loc.T("routingGroups.addModel"), modelOptions.Count > 0),
                    ],
                },
                new Div
                {
                    Class = "min-w-0",
                    Children = [Ui.Choice(groupOptions, null, slug => Add(new RoutingGroupMemberDto(null, null, slug, 1)), null, Loc.T("routingGroups.addGroup"), Loc.T("routingGroups.addGroup"), groupOptions.Count > 0)],
                },
            ],
        };
    }

    private async Task SaveAsync(RoutingGroupDraft d)
    {
        _problems = [];
        Refresh();
        try
        {
            var body = d.ToBody();
            if (Existing is null) await Api.CreateAsync(body);
            else await Api.UpdateAsync(Existing.Id, body);
            CloseSheet();
        }
        catch (ApiException e)
        {
            _problems = RoutingGroupDraft.Explain(e);
            Refresh();
        }
    }
}
