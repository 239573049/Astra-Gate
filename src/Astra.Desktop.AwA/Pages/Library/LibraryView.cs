using Astra.Api.Contracts;
using Astra.Desktop.Components.Library;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Library;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Library;

/// <summary>
/// The Library page's body (web <c>LibraryPage</c> / <c>ResourcePanel</c> / <c>ProjectsPanel</c>): the tabs and the list of the tab's items, each with a badge
/// for the state of every target (written, changed, removed, conflict, project gone …). What the user changed is never overwritten without asking;
/// deleting an item takes out only what Astra wrote and what is still as it wrote it.
/// </summary>
public sealed partial class LibraryView : PageView<LibraryPage>
{
    private string _newProject = "";

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "mx-auto flex w-full max-w-[1100px] min-w-0 flex-col gap-3",
        Children =
        [
            Ui.Row(0, Ui.Segmented(
                [
                    ("instructions", Loc.T("library.tab.instruction")), ("agents", Loc.T("library.tab.agent")), ("commands", Loc.T("library.tab.command")),
                    ("hooks", Loc.T("library.tab.hook")), ("env", Loc.T("library.tab.env")), ("projects", Loc.T("library.tab.projects")),
                ],
                Page.Tab, tab => { Page.Tab = tab; Refresh(); }, Loc.T("nav.library"))),
            Page.Tab == "projects" ? Projects(Use(Page.Api.Projects)) : Items(Page.Tab, Use(Page.Api.For(Page.Tab))),
        ],
    };

    // ---- the items of a kind

    private Node Items(string segment, Query<ResourceLibraryDto> query)
    {
        if (query.Data is not { } data)
            return query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("library.error.load"), query.Error?.Message ?? "") : Ui.Loading(3);
        var kind = ResourceSheet.KindOf(segment);
        return Ui.Stack(10,
            data.CanWrite ? null : Ui.Alert(AlertTone.Info, Loc.T("library.localOnly")),
            Ui.Split(Ui.Text(Loc.T("library.hint." + kind), 12, Ink.Secondary, wrap: true),
                Ui.Button(Loc.T("library.add"), () => Edit(segment, data, null), ButtonVariant.Primary, LucideIconKind.Plus, enabled: data.CanWrite), 12),
            data.Items.Count == 0
                ? Ui.Card(Ui.Empty(Loc.T("library.empty.title"), Loc.T("library.empty." + kind)))
                : Ui.Card(Ui.Divided(data.Items.Select(item => ItemRow(segment, data, item)))));
    }

    private void Edit(string segment, ResourceLibraryDto data, ResourceItemDto? item)
        => _ = Overlays.ShowAsync(() => new ResourceSheet { Api = Page.Api, Feedback = Page.Feedback, Segment = segment, Library = data, Existing = item });

    private Node ItemRow(string segment, ResourceLibraryDto data, ResourceItemDto item)
    {
        var preview = (item.Kind == "hook" ? $"{item.Event}{(string.IsNullOrEmpty(item.Matcher) ? "" : " · " + item.Matcher)} — " : "")
            + (item.Description.Length > 0 ? item.Description : item.Body).Split('\n')[0];
        var menu = new List<MenuItem>();
        if (item.Targets.Any(t => t.State is "drifted" or "conflict" or "missing"))
            menu.Add(new(Loc.T("library.rewrite"), LucideIconKind.RefreshCw, () => Guard(() => RewriteAsync(segment, item, force: false))));
        if (item.Targets.Any(t => t.State is "drifted" or "conflict"))
            menu.Add(new(Loc.T("library.rewriteForce"), LucideIconKind.Undo2, () => Guard(() => RewriteAsync(segment, item, force: true))));
        menu.Add(new(Loc.T("common.edit"), LucideIconKind.Pencil, () => Edit(segment, data, item), SeparatorBefore: menu.Count > 0));
        menu.Add(new(Loc.T("common.delete"), LucideIconKind.Trash2, () => Guard(() => DeleteAsync(segment, item)), Destructive: true, SeparatorBefore: true));
        return new SettingsRow
        {
            Key = item.Id,
            LabelNode = Ui.Row(8, Ui.Text(item.Name, 13, weight: Weight.SemiBold), item.Enabled ? null : Ui.Badge(Loc.T("library.state.off"))),
            DetailNode = Ui.Stack(4,
                Ui.Text(preview, 11.5, Ink.Secondary, mono: true),
                Ui.Wrap(10, 4, item.Targets.Count == 0 ? [Ui.Text(Loc.T("library.noTargets"), 11.5, Ink.Muted)] : [.. item.Targets.Select(t => Target(item, t))])),
            Trailing = [Ui.Menu(Ui.IconButton(LucideIconKind.Ellipsis, item.Name, null, enabled: data.CanWrite), menu)],
        };
    }

    private static Node? Target(ResourceItemDto item, ResourceTargetStateDto t)
    {
        var key = t.Project.Length > 0 ? $"{t.Client}@{t.Project}" : t.Client;
        var name = SkillClientNames.Of(t.Client) + (t.Project.Length > 0 ? " · " + Path.GetFileName(t.Project.TrimEnd('/', '\\')) : "");
        var row = Ui.Row(4, Ui.Text(name, 12), Ui.Badge(Loc.T("library.state." + t.State), LibraryApi.ToneOf(t.State), item.LastError?.GetValueOrDefault(key) ?? t.Message));
        row.Key = key;
        return row;
    }

    private async Task RewriteAsync(string segment, ResourceItemDto item, bool force)
    {
        if (force && !await Page.Feedback.ConfirmAsync(new ConfirmRequest(
                Loc.T("library.confirm.force.title", ("name", item.Name)), Loc.T("library.confirm.force.detail"), Loc.T("library.rewriteForce"), Destructive: true))) return;
        await Page.Api.ApplyAsync(segment, item.Id, force);
        Page.Feedback.Success(Loc.T("library.toast.applied"));
    }

    private async Task DeleteAsync(string segment, ResourceItemDto item)
    {
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(
                Loc.T("library.confirm.delete.title", ("name", item.Name)), Loc.T("library.confirm.delete.detail"), Loc.T("common.delete"), Destructive: true))) return;
        try
        {
            await Page.Api.DeleteAsync(segment, item.Id, force: false);
        }
        catch (ApiException e)
        {
            // what the user changed is theirs and stays; removing it too is the user's call
            if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(
                    Loc.T("library.confirm.deleteForce.title", ("name", item.Name)), e.Message + "\n\n" + Loc.T("library.confirm.deleteForce.detail"), Loc.T("common.delete"), Destructive: true))) return;
            await Page.Api.DeleteAsync(segment, item.Id, force: true);
        }
        Page.Feedback.Success(Loc.T("library.toast.deleted"));
    }

    // ---- projects

    private Node Projects(Query<List<ResourceProjectDto>> query) => Ui.Stack(12,
        Ui.Stack(8,
            Ui.Text(Loc.T("library.projects.hint"), 12, Ink.Secondary, wrap: true),
            Ui.Split(
                Ui.TextBox(_newProject, v => _newProject = v, mono: true, name: Loc.T("library.projects.path"), placeholder: "/Users/me/code/app", submit: AddProject),
                Ui.Button(Loc.T("library.projects.add"), AddProject, ButtonVariant.Primary, LucideIconKind.Plus))),
        query.Data is not { } projects
            ? query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading()
            : projects.Count == 0
                ? Ui.Card(Ui.Empty(Loc.T("library.projects.empty")))
                : Ui.Card(Ui.Divided(projects.Select(ProjectRow))));

    private void AddProject() => Guard(async () =>
    {
        var project = await Page.Api.AddProjectAsync(_newProject);
        _newProject = "";
        Refresh();
        Page.Feedback.Success(Loc.T("library.projects.added", ("name", project.Name)));
    });

    private Node ProjectRow(ResourceProjectDto p) => new SettingsRow
    {
        Key = p.Path,
        LabelNode = Ui.Row(8, Ui.Text(p.Name, 13, weight: Weight.SemiBold), p.Exists ? null : Ui.Badge(Loc.T("library.state.project-missing"), Tone.Orange)),
        Detail = p.Path,
        Trailing = [Ui.Button(Loc.T("library.projects.forget"), () => Guard(() => ForgetAsync(p)), icon: LucideIconKind.Trash2)],
    };

    private async Task ForgetAsync(ResourceProjectDto p)
    {
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(
                Loc.T("library.projects.forget.title", ("name", p.Name)), Loc.T("library.projects.forget.detail"), Loc.T("library.projects.forget")))) return;
        await Page.Api.RemoveProjectAsync(p.Path);
    }
}
