using Astra.Desktop.Core.I18n;
using Astra.Desktop.Pages.Skills;
using Astra.Desktop.Shell;

namespace Astra.Desktop.UiTests;

/// <summary>The Skills page (plan resources-library) over the fixture set, and every write it can make.</summary>
public class SkillsPageTests
{
    private const string Done = """{"done":true,"needsConfirm":false,"affected":[]}""";
    private const string OneOk = """[{"name":"docx","ok":true,"reason":null}]""";

    private static ResourcesDriver Open(Action<WriteServer>? server = null, FixtureSet? fixtures = null) => new(AppRoute.Skills, server, fixtures);

    [Fact]
    public void The_page_loads_its_one_query_and_asks_for_nothing_else()
    {
        using var d = Open();
        var page = Assert.IsType<SkillsPage>(d.Page);
        Assert.Equal("Skills", page.Title);
        Assert.Equal(["brand-writer", "code-review-zh", "db-migrate", "pdf-tools"], page.Api.Library.Data!.Skills.Select(s => s.Name).Order());
        Assert.Equal(4, page.Api.Library.Data.Found.Count);
        Assert.Empty(d.Unmatched);
    }

    [Fact]
    public void The_managed_tab_shows_each_skill_with_a_chip_per_client_and_the_banner_for_unmanaged_ones()
    {
        using var d = Open();
        var text = d.Host.Text();
        foreach (var name in new[] { "pdf-tools", "code-review-zh", "db-migrate", "brand-writer" }) Assert.Contains(name, text);
        Assert.True(d.Has("Claude Code"));                                                                            // on, own link
        Assert.True(d.Has("Codex · " + Loc.T("skills.badge.shared")));                                                // visible through the shared directory
        Assert.True(d.Has($"Copilot CLI · {Loc.T("skills.badge.copy")}·{Loc.T("skills.badge.modified")}"));           // a copy, edited
        Assert.False(d.Has("Droid"));                                                                                 // not detected: shown, not pressable
        Assert.Contains(Loc.T("skills.copyModified"), text);
        Assert.Contains(Loc.T("skills.foundBanner", ("n", 3)), text);                                                 // three real folders are offered; the external link is not
    }

    [Fact]
    public void The_found_tab_lists_what_can_be_migrated_and_what_is_only_shown()
    {
        using var d = Open();
        d.Press("skills.foundBannerAction");
        var text = d.Host.Text();
        foreach (var name in new[] { "review-helper", "sql-style", "frontend-design", "my-dotfiles-skill" }) Assert.Contains(name, text);
        // The skills-CLI one is not ticked by default, so 2 of 3 real folders are.
        Assert.Contains(Loc.T("skills.found.selected", ("n", 2), ("total", 3)), text);
        Assert.Contains(Loc.T("skills.found.kind.external"), text);
        d.PressNamed("frontend-design");
        d.SeeKey("skills.found.selected", ("n", 3), ("total", 3));
        Assert.False(d.Has("my-dotfiles-skill"));
    }

    [Fact]
    public void An_empty_library_says_so_and_installs_nothing_away_from_its_machine()
    {
        using var d = Open(fixtures: Scenes.Fixtures().Override("/api/library/skills",
            """{"targets":[],"skills":[],"found":[],"libraryDir":"/h/.astra/library/skills","sharedDir":"/h/.agents/skills","canCreate":false}"""));
        Assert.Contains(Loc.T("skills.empty.title"), d.Host.Text());
        d.Press("skills.install");
        Assert.DoesNotContain(Loc.T("skills.install.localOnly"), d.Host.Text()); // told in a toast, no sheet
        d.Press("skills.returnAll");
        Assert.Empty(d.Writes);
    }

