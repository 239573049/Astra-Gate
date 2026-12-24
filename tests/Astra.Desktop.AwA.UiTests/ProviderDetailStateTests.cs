using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using AwAUI.Platform;
using UiRole = AwAUI.UI.Role;

namespace Astra.Desktop.UiTests;

/// <summary>What a provider's page keeps across refetches and tab changes, its remote-models sheet, and the bar of unsaved settings.</summary>
public class ProviderDetailStateTests
{
    private const string Remote = "/api/providers/prov_openai/remote-models";

    // What the box holds: its own text is not among the page's texts.
    private static string? Value(ProviderStage s, string key) => ((AwAUI.UI.InputElement)s.Top(key)).Value;

    [Fact]
    public void An_identical_refetch_keeps_the_typed_settings_and_a_tab_change_keeps_every_tab()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Host.Type(s.Host.Control(Loc.T("providers.searchModels")), "mini");
        s.Host.OpenTab("providers.tab.settings");
        s.TypeTop("providers.name", "typed");

        s.Host.Await(s.Detail.Api.Provider.RefetchAsync());
        s.Settle();
        Assert.Equal("typed", Value(s, "providers.name"));

        s.Host.OpenTab("providers.tab.models");
        Assert.Equal("mini", Value(s, "providers.searchModels"));
        s.Host.OpenTab("providers.tab.settings");
        Assert.Equal("typed", Value(s, "providers.name"));
        Assert.True(s.Detail.HoldsUnsavedWork);
    }

    [Fact]
    public void A_changed_provider_resets_the_settings_only()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Host.Type(s.Host.Control(Loc.T("providers.searchModels")), "mini");
        s.Host.OpenTab("providers.tab.apiKey");
        s.TypeTop("providers.apiKey", "sk-half");
        s.Host.OpenTab("providers.tab.settings");
        s.TypeTop("providers.name", "typed");

        s.Detail.Api.Provider.SetData(s.Detail.Provider! with { Name = "Renamed", HttpProxy = "http://127.0.0.1:7890" });
        s.Host.Advance(300);
        Assert.Equal("Renamed", Value(s, "providers.name"));
        Assert.False(s.Detail.HoldsUnsavedWork);
        s.Host.OpenTab("providers.tab.apiKey");
        Assert.Equal("sk-half", Value(s, "providers.apiKey"));
        s.Host.OpenTab("providers.tab.models");
        Assert.Equal("mini", Value(s, "providers.searchModels"));
    }

    // The ids that can be ticked in the open sheet, in order.
    private static List<string?> Offered(ProviderStage s, params string[] ids)
        => [.. s.Host.All(e => e.Role == UiRole.CheckBox && ids.Contains(e.AriaLabel)).Select(e => e.AriaLabel)];

    [Fact]
    public void The_remote_models_sheet_opens_again_and_follows_a_list_that_changed()
    {
        // Issues #19 and #48: the second opening must list the upstream's models again, also when they changed in between.
        using var s = ProviderStage.OpenDetail("prov_openai", Scenes.Fixtures().Override(Remote,
            """[{"id":"r-5","displayName":"R 5","linkedSystemModelId":null,"alreadyAdded":false},{"id":"r-3","displayName":null,"linkedSystemModelId":null,"alreadyAdded":false}]"""));
        for (var i = 0; i < 3; i++)
        {
            s.Host.Click(Loc.T("providers.fetchRemote"));
            s.Host.Settle("r-3");
            Assert.Equal(["r-5", "r-3"], Offered(s, "r-5", "r-3"));
            s.Host.Key(PhysicalKey.Escape, "Escape");
            s.Host.Advance(1000);
            Assert.False(s.Shows("providers.fetchRemoteDetail"));
        }

        s.Tap.Answers["GET " + Remote] = """[{"id":"r-5","displayName":null,"linkedSystemModelId":null,"alreadyAdded":true},{"id":"r-4","displayName":null,"linkedSystemModelId":null,"alreadyAdded":false}]""";
        s.Tap.Answers["POST /api/providers/prov_openai/models"] = "[]";
        s.Detail.Api.RemoteModels.SetData([new("r-5", null, null, true), new("r-4", null, null, false)]);
        s.Host.Click(Loc.T("providers.fetchRemote"));
        s.Host.Settle("r-4");
        s.Settle();
        Assert.Equal(["r-4"], Offered(s, "r-5", "r-4", "r-3"));
        s.Host.Click("r-4");
        s.Host.Advance(200);
        s.Host.Click(Loc.T("providers.addSelected", ("count", 1)));
        s.Sent("POST /api/providers/prov_openai/models");
        Assert.Equal("""{"modelIds":["r-4"]}""", s.Tap.Body("POST /api/providers/prov_openai/models"));
    }

    [Fact]
    public void The_bar_of_unsaved_settings_stays_at_the_bottom_of_the_window()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Host.OpenTab("providers.tab.settings");
        s.TypeTop("providers.name", "typed");
        AwAUI.UI.Element Bar() => s.Host.All(e => e.Role == UiRole.Group && e.AriaLabel == Loc.T("common.unsaved")).Single();
        var held = Bar().GetBoundingClientRect();
        Assert.InRange(held.Bottom, 850, 900); // its own place is far below the 900 px window

        var last = s.Host.Control(Loc.T("providers.addHeader"));
        s.Host.Reveal(last);
        Assert.InRange(last.GetBoundingClientRect().Bottom, 0, 850); // scrolled there, with the bar still below it
        Assert.InRange(Bar().GetBoundingClientRect().Bottom, last.GetBoundingClientRect().Bottom, 900);
    }

    [Fact]
    public void Another_protocols_form_shows_when_an_image_model_is_picked()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Host.OpenTest();
        s.TypeTop("providers.testDialog.model", "gpt-image-1");
        s.Host.Key(PhysicalKey.Escape, "Escape");
        s.Host.Advance(300);
        Assert.True(s.Shows("providers.testDialog.imageOperation"));
        Assert.False(s.Shows("providers.testDialog.maxTokens"));
        Assert.Equal(ProviderTab.Models, s.Detail.Tab);
    }

    [Fact]
    public void A_refused_write_keeps_the_sheet_and_what_was_typed()
    {
        using var s = ProviderStage.OpenDetail("prov_openai"); // nothing answers the POST: 404
        s.Host.Click(Loc.T("providers.addModels"));
        s.Host.Settle("providers.addModelsDetail");
        Assert.Equal(136, s.Top("providers.modelIds").GetBoundingClientRect().Height, 1.0); // fits, so its label is not scrolled away
        s.TypeTop("providers.modelIds", "a-1");
        s.Host.Click(Loc.T("providers.addSelected", ("count", 1)));
        s.Sent("POST /api/providers/prov_openai/models");
        Assert.True(s.Shows("providers.addModelsDetail"));
        Assert.NotNull(JsonNode.Parse(s.Tap.Body("POST /api/providers/prov_openai/models")));
    }
}
