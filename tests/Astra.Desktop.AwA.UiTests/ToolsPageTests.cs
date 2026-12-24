using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Tools;
using Astra.Desktop.Pages.Tools;
using Astra.Desktop.Shell;

namespace Astra.Desktop.UiTests;

/// <summary>The tools page (linked update 34) over the fixture set.</summary>
public class ToolsPageTests
{
    [Fact]
    public void The_page_loads_the_settings_and_the_tool_list_and_asks_for_nothing_else()
    {
        using var d = new ResourcesDriver(AppRoute.Tools);
        var page = Assert.IsType<ToolsPage>(d.Page);
        Assert.Equal(["tavily", "searxng"], page.Api.Settings.Data!.Search.Apis.Select(a => a.Vendor));
        Assert.Equal(["web_search", "web_fetch", "generate_image", "demo.stamp"], page.Api.Tools.Data!.Select(t => t.Name));
        Assert.Empty(d.Unmatched);
    }

    [Fact]
    public void The_view_shows_the_apis_with_masked_keys_the_rest_of_a_refused_key_and_the_plugin_tool()
    {
        using var d = new ResourcesDriver(AppRoute.Tools);
        var text = d.Host.Text();
        string[] expected =
        [
            "Tavily", "SearXNG", "tvl…y-1", "tvl…y-2", "demo.stamp", "http://127.0.0.1:17321/mcp/astra",
            Loc.T("tools.onBehalf.title"), Loc.T("tools.fetch.title"), Loc.T("tools.image.title"), Loc.T("tools.search.rest.rate_limited"),
        ];
        foreach (var part in expected) Assert.Contains(part, text);
    }

    [Fact]
    public void Arrows_move_an_id_one_step_and_stop_at_the_ends()
    {
        Assert.Equal(["b", "a", "c"], ToolsApi.Moved(["a", "b", "c"], "b", -1));
        Assert.Equal(["a", "c", "b"], ToolsApi.Moved(["a", "b", "c"], "b", 1));
        Assert.Null(ToolsApi.Moved(["a", "b", "c"], "a", -1));
        Assert.Null(ToolsApi.Moved(["a", "b", "c"], "c", 1));
        Assert.Null(ToolsApi.Moved(["a"], "x", 1));
    }
}