    [Fact]
    public void Resources_group_holds_mcp_tools_skills_and_the_library_in_the_sidebar()
    {
        var group = NavTable.Groups.Single(g => g.TitleKey == "nav.group.resources");
        Assert.Equal([AppRoute.Mcp, AppRoute.Tools, AppRoute.Skills, AppRoute.Library], group.Items.Select(i => i.Route));
        Assert.DoesNotContain(NavTable.Groups.Single(g => g.TitleKey == "nav.group.config").Items, i => i.Route is AppRoute.Mcp or AppRoute.Skills);
    }

    [Fact]
    public void The_search_looks_in_names_and_descriptions()
    {
        using var d = Open();
        d.Type("skills.search", "DB-");
        d.Gone("brand-writer");
        Assert.Contains("db-migrate", d.Host.Text());
        d.Type("skills.search", "PDF");
        d.Gone("db-migrate");
        Assert.Contains("pdf-tools", d.Host.Text());
    }

    [Fact]
    public void A_chip_switches_a_client_and_a_shared_one_asks_when_others_read_it_too()
    {
        using var d = Open(s => s.Reply("PUT /api/library/skills/brand-writer/clients/claude-code", Done)
            .Reply("PUT /api/library/skills/pdf-tools/clients/codex", """{"done":false,"needsConfirm":true,"affected":["gemini-cli","opencode"]}"""));
        d.PressNamed("Claude Code"); // the last row's: off
        var body = d.Sent("PUT /api/library/skills/brand-writer/clients/claude-code")!;
        Assert.True(body["on"]!.GetValue<bool>());
        Assert.False(body["confirm"]!.GetValue<bool>());

        d.PressNamed("Codex · " + Loc.T("skills.badge.shared"));
        d.SeeKey("skills.confirm.sharedOff.title", ("client", "Codex"));
        Assert.Contains("Gemini CLI、OpenCode", d.Host.Text());
        body = d.Sent("PUT /api/library/skills/pdf-tools/clients/codex")!;
        Assert.False(body["on"]!.GetValue<bool>());
        d.Server.Reply("PUT /api/library/skills/pdf-tools/clients/codex", Done);
        d.Press("skills.confirm.sharedOff.confirm");
        d.Host.Until(() => d.Writes.Count == 3);
        Assert.True(d.Sent("PUT /api/library/skills/pdf-tools/clients/codex")!["confirm"]!.GetValue<bool>());
    }

    [Fact]
    public void Installing_probes_first_and_takes_the_new_ones()
    {
        using var d = Open(s => s.Reply("POST /api/library/skills/probe", Scenes.SkillProbe).Reply("POST /api/library/skills/install", OneOk));
        d.Press("skills.install");
        Assert.False(d.Has(Loc.T("skills.install.probe")));
        d.Type("skills.install.repo", " https://github.com/anthropics/skills ");
        d.Type("skills.install.ref", "main");
        d.Press("skills.install.probe");
        d.See("docx");
        var probe = d.Sent("POST /api/library/skills/probe")!;
        Assert.Equal(("git", "https://github.com/anthropics/skills", "main"), (probe["kind"]!.GetValue<string>(), probe["source"]!.GetValue<string>(), probe["ref"]!.GetValue<string>()));
        Assert.False(d.Has("huge")); // too large: cannot be ticked
        d.PressNamed("Copilot CLI");
        d.Press("skills.install.submit", ("n", 1));
        var body = d.Sent("POST /api/library/skills/install")!;
        Assert.Equal("p1", body["probeId"]!.GetValue<string>());
        Assert.Equal(["docx"], ResourcesDriver.Strings(body["names"]));
        Assert.Equal(["copilot-cli"], ResourcesDriver.Strings(body["clients"]));
        d.SeeKey("skills.toast.installed", ("n", 1));
        d.Gone(Loc.T("skills.install.title"));
    }

