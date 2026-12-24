using Astra.Desktop.Core.I18n;
using Astra.Desktop.Pages.RoutingGroups;
using Astra.Desktop.Shell;

namespace Astra.Desktop.UiTests;

/// <summary>The Routing groups page (linked update 35) over the fixture set, and every write it can make.</summary>
public class RoutingGroupsPageTests
{
    private static ResourcesDriver Open(Action<WriteServer>? server = null) => new(AppRoute.RoutingGroups, server, Scenes.GroupFixtures());

    [Fact]
    public void The_page_shows_each_group_with_the_live_state_of_its_members()
    {
        using var d = Open();
        var page = Assert.IsType<RoutingGroupsPage>(d.Page);
        Assert.Equal(["opus-anywhere", "fast"], page.Api.Groups.Data!.Select(g => g.Slug));
        var text = d.Host.Text();
        foreach (var part in new[] { "group/opus-anywhere", "Anthropic · claude-opus-4-1", Loc.T("routingGroups.quotaUsed", ("percent", 42)), Loc.T("routingGroups.weightN", ("n", 3)), Loc.T("routingGroups.unlisted") }) Assert.Contains(part, text);
        Assert.Empty(d.Unmatched);
    }

    [Fact]
    public void A_new_group_takes_its_id_from_the_name_and_its_members_in_order()
    {
        using var d = Open(s => s.Reply("POST /api/routing/groups", ResourcesDriver.Item("/api/routing/groups", 0)));
        d.Press("routingGroups.add");
        d.Type("routingGroups.name", "My Best Models");
        d.SeeKey("routingGroups.slugHint", ("model", "group/my-best-models"));
        Assert.False(d.Has(Loc.T("common.save"))); // no member yet
        d.Pick(Loc.T("routingGroups.addModel"), "Anthropic · claude-opus-4-1");
        d.Pick(Loc.T("routingGroups.addModel"), "OpenAI · gpt-5");
        d.Pick(Loc.T("routingGroups.addGroup"), "group/fast");
        d.Pick(Loc.T("routingGroups.modeLabel"), Loc.T("routingGroups.mode.weight"));
        d.Host.Type(d.Host.Control($"OpenAI · gpt-5: {Loc.T("routingGroups.weight")}"), "7");
        d.Press("routingGroups.moveUp"); // the group, over gpt-5
        d.PressNamed(Loc.T("routingGroups.remove", ("name", "Anthropic · claude-opus-4-1")));
        d.Press("common.save");
        var body = d.Sent("POST /api/routing/groups")!;
        Assert.Equal(("My Best Models", "my-best-models", "weight"), (body["name"]!.GetValue<string>(), body["slug"]!.GetValue<string>(), body["mode"]!.GetValue<string>()));
        var members = body["members"]!.AsArray();
        Assert.Equal(2, members.Count);
        Assert.Equal("fast", members[0]!["group"]!.GetValue<string>());
        Assert.Equal(("gpt-5", 7), (members[1]!["model"]!.GetValue<string>(), members[1]!["weight"]!.GetValue<int>()));
        d.Gone(Loc.T("routingGroups.addTitle"));
    }

    [Fact]
    public void An_id_the_user_typed_no_longer_follows_the_name()
    {
        using var d = Open();
        d.Press("routingGroups.add");
        d.Type("routingGroups.name", "One");
        d.Type("routingGroups.slug", "mine");
        d.Type("routingGroups.name", "Two");
        d.SeeKey("routingGroups.slugHint", ("model", "group/mine"));
    }

    [Fact]
    public void A_refused_save_lists_every_reason_in_the_sheet()
    {
        using var d = Open(s => s.Reply("PATCH /api/routing/groups/rg-opus", """{"error":"invalid","details":{"problems":[{"code":"member_cycle","message":"x"},{"code":"weight_range","message":"y"}]}}""", 400));
        d.Menu("Opus anywhere", "common.edit");
        Assert.False(d.Has(Loc.T("routingGroups.slug"))); // fixed once saved
        d.Press("common.save");
        d.SeeKey("routingGroups.problem.member_cycle");
        d.SeeKey("routingGroups.problem.weight_range");
        Assert.Null(d.Sent("PATCH /api/routing/groups/rg-opus")!["slug"]);
    }

    [Fact]
    public void A_group_is_switched_off_and_one_in_use_cannot_be_deleted()
    {
        using var d = Open(s => s.Reply("PATCH /api/routing/groups/rg-fast", ResourcesDriver.Item("/api/routing/groups", 1))
            .Reply("DELETE /api/routing/groups/rg-fast", """{"error":"invalid","details":{"problems":[{"code":"group_in_use","message":"x"}]}}""", 409));
        d.PressNamed($"Fast and cheap: {Loc.T("routingGroups.enabled")}");
        var body = d.Sent("PATCH /api/routing/groups/rg-fast")!;
        Assert.False(body["enabled"]!.GetValue<bool>());
        Assert.Null(body["members"]);
        d.Menu("Fast and cheap", "common.delete");
        d.SeeKey("routingGroups.deleteTitle", ("name", "Fast and cheap"));
        d.Press("common.delete");
        d.Sent("DELETE /api/routing/groups/rg-fast");
        d.SeeKey("routingGroups.problem.group_in_use");
    }
}
