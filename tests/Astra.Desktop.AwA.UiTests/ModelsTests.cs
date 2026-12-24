using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Shell;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The model catalog's flows: create, sync, edit, price, delete.</summary>
public class ModelsTests
{
    private readonly List<(string Method, string Path, string Body)> _log = [];

    private JsonElement Sent(string method) => JsonDocument.Parse(_log.Last(r => r.Method == method).Body).RootElement;

    private Scenes.Running Detail(string json, string id) => new(Scenes.AreaPage(AppRoute.ModelDetail, id, Scenes.Fixtures().Override("/api/models/" + id, json),
        r => r.Method == HttpMethod.Get ? null : r.Method == HttpMethod.Delete ? new HttpResponseMessage(System.Net.HttpStatusCode.NoContent) : Scenes.AreaJson(json), log: _log));

    [Fact]
    public void A_new_model_is_created_and_opened()
    {
        using var page = new Scenes.Running(Scenes.AreaPage(AppRoute.Models, null, Scenes.Fixtures().Override("/api/models/my-model-1", Scenes.UserModelJson),
            r => r.Method == HttpMethod.Post ? Scenes.AreaJson(Scenes.UserModelJson) : null, log: _log));
        page.Click(Loc.T("models.new"));
        page.Type(Loc.T("models.field.id"), "my-model-1");
        page.Type(Loc.T("models.field.vendor"), "acme", 1); // the first is the table's column
        page.Type(Loc.T("models.field.inputPrice"), "0.000003");
        page.Click(Loc.T("common.create"));
        page.Settle();
        Assert.Equal("my-model-1", Sent("POST").GetProperty("id").GetString());
        Assert.Contains("0.000003", _log[^1].Body, StringComparison.Ordinal);
        Assert.True(page.Has(Loc.T("models.section.basic")));
    }

