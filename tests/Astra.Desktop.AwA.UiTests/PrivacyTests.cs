using System.Text.Json;
using Astra.Desktop.Components.Privacy;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.UiTests;

/// <summary>What the privacy pages send and show when they are used.</summary>
public class PrivacyTests
{
    private readonly List<(string Method, string Path, string Body)> _log = [];

    private Scenes.Running Open(string? tab, FixtureSet? fixtures = null) => new(Scenes.PrivacyScene(tab, fixtures ?? Scenes.Privacy(), log: _log));

    private JsonElement Sent(string method)
    {
        var (_, _, body) = _log.Last(r => r.Method == method);
        return JsonDocument.Parse(body).RootElement;
    }

    [Fact]
    public void A_policy_switch_sends_the_whole_policy_and_shows_what_was_saved()
    {
        using var page = Open(null);
        page.Click(Loc.T("settings.privacy.recordSamples"));
        page.Settle();
        var sent = Sent("PUT");
        Assert.False(sent.GetProperty("recordSamples").GetBoolean());
        Assert.True(sent.GetProperty("enabled").GetBoolean());
        Assert.Equal(2, sent.GetProperty("customRules").GetArrayLength());
        // Full samples need samples: with them off the switch cannot be used.
        Assert.False(page.Host.All(e => e.GetAttribute("aria-label") == Loc.T("settings.privacy.recordFullSamples"))[0].IsFocusable);
        page.Pick(Loc.T("settings.privacy.defaultAction"), Loc.T("settings.privacy.action.block"));
        page.Settle();
        Assert.Equal("block", Sent("PUT").GetProperty("defaultAction").GetString());
    }

    [Fact]
    public void Categories_and_custom_rules_are_edited_in_place()
    {
        using var page = Open("rules");
        page.Click(Loc.T("settings.privacy.enableCategory"));
        page.Settle();
        Assert.Equal("redact", Sent("PUT").GetProperty("categoryActions").GetProperty("jwt").GetString());
        page.Pick(Loc.T("settings.privacy.category.email"), Loc.T("settings.privacy.action.warn"));
        page.Settle();
        Assert.Equal("warn", Sent("PUT").GetProperty("categoryActions").GetProperty("email").GetString());

        page.Click("Employee no.");
        page.Settle();
        Assert.True(Sent("PUT").GetProperty("customRules")[1].GetProperty("enabled").GetBoolean());
        page.Click($"{Loc.T("common.delete")} Internal ticket id");
        page.Click(Loc.T("common.delete"));
        page.Settle();
        Assert.Equal(1, Sent("PUT").GetProperty("customRules").GetArrayLength());
        Assert.False(page.Has("Internal ticket id"));
    }

    [Fact]
    public void A_rule_starts_from_a_template_and_a_bad_pattern_is_refused_before_it_is_sent()
    {
        using var page = Open("rules");
        page.Click(Loc.T("settings.privacy.addRule"));
        var template = Core.Privacy.PrivacyRuleTemplates.All[0];
        page.Pick(Loc.T("settings.privacy.ruleTemplates"), Loc.T(template.NameKey));
        page.Type(Loc.T("settings.privacy.rulePattern"), "([");
        page.Click(Loc.T("common.create"));
        Assert.True(page.Has(Loc.T("settings.privacy.invalidPattern")));
        Assert.Empty(_log);
        page.Type(Loc.T("settings.privacy.rulePattern"), "ORD-\\d+");
        page.Click(Loc.T("common.create"));
        page.Settle();
        var rule = Sent("PUT").GetProperty("customRules")[2];
        Assert.Equal((Loc.T(template.NameKey), "ORD-\\d+"), (rule.GetProperty("name").GetString(), rule.GetProperty("pattern").GetString()));
        Assert.False(page.Has(Loc.T("settings.privacy.rulePatternHint")));
        Assert.True(page.Has("ORD-\\d+"));
    }

    [Fact]
    public void The_log_filters_searches_pages_and_clears()
    {
        var fixtures = Scenes.Privacy().Override("/api/privacy/events", Scenes.PrivacyEvents(total: 137));
        var urls = new List<string>();
        using var page = new Scenes.Running(Scenes.AreaPage(Shell.AppRoute.Privacy, "logs", fixtures, request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/privacy/events") urls.Add(request.RequestUri.Query);
            return request.Method == HttpMethod.Delete ? Scenes.AreaJson("""{"cleared":137}""") : null;
        }));
        page.Click("3");
        page.Settle();
        Assert.Contains("page=3", urls[^1], StringComparison.Ordinal);

        // A field, then its values; the filter starts at page 1 again.
        page.Pick(Loc.T("requests.addFilter"), Core.Privacy.PrivacyEventFilters.Label(Core.Privacy.PrivacyFilter.Action).Text);
        page.Choose(Loc.T("settings.privacy.action.block"));
        page.Settle();
        Assert.Contains("action=block", urls[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("page=3", urls[^1], StringComparison.Ordinal);
        Assert.False(page.Has(Loc.T("requests.noFilters")));
        page.Click(Loc.T("requests.clearFilters"));
        page.Settle();
        Assert.True(page.Has(Loc.T("requests.noFilters")));

        page.Type(Loc.T("requests.searchModel"), "gpt");
        page.Host.Until(() => urls[^1].Contains("gpt", StringComparison.Ordinal));
        page.Settle();
        page.Click(Loc.T("privacy.logs.clear"));
        page.Click(Loc.T("privacy.logs.clear"), 1);
        page.Settle();
        Assert.True(page.Has(Loc.T("privacy.logs.cleared", ("count", "137"))));
    }

    [Fact]
    public void A_row_opens_its_request()
    {
        var opened = new List<string>();
        PrivacyEventLogView.RequestOpener = (_, id) => opened.Add(id);
        try
        {
            using var page = Open("logs");
            page.Click(Loc.T("privacy.logs.viewRequest", ("model", "gpt-5")));
            page.Host.Control(Loc.T("privacy.logs.viewRequest", ("model", "req_a4"))).Focus();
            page.Host.Key(AwAUI.Platform.PhysicalKey.Enter, "Enter");
            Assert.Equal(["req_a2", "req_a4"], opened);
        }
        finally { PrivacyEventLogView.RequestOpener = null; }
    }

    [Fact]
    public void The_tabs_keep_their_state_in_the_page()
    {
        using var page = Open(null);
        page.Click(Loc.T("privacy.tab.rules"));
        Assert.True(page.Has(Loc.T("settings.privacy.customRules")));
        Assert.False(page.Has(Loc.T("privacy.stats")));
        page.Click(Loc.T("privacy.tab.overview"), 1); // the first is the sidebar's
        page.Settle();
        Assert.True(page.Has(Loc.T("privacy.stats")));
    }
}