    [Fact]
    public void A_folder_that_cannot_be_read_is_told_in_the_sheet()
    {
        using var d = Open(s => s.Reply("POST /api/library/skills/probe", """{"error":"目录不存在"}""", 400));
        d.Press("skills.install");
        d.Press("skills.install.kind.local");
        d.Type("skills.install.dir", "/nowhere");
        d.Press("skills.install.probe");
        d.See("目录不存在");
        Assert.Equal("local", d.Sent("POST /api/library/skills/probe")!["kind"]!.GetValue<string>());
        Assert.False(d.Has(Loc.T("skills.install.submit", ("n", 0))));
    }

    [Fact]
    public void Migrating_waits_for_the_choice_between_copies_that_differ()
    {
        using var d = Open(s => s.Reply("POST /api/library/skills/migrate/preview", Scenes.SkillPreview)
            .Reply("POST /api/library/skills/migrate", """[{"name":"review-helper","ok":true,"reason":null},{"name":"sql-style","ok":false,"reason":"目录被占用"}]"""));
        d.Press("skills.tab.found");
        d.Press("skills.found.migrate");
        d.SeeKey("skills.migrate.keepHint");
        Assert.Equal(["review-helper", "sql-style"], ResourcesDriver.Strings(d.Sent("POST /api/library/skills/migrate/preview")!["names"]).Order());
        Assert.Contains(Path.Combine("/Users/demo/.astra", "backups", "library"), d.Host.Text());
        Assert.False(d.Has(Loc.T("skills.migrate.submit", ("n", 1))));
        d.Host.Click(d.Host.All(e => e.IsFocusable && e.GetAttribute("aria-label") == "sql-style")[^1]);
        d.Host.Advance(300);
        d.Host.Click(d.Host.All(e => e.Role == AwAUI.UI.Role.Option && TestHost.TextOf(e).StartsWith("/Users/demo/.codex", StringComparison.Ordinal))[0]);
        d.Host.Advance(300);
        d.Press("skills.migrate.submit", ("n", 2));
        var items = d.Sent("POST /api/library/skills/migrate")!["items"]!.AsArray();
        Assert.Null(items[0]!["keep"]);
        Assert.Equal("/Users/demo/.codex/skills/sql-style", items[1]!["keep"]!.GetValue<string>());
        d.SeeKey("skills.toast.partial", ("ok", 1), ("failed", 1), ("reason", "目录被占用"));
    }

    [Fact]
    public void Giving_back_deleting_and_the_edited_copy_ask_first()
    {
        using var d = Open(s => s.Reply("POST /api/library/skills/pdf-tools/return", OneOk).Reply("POST /api/library/skills/return-all", OneOk)
            .Reply("DELETE /api/library/skills/brand-writer", "", 204).Reply("POST /api/library/skills/db-migrate/take-edits", "", 204).Reply("POST /api/library/skills/db-migrate/overwrite-copy", "", 204));
        d.Menu("pdf-tools", "skills.menu.return");
        Assert.Empty(d.Writes);
        d.Press("skills.menu.return");
        d.Sent("POST /api/library/skills/pdf-tools/return");
        d.SeeKey("skills.toast.returned");
        d.Menu("db-migrate", "skills.menu.take");
        d.SeeKey("skills.confirm.take.title");
        d.Press("skills.menu.take");
        d.Sent("POST /api/library/skills/db-migrate/take-edits");
        d.Gone(Loc.T("skills.confirm.take.title"));
        d.Menu("db-migrate", "skills.menu.overwrite");
        d.Press("skills.menu.overwrite");
        d.Sent("POST /api/library/skills/db-migrate/overwrite-copy");
        d.Gone(Loc.T("skills.confirm.overwrite.title"));
        d.Menu("brand-writer", "skills.menu.delete");
        d.Press("common.delete");
        d.Sent("DELETE /api/library/skills/brand-writer");
        d.SeeKey("skills.toast.deleted");
        d.Press("skills.returnAll");
        d.SeeKey("skills.confirm.returnAll.title");
        d.Press("skills.returnAll");
        d.Sent("POST /api/library/skills/return-all");
    }
}