    [Fact]
    public void The_sync_applies_the_ticked_changes()
    {
        using var page = new Scenes.Running(Scenes.AreaPage(AppRoute.Models, null, Scenes.Fixtures(), r => r.RequestUri!.AbsolutePath switch
        {
            "/api/models/sync/preview" => Scenes.AreaJson(Scenes.SyncPreviewJson),
            "/api/models/sync/apply" => Scenes.AreaJson("""{"applied":5}"""),
            _ => null,
        }, log: _log));
        page.Click(Loc.T("models.sync"));
        page.Click(Loc.T("models.sync.check"));
        page.Settle();
        var apply = page.Host.All(e => e.IsFocusable && TestHost.TextOf(e).StartsWith(Loc.T("models.sync.apply", ("count", 5))[..2], StringComparison.Ordinal))[^1];
        page.Host.Click(apply);
        page.Settle();
        var sent = _log[^1];
        Assert.Equal("/api/models/sync/apply", sent.Path);
        // A change that would overwrite the user's own edit starts unticked.
        Assert.DoesNotContain("\"c4\"", sent.Body, StringComparison.Ordinal);
        Assert.Contains("\"c1\"", sent.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void An_edit_is_saved_or_reverted()
    {
        using var page = Detail(Scenes.SeedModelJson, "gpt-4.1");
        page.Type(Loc.T("models.field.displayName"), "Renamed");
        page.Click(Loc.T("common.revert"));
        Assert.Equal("GPT-4.1", Scenes.ValueOf(page.Host.Control(Loc.T("models.field.displayName"))));
        page.Type(Loc.T("models.field.displayName"), "Renamed");
        page.Click(Loc.T("common.save"));
        page.Settle();
        Assert.Equal("Renamed", Sent("PUT").GetProperty("displayName").GetString());
        page.Toast(Loc.T("common.saved"));
    }

    [Fact]
    public void A_provider_price_is_edited_in_its_sheet()
    {
        using var page = Detail(Scenes.SeedModelJson, "gpt-4.1");
        page.Click(Loc.T("common.edit"));
        var output = page.Host.All(e => e.IsFocusable && e.GetAttribute("aria-label") == "output").Last(e => Scenes.ValueOf(e) == "8"); // the sheet's, after the page's own editor
        page.Host.Type(output, "9.5");
        page.Host.Click(page.Host.All(e => e.IsFocusable && TestHost.TextOf(e) == Loc.T("common.save"))[^1]);
        page.Settle();
        Assert.Contains("/prices/openai", _log[^1].Path, StringComparison.Ordinal);
        Assert.Equal(9.5m, Sent("PUT").GetProperty("pricing").GetProperty("base").GetProperty("output").GetDecimal());
        Assert.False(page.Has(Loc.T("models.priceSheetDetail")));
    }

    [Fact]
    public void Deleting_asks_first()
    {
        using var page = Detail(Scenes.UserModelJson, "my-model-1");
        page.Click(Loc.T("common.delete"));
        page.Host.Advance(600);
        Assert.Empty(_log);
        page.Click(Loc.T("common.delete"));
        page.Settle();
        page.Host.Until(() => _log.Count > 0);
        Assert.Equal(("DELETE", "/api/models/my-model-1"), (_log[0].Method, _log[0].Path));
    }
}

/// <summary>The price editor: numbers are kept as they were typed, rules are only added by their dialog.</summary>
public class PricingTests
{
    private static (TestHost Host, PricingStage Stage) Open(JsonNode? value = null, bool allowEmpty = false, bool readOnly = false)
    {
        var host = new TestHost();
        var stage = new PricingStage { Start = value, AllowEmpty = allowEmpty, IsReadOnly = readOnly };
        host.Mount(stage);
        return (host, stage);
    }

    [Theory]
    [InlineData("0.000003", "0.000003")]
    [InlineData("1.", "1")]
    [InlineData("1e-7", "0.0000001")]
    public void A_price_is_exact_and_its_text_is_left_alone(string typed, string stored)
    {
        var (host, stage) = Open(JsonNode.Parse("""{"base":{"input":3}}"""));
        using var _ = host;
        host.Type(host.Control("input"), typed);
        Assert.Equal(typed, Scenes.ValueOf(host.Control("input")));
        Assert.Equal(stored, stage.Value!["base"]!["input"]!.ToJsonString());
    }

    [Fact]
    public void Text_that_is_no_number_changes_nothing_and_an_empty_box_is_no_price()
    {
        var (host, stage) = Open(JsonNode.Parse("""{"base":{"input":3,"output":4}}"""));
        using var _ = host;
        host.Type(host.Control("input"), "3,5");
        Assert.Equal(0, stage.Changes);
        host.Type(host.Control("output"), "5");
        host.Key(PhysicalKey.Backspace, "Backspace");
        Assert.Equal(2, stage.Changes);
        Assert.Null(stage.Value!["base"]!["output"]);
        Assert.Equal("3", stage.Value!["base"]!["input"]!.ToJsonString());
    }

    [Fact]
    public void A_rule_is_added_by_its_dialog_and_not_by_cancelling_it()
    {
        var (host, stage) = Open(JsonNode.Parse("""{"base":{"input":3}}"""));
        using var _ = host;
        host.Click(Loc.T("pricing.addWindow"));
        host.Advance(500);
        host.Click(Loc.T("common.cancel"));
        host.Advance(800);
        Assert.Equal(0, stage.Changes);

        host.Click(Loc.T("pricing.addWindow"));
        host.Advance(500);
        host.Type(host.Control(Loc.T("pricing.start")), "25:99");
        Assert.Throws<InvalidOperationException>(() => host.Control(Loc.T("common.add")));
        host.Type(host.Control(Loc.T("pricing.start")), "00:30");
        host.Type(host.Control(Loc.T("pricing.name")), "night");
        host.Click(Loc.T("common.add"));
        host.Advance(800);
        Assert.Equal("night", stage.Value!["time_windows"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("night", Scenes.ValueOf(host.Control(Loc.T("pricing.name"))));
        host.Click(Loc.T("common.delete"));
        Assert.False(stage.Value!["time_windows"] is JsonArray { Count: > 0 });
    }

    [Fact]
    public void A_missing_price_is_added_and_removed()
    {
        var (host, stage) = Open(allowEmpty: true);
        using var _ = host;
        Assert.Contains(Loc.T("pricing.none"), host.Text());
        host.Click(Loc.T("pricing.add"));
        host.Advance(500);
        host.Type(host.Control("input"), "2");
        host.Click(Loc.T("common.add"));
        host.Advance(800);
        Assert.Equal("2", stage.Value!["base"]!["input"]!.ToJsonString());
        host.Click(Loc.T("pricing.remove"));
        Assert.Null(stage.Value);
        Assert.Contains(Loc.T("pricing.none"), host.Text());
    }

    [Fact]
    public void Read_only_offers_no_edit()
    {
        var (host, _) = Open(JsonNode.Parse("""{"base":{"input":3},"service_tiers":{"flex":{"multiplier":0.5}}}"""), allowEmpty: true, readOnly: true);
        using var _ = host;
        foreach (var key in new[] { "pricing.addTier", "pricing.addWindow", "pricing.addServiceTier", "pricing.remove", "common.delete" })
            Assert.Throws<InvalidOperationException>(() => host.Control(Loc.T(key)));
    }

    [Fact]
    public void Json_is_applied_once_it_is_valid()
    {
        var (host, stage) = Open(JsonNode.Parse("""{"base":{"input":3}}"""));
        using var _ = host;
        host.Click(host.All(e => e.IsFocusable && TestHost.TextOf(e) == "JSON")[0]);
        host.Advance(300);
        var area = host.All(e => e.Tag == "textarea")[0];
        host.Type(area, """{"base":{"input":""");
        Assert.Equal(0, stage.Changes);
        host.Type(area, """{"base":{"input":7}}""");
        Assert.Equal("7", stage.Value!["base"]!["input"]!.ToJsonString());
    }
}

/// <summary>The editor in a page that stores what it reports.</summary>
internal sealed partial class PricingStage : Component
{
    private readonly State<JsonNode?> _value = new((JsonNode?)null);
    private bool _started;

    public JsonNode? Start { get; set; }

    public bool AllowEmpty { get; set; }

    public bool IsReadOnly { get; set; }

    public int Changes { get; private set; }

    public JsonNode? Value => _value.Peek();

    protected override Node Build()
    {
        if (!_started)
        {
            _started = true;
            Reactive.Untrack(() => _value.Value = Start);
        }
        return new Div
        {
            Class = "h-full overflow-y-auto bg-background p-4",
            Children =
            [
                new PricingEditor
                {
                    Value = _value.Value, AllowEmpty = AllowEmpty, IsReadOnly = IsReadOnly,
                    Changed = v => { Changes++; _value.Value = v; },
                },
                new Components.Kit.OverlayHost(),
            ],
        };
    }
}
