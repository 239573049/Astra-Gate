using Astra.Api.Contracts;
using Astra.Desktop.Components.Skills;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Library;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Skills;

/// <summary>
/// The Skills page's body (web <c>SkillsPage</c>): the tabs and a search box over each Skill with a chip per client, or over the Skills found in client
/// directories with a tick each.
/// </summary>
public sealed partial class SkillsView : PageView<SkillsPage>
{
    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Row(8,
        Ui.Button(Loc.T("skills.returnAll"), ReturnAll),
        Ui.Button(Loc.T("skills.install"), ShowInstall, ButtonVariant.Primary, LucideIconKind.Plus));

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "mx-auto flex w-full max-w-[1100px] min-w-0 flex-col gap-3",
        Children =
        [
            Ui.Split(
                Ui.Row(0, Ui.Segmented([("managed", Loc.T("skills.tab.managed")), ("found", Loc.T("skills.tab.found"))], Page.Tab, ShowTab, Loc.T("nav.skills"))),
                Ui.TextBox(Page.Search, v => { Page.Search = v; Refresh(); }, 240, Loc.T("skills.search"), Loc.T("skills.search"))),
            Content(),
        ],
    };

    private void ShowTab(string tab)
    {
        Page.Tab = tab;
        Refresh();
    }

    private Node Content()
    {
        var query = Use(Page.Api.Library);
        if (query.Data is not { } data)
            return query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("skills.error.load"), query.Error?.Message ?? "") : Ui.Loading(3);
        var unmanaged = data.Found.Where(f => f.Kind == "unmanaged").ToList();
        var managed = Page.Tab == "managed";
        return Ui.Stack(12,
            data.CanCreate ? null : Ui.Alert(AlertTone.Info, Loc.T("skills.install.disabled")),
            managed && unmanaged.Count > 0
                ? Ui.Card(Ui.Pad(Ui.Split(Ui.Text(Loc.T("skills.foundBanner", ("n", unmanaged.Count)), 12, wrap: true),
                    Ui.Button(Loc.T("skills.foundBannerAction"), () => ShowTab("found"))), 16, 10))
                : null,
            managed ? Managed(data) : Found(data, unmanaged));
    }

    // ---- managed

    private Node Managed(SkillLibraryDto data)
    {
        if (data.Skills.Count == 0) return Ui.Card(Ui.Empty(Loc.T("skills.empty.title"), Loc.T("skills.empty.detail"), LucideIconKind.Sparkles));
        var search = Page.Search.Trim();
        var skills = data.Skills.Where(s => search.Length == 0
            || s.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || s.Description.Contains(search, StringComparison.OrdinalIgnoreCase));
        return new Div
        {
            Class = "flex min-w-0 flex-col",
            Children =
            [
                Ui.Card(Ui.Divided(skills.Select(s => SkillRow(s, data.Targets)))),
                Ui.Text(string.Join("   ·   ", Loc.T("skills.legend.on"), Loc.T("skills.legend.shared"), Loc.T("skills.legend.copy"), Loc.T("skills.legend.off")), 11, Ink.Muted, wrap: true, cls: "mx-1 mt-2"),
            ],
        };
    }

    private Node SkillRow(SkillDto skill, List<SkillTargetDto> targets)
    {
        var modified = skill.Placements.Any(p => p.Modified);
        var meta = new List<string>();
        if (SkillsApi.SourceText(skill.SourceJson) is { Length: > 0 } source) meta.Add(source);
        if (skill.Placements.Count == 0) meta.Add(Loc.T("skills.noPlacements"));

        var items = new List<MenuItem>();
        if (modified)
        {
            items.Add(new(Loc.T("skills.menu.take"), LucideIconKind.ArrowUpFromLine, () => Guard(() => CopyActionAsync(skill.Name, takeEdits: true))));
            items.Add(new(Loc.T("skills.menu.overwrite"), LucideIconKind.RefreshCw, () => Guard(() => CopyActionAsync(skill.Name, takeEdits: false))));
        }
        if (skill.Placements.Count > 0)
            items.Add(new(Loc.T("skills.menu.return"), LucideIconKind.Undo2, () => Guard(() => GiveBackAsync(skill.Name)), SeparatorBefore: modified));
        items.Add(new(Loc.T("skills.menu.delete"), LucideIconKind.Trash2, () => Guard(() => DeleteAsync(skill.Name)), Destructive: true, SeparatorBefore: true));

        return new SettingsRow
        {
            Key = skill.Name,
            LabelNode = Ui.Row(8,
                Ui.Text(skill.Name, 13, weight: Weight.SemiBold),
                Ui.Badge(Loc.T("skills.source." + skill.SourceKind), skill.SourceKind == "git" ? Tone.Green : Tone.Neutral),
                modified ? Ui.Badge(Loc.T("skills.copyModified"), Tone.Orange) : null),
            DetailNode = Ui.Stack(2,
                Ui.Text(skill.Description.Length > 0 ? skill.Description : "—", 11.5, Ink.Secondary, wrap: true),
                meta.Count > 0 ? Ui.Text(string.Join(" · ", meta), 11.5, Ink.Muted, wrap: true) : null),
            Trailing =
            [
                new Div { Class = "flex max-w-[380px] flex-row flex-wrap gap-1.5", Children = [.. skill.Clients.Select(view => Chip(skill, view, targets.FirstOrDefault(t => t.Kind == view.Kind)))] },
                Ui.Menu(skill.Name, LucideIconKind.Ellipsis, items),
            ],
        };
    }

    private Node Chip(SkillDto skill, SkillClientDto view, SkillTargetDto? target)
    {
        var look = SkillsApi.LookOf(view, target);
        var name = SkillClientNames.Of(view.Kind);
        void Switch() => Guard(() => ToggleAsync(skill.Name, view.Kind, on: look == SkillChipLook.Off));
        var chip = look switch
        {
            SkillChipLook.On => Pressable(Ui.Badge(name, Tone.Accent), Switch),
            SkillChipLook.Shared => Pressable(Ui.Badge($"{name} · {Loc.T("skills.badge.shared")}", Tone.Accent, Loc.T("skills.badge.sharedHint")), Switch),
            SkillChipLook.Copy => Pressable(
                Ui.Badge($"{name} · {Loc.T("skills.badge.copy")}{(view.Modified ? "·" + Loc.T("skills.badge.modified") : "")}", Tone.Orange, Loc.T("skills.badge.copyHint")), Switch),
            SkillChipLook.Off => Pressable(Ui.Badge(name), Switch),
            SkillChipLook.Locked => new Div
            {
                Children = [Ui.Badge(name, Tone.Accent, Loc.T("skills.badge.viaHint", ("client", SkillClientNames.Of(view.State.StartsWith("via-", StringComparison.Ordinal) ? view.State[4..] : view.State))))],
            },
            SkillChipLook.Disabled => new Div
            {
                Class = "opacity-45",
                Children = [Ui.Badge(name, Tone.Neutral, Loc.T(target?.Supported == true ? "skills.badge.notDetected" : "skills.badge.unsupported"))],
            },
            _ => throw new ArgumentOutOfRangeException(nameof(view)),
        };
        chip.Key = view.Kind;
        return chip;
    }

    private static Node Pressable(Node badge, Action press) => Ui.Pressable(badge, press, "rounded-full");

    /// <summary>Switches a client on or off; removing a link other clients share asks first (the server answers <c>NeedsConfirm</c> and changes nothing).</summary>
    private async Task ToggleAsync(string skill, string client, bool on)
    {
        var result = await Page.Api.SwitchAsync(skill, client, on);
        if (!result.NeedsConfirm) return;
        var name = SkillClientNames.Of(client);
        if (await Page.Feedback.ConfirmAsync(new ConfirmRequest(
                Loc.T("skills.confirm.sharedOff.title", ("client", name)),
                Loc.T("skills.confirm.sharedOff.detail", ("client", name), ("skill", skill), ("others", string.Join("、", result.Affected.Select(SkillClientNames.Of)))),
                Loc.T("skills.confirm.sharedOff.confirm"), Destructive: true)))
            await Page.Api.SwitchAsync(skill, client, on, confirm: true);
    }

    private async Task GiveBackAsync(string name)
    {
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("skills.confirm.return.title", ("skill", name)), Loc.T("skills.confirm.return.detail"), Loc.T("skills.menu.return")))) return;
        SkillOutcomes.Report(Page.Feedback, await Page.Api.ReturnAsync(name), Loc.T("skills.toast.returned"));
    }

    private void ReturnAll() => Guard(async () =>
    {
        if (Page.Api.Library.Data is { Skills.Count: 0 }) return;
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("skills.confirm.returnAll.title"), Loc.T("skills.confirm.returnAll.detail"), Loc.T("skills.returnAll")))) return;
        SkillOutcomes.Report(Page.Feedback, await Page.Api.ReturnAsync(null), Loc.T("skills.toast.returned"));
    });

    private async Task DeleteAsync(string name)
    {
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("skills.confirm.delete.title", ("skill", name)), Loc.T("skills.confirm.delete.detail"), Loc.T("common.delete"), Destructive: true))) return;
        await Page.Api.DeleteAsync(name);
        Page.Feedback.Success(Loc.T("skills.toast.deleted"));
    }

    private async Task CopyActionAsync(string name, bool takeEdits)
    {
        var confirm = takeEdits
            ? new ConfirmRequest(Loc.T("skills.confirm.take.title"), Loc.T("skills.confirm.take.detail"), Loc.T("skills.menu.take"))
            : new ConfirmRequest(Loc.T("skills.confirm.overwrite.title"), Loc.T("skills.confirm.overwrite.detail"), Loc.T("skills.menu.overwrite"));
        if (!await Page.Feedback.ConfirmAsync(confirm)) return;
        await Page.Api.CopyActionAsync(name, takeEdits);
        Page.Feedback.Success(Loc.T("skills.toast.done"));
    }

    // ---- found

    private Node Found(SkillLibraryDto data, List<FoundSkillDto> unmanaged)
    {
        var external = data.Found.Where(f => f.Kind == "external").ToList();
        if (unmanaged.Count == 0 && external.Count == 0) return Ui.Card(Ui.Empty(Loc.T("skills.found.empty")));

        // A Skill the skills CLI manages is not ticked by default: migrating it would let `skills update` write into Astra's copy.
        var selected = unmanaged.Where(f => Page.Selected?.Contains(f.Name) ?? !f.SkillsCli).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        return Ui.Stack(8,
            new Div
            {
                Class = "mx-1",
                Children =
                [
                    Ui.Split(Ui.Text(Loc.T("skills.found.selected", ("n", selected.Count), ("total", unmanaged.Count)), 12, Ink.Secondary),
                        Ui.Button(Loc.T("skills.found.migrate"), () => _ = Overlays.ShowAsync(() => new SkillMigrateSheet { Api = Page.Api, Feedback = Page.Feedback, Names = [.. selected], LibraryDir = data.LibraryDir }),
                            ButtonVariant.Primary, enabled: selected.Count > 0)),
                ],
            },
            Ui.Card(Ui.Divided([.. unmanaged.Select(f => FoundRow(f, selected)), .. external.Select(ExternalRow)])));
    }

    private Node FoundRow(FoundSkillDto f, HashSet<string> selected) => new SettingsRow
    {
        Key = f.Name,
        LabelNode = Ui.Row(8,
            new Checkbox
            {
                Checked = selected.Contains(f.Name),
                Rest = Ui.Named(f.Name),
                CheckedChanged = on =>
                {
                    Page.Selected = [.. selected];
                    if (on) Page.Selected.Add(f.Name);
                    else Page.Selected.Remove(f.Name);
                    Refresh();
                },
            },
            Ui.Text(f.Name, 13, weight: Weight.SemiBold),
            Ui.Badge(Loc.T("skills.found.kind.unmanaged")),
            f.Conflict ? Ui.Badge(Loc.T("skills.found.differs"), Tone.Orange) : null,
            f.InLibrary ? Ui.Badge(Loc.T("skills.found.inLibrary"), Tone.Green) : null,
            f.SkillsCli ? Ui.Badge(Loc.T("skills.found.skillsCli"), Tone.Orange, Loc.T("skills.found.skillsCliHint")) : null),
        Detail = string.Join(" · ", f.Locations.Select(l => l.Path)),
        Trailing = [Ui.Text(Loc.T("skills.found.places", ("n", f.Locations.Count)), 11.5, Ink.Muted)],
    };

    private static Node ExternalRow(FoundSkillDto f) => new SettingsRow
    {
        Key = "external:" + f.Name,
        Class = "opacity-70",
        LabelNode = Ui.Row(8, Ui.Text(f.Name, 13, weight: Weight.SemiBold), Ui.Badge(Loc.T("skills.found.kind.external"))),
        DetailNode = Ui.Stack(0, Ui.Text($"{f.Locations.FirstOrDefault()?.Path} → {f.LinkTarget}", 11, Ink.Secondary), Ui.Text(Loc.T("skills.found.externalHint"), 11, Ink.Secondary)),
    };

    // ---- sheets

    private void ShowInstall()
    {
        if (Page.Api.Library.Data is not { } library) return;
        if (library.CanCreate) _ = Overlays.ShowAsync(() => new SkillInstallSheet { Api = Page.Api, Feedback = Page.Feedback, Library = library });
        else Page.Feedback.Info(Loc.T("skills.install.disabled"));
    }
}
