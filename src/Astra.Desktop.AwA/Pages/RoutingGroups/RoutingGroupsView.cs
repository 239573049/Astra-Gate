using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Components.RoutingGroups;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.RoutingGroups;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.RoutingGroups;

/// <summary>
/// The Routing groups page's body (web <c>RoutingGroups</c>): a card per group — name, model id, mode, switches — over a line per member with its live state
/// (health, quota left, last use). The editor is a sheet.
/// </summary>
public sealed partial class RoutingGroupsView : PageView<RoutingGroupsPage>
{
    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Button(Loc.T("routingGroups.add"), () => Edit(null), ButtonVariant.Primary, LucideIconKind.Plus);

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "mx-auto flex w-full max-w-[1100px] min-w-0 flex-col gap-3",
        Children = [Ui.Text(Loc.T("routingGroups.intro"), 12, Ink.Secondary, wrap: true), Groups(Use(Page.Api.Groups), Use(Page.Api.Status).Data ?? [])],
    };

    private void Edit(RoutingGroupDto? group) => _ = Overlays.ShowAsync(() => new RoutingGroupSheet { Api = Page.Api, Existing = group });

    // A refusal here lists its reasons (a group another one contains cannot go), which the kit's Guard does not know.
    private async void Try(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (ApiException e)
        {
            Page.Feedback.Error(Loc.T("common.error"), string.Join('\n', RoutingGroupDraft.Explain(e)));
        }
    }

    private Node Groups(Query<List<RoutingGroupDto>> query, List<RoutingGroupStatusDto> status)
    {
        if (query.Data is not { } groups)
            return query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading(3);
        if (groups.Count == 0) return Ui.Card(Ui.Empty(Loc.T("routingGroups.empty"), Loc.T("routingGroups.emptyDetail"), LucideIconKind.Layers));
        return Ui.Stack(12, [.. groups.Select(Node? (g) => Group(g, status.FirstOrDefault(s => s.Id == g.Id)))]);
    }

    private static Tone HealthTone(string health) => health switch
    {
        "healthy" => Tone.Green,
        "cooling" or "open" or "half_open" => Tone.Orange,
        "group" => Tone.Neutral,
        _ => Tone.Red,
    };

    private Node Group(RoutingGroupDto g, RoutingGroupStatusDto? live)
    {
        var card = Ui.Card(Ui.Stack(10,
            Ui.Split(
                Ui.Stack(2,
                    Ui.Row(8,
                        Ui.Text(g.Name, 14, weight: Weight.Medium),
                        Ui.Badge(Loc.T("routingGroups.mode." + g.Mode), Tone.Accent),
                        g.Enabled ? null : Ui.Badge(Loc.T("routingGroups.disabled")),
                        g.Listed ? null : Ui.Badge(Loc.T("routingGroups.unlisted"))),
                    Ui.Selectable(g.ModelId, 12, Ink.Secondary, mono: true)),
                Ui.Row(8,
                    Ui.Toggle(g.Enabled, on => Try(() => Page.Api.UpdateAsync(g.Id, new RoutingGroupWrite(Enabled: on))), $"{g.Name}: {Loc.T("routingGroups.enabled")}"),
                    Ui.Menu(g.Name, LucideIconKind.Ellipsis,
                    [
                        new(Loc.T("common.edit"), LucideIconKind.Pencil, () => Edit(g)),
                        new(Loc.T("common.delete"), LucideIconKind.Trash2, () => Try(() => DeleteAsync(g)), Destructive: true, SeparatorBefore: true),
                    ])), 12, top: true),
            new Div
            {
                Class = "hairline overflow-hidden rounded-control border-[0.5px] border-border",
                Children = [Ui.Divided(g.Members.Select((m, i) => MemberLine(g, m, i, live?.Members.FirstOrDefault(s => s.Key == RoutingGroupDraft.KeyOf(m)))))],
            },
            live is { LastReason: { Length: > 0 } reason, LastDecisionAt: { } at }
                ? Ui.Text(Loc.T("routingGroups.lastDecision", ("reason", RoutingGroupDraft.ReasonText(reason)), ("time", SettingsFormat.DateTime(at, Loc.Language))), 11, Ink.Muted, wrap: true)
                : null), 16, g.Enabled ? null : "opacity-70");
        card.Key = g.Id;
        return card;
    }

    private static Node MemberLine(RoutingGroupDto g, RoutingGroupMemberDto m, int index, RoutingGroupMemberStatusDto? state) => new Div
    {
        Key = RoutingGroupDraft.KeyOf(m),
        Class = "flex min-w-0 flex-row flex-wrap items-center gap-x-2.5 gap-y-1 px-3 py-2",
        Children =
        [
            Ui.Text((index + 1).ToString(CultureInfo.InvariantCulture), 12, Ink.Muted, cls: "w-5 shrink-0 text-center tabular-nums"),
            Ui.Text(!string.IsNullOrEmpty(m.Group) ? "group/" + m.Group : $"{state?.ProviderName ?? m.Provider} · {m.Model}", 13),
            g.Mode == "weight" ? Ui.Badge(Loc.T("routingGroups.weightN", ("n", m.Weight))) : null,
            .. state is null ? [] : Live(state),
        ],
    };

    private static Node?[] Live(RoutingGroupMemberStatusDto s) =>
    [
        Ui.Badge(RoutingGroupDraft.HealthText(s, Loc.Language), HealthTone(s.Health)),
        s.Problem is { Length: > 0 } problem ? Ui.Badge(Loc.T("routingGroups.memberProblem." + problem), Tone.Red) : null,
        s.UsedPercent is { } used
            ? Ui.Text(Loc.T("routingGroups.quotaUsed", ("percent", (int)Math.Round(used)))
                + (s.ResetsAt is { } reset ? " · " + Loc.T("routingGroups.resets", ("time", SettingsFormat.DateTime(reset, Loc.Language))) : ""), 12, Ink.Secondary)
            : s.Health == "group" ? null : Ui.Text(Loc.T("routingGroups.quotaUnknown"), 12, Ink.Muted),
        s.LastUsed is { } last ? Ui.Text(Loc.T("routingGroups.lastUsed", ("time", SettingsFormat.DateTime(last, Loc.Language))), 12, Ink.Muted) : null,
    ];

    private async Task DeleteAsync(RoutingGroupDto g)
    {
        if (await Page.Feedback.ConfirmAsync(new ConfirmRequest(
                Loc.T("routingGroups.deleteTitle", ("name", g.Name)), Loc.T("routingGroups.deleteDetail", ("model", g.ModelId)), Loc.T("common.delete"), Destructive: true)))
            await Page.Api.DeleteAsync(g.Id);
    }
}
