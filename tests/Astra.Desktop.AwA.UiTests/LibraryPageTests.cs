using Astra.Desktop.Core.I18n;
using Astra.Desktop.Pages.Library;
using Astra.Desktop.Shell;

namespace Astra.Desktop.UiTests;

/// <summary>The Library page (linked update 37) over the fixture set, and every write it can make.</summary>
public class LibraryPageTests
{
    private static ResourcesDriver Open(Action<WriteServer>? server = null, FixtureSet? fixtures = null) => new(AppRoute.Library, server, fixtures);

    [Fact]
    public void The_page_shows_each_item_with_the_state_of_its_targets()
    {
        using var d = Open();
        var page = Assert.IsType<LibraryPage>(d.Page);
        Assert.Equal(["code-style", "safety"], page.Api.For("instructions").Data!.Items.Select(i => i.Name));
        var text = d.Host.Text();
        foreach (var part in new[] { "code-style", "Codex · app", Loc.T("library.state.applied"), Loc.T("library.state.drifted"), Loc.T("library.state.conflict") }) Assert.Contains(part, text);
        Assert.Empty(d.Unmatched);
    }

    [Fact]
    public void Every_tab_loads_its_own_list()
    {
        using var d = Open();
        foreach (var kind in new[] { "agent", "command", "hook", "env" })
        {
            d.Press("library.tab." + kind);
            d.SeeKey("library.hint." + kind);
        }
        d.Press("library.tab.projects");
        d.See("/Users/demo/code/app");
        d.SeeKey("library.state.project-missing");
        Assert.Empty(d.Unmatched);
    }

    [Fact]
    public void A_new_instruction_goes_to_the_targets_switched_on()
    {
        using var d = Open(s => s.Reply("POST /api/library/instructions", ResourcesDriver.Item("/api/library/instructions", 0, "items")));
        d.Press("library.add");
        d.Type("library.field.name", "commits");
        Assert.False(d.Has(Loc.T("common.save")));
        d.Type("library.field.body.instruction", "Short commits.");
        d.PressNamed("app"); // the last client's
        Assert.False(d.Has("old")); // the directory is gone
        d.Press("common.save");
        var body = d.Sent("POST /api/library/instructions")!;
        Assert.Equal("commits", body["name"]!.GetValue<string>());
        Assert.Equal("Short commits.", body["body"]!.GetValue<string>());
        var target = Assert.Single(body["targets"]!.AsArray())!;
        Assert.Equal(("gemini-cli", "/Users/demo/code/app"), (target["client"]!.GetValue<string>(), target["project"]!.GetValue<string>()));
        d.SeeKey("library.toast.saved", ("name", "code-style"));
        d.Gone(Loc.T("library.addTitle.instruction"));
    }

    [Fact]
    public void A_save_some_targets_refused_says_so()
    {
        using var d = Open(s => s.Reply("PUT /api/library/instructions/item-safety", ResourcesDriver.Item("/api/library/instructions", 1, "items")));
        d.Menu("safety", "common.edit");
        d.Press("common.save");
        Assert.Equal(2, d.Sent("PUT /api/library/instructions/item-safety")!["targets"]!.AsArray().Count);
        d.SeeKey("library.toast.savedWithProblems");
    }

    [Fact]
    public void A_hook_has_a_matcher_only_where_its_event_can_be_narrowed()
    {
        using var d = Open(s => s.Reply("PUT /api/library/hooks/item-notify", ResourcesDriver.Item("/api/library/hooks", 0, "items")));
        d.Press("library.tab.hook");
        d.See("notify");
        d.Menu("notify", "common.edit");
        Assert.False(d.Has(Loc.T("library.field.matcher")));
        d.Press("library.event.after-tool");
        d.Type("library.field.matcher", "shell");
        d.Type("library.field.timeout", "12");
        d.Press("common.save");
        var body = d.Sent("PUT /api/library/hooks/item-notify")!;
        Assert.Equal(("after-tool", "shell", 12), (body["event"]!.GetValue<string>(), body["matcher"]!.GetValue<string>(), body["timeout"]!.GetValue<int>()));
    }

    [Fact]
    public void What_the_user_changed_is_overwritten_only_after_asking()
    {
        using var d = Open(s => s.Reply("POST /api/library/instructions/item-safety/apply", ResourcesDriver.Item("/api/library/instructions", 1, "items"))
            .Reply("POST /api/library/instructions/item-safety/apply?force=true", ResourcesDriver.Item("/api/library/instructions", 1, "items")));
        d.Menu("safety", "library.rewrite");
        d.Sent("POST /api/library/instructions/item-safety/apply");
        d.Menu("safety", "library.rewriteForce");
        d.SeeKey("library.confirm.force.title", ("name", "safety"));
        Assert.Single(d.Writes);
        d.Press("library.rewriteForce");
        d.Sent("POST /api/library/instructions/item-safety/apply?force=true");
        d.SeeKey("library.toast.applied");
    }

    [Fact]
    public void Deleting_what_the_user_changed_asks_a_second_time()
    {
        using var d = Open(s => s.Reply("DELETE /api/library/instructions/item-safety", """{"error":"有内容被改动过"}""", 409).Reply("DELETE /api/library/instructions/item-safety?force=true", "", 204));
        d.Menu("safety", "common.delete");
        d.SeeKey("library.confirm.delete.title", ("name", "safety"));
        d.Press("common.delete");
        d.SeeKey("library.confirm.deleteForce.title", ("name", "safety"));
        d.See("有内容被改动过");
        Assert.Single(d.Writes);
        d.Host.Advance(600);
        d.Press("common.delete");
        d.Sent("DELETE /api/library/instructions/item-safety?force=true");
        d.SeeKey("library.toast.deleted");
    }

    [Fact]
    public void A_project_is_added_and_forgotten()
    {
        using var d = Open(s => s.Reply("POST /api/library/projects", """{"path":"/Users/me/web","name":"web","exists":true}""").Reply("DELETE /api/library/projects?path=%2FUsers%2Fdemo%2Fcode%2Fold", "", 204));
        d.Press("library.tab.projects");
        d.See("/Users/demo/code/old");
        d.Type("library.projects.path", " /Users/me/web ");
        d.Press("library.projects.add");
        Assert.Equal("/Users/me/web", d.Sent("POST /api/library/projects")!["path"]!.GetValue<string>());
        d.SeeKey("library.projects.added", ("name", "web"));
        d.Press("library.projects.forget"); // the last one's
        d.SeeKey("library.projects.forget.title", ("name", "old"));
        d.Press("library.projects.forget");
        d.Sent("DELETE /api/library/projects?path=%2FUsers%2Fdemo%2Fcode%2Fold");
    }

    [Fact]
    public void Away_from_its_machine_the_library_is_only_read()
    {
        using var d = Open(fixtures: Scenes.Fixtures().Override("/api/library/instructions", """{"kind":"instruction","clients":[],"items":[],"projects":[],"canWrite":false}"""));
        d.SeeKey("library.localOnly");
        Assert.False(d.Has(Loc.T("library.add")));
    }
}
