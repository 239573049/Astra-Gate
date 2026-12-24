using System.Text.Json;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.UiTests;

/// <summary>The smart routing form: what it shows for a draft, what it sends, and what a refusal looks like.</summary>
public class SmartRoutingTests
{
    private readonly List<(string Method, string Path, string Body)> _log = [];

    private Scenes.Running Open(string settings, Func<HttpRequestMessage, HttpResponseMessage?>? answer = null) => new(Scenes.RoutingScene(settings, log: _log, answer: answer));

    private JsonElement Sent() => JsonDocument.Parse(_log.Last(r => r.Method == "PUT").Body).RootElement;

    private static HttpResponseMessage? Accept(HttpRequestMessage request) => request.Method == HttpMethod.Put ? Scenes.AreaJson(RoutingData.Configured) : null;

    [Fact]
    public void Grades_are_renamed_moved_added_and_removed_and_saved_together()
    {
        using var page = Open(RoutingData.Configured, Accept);
        Assert.False(page.Has(Loc.T("smartRouting.discard")));
        page.Type(Loc.T("smartRouting.grade.name"), "Tiny");
        page.Click(Loc.T("smartRouting.grade.down"));
        page.Click(Loc.T("smartRouting.grade.add"));
        page.Click(Loc.T("smartRouting.grade.remove"), 2);
        page.Pick(Loc.T("smartRouting.grade.model"), "gpt-5", 2); // a select is found twice: its box and its button
        page.Click(Loc.T("common.save"));
        page.Settle();
        var grades = Sent().GetProperty("grades");
        Assert.Equal(["medium", "simple"], grades.EnumerateArray().Take(2).Select(g => g.GetProperty("id").GetString()));
        Assert.Equal(("Tiny", "gpt-5"), (grades[1].GetProperty("name").GetString(), grades[1].GetProperty("model").GetString()));
        Assert.Equal(3, grades.GetArrayLength());
        page.Toast(Loc.T("common.saved"));
        Assert.False(page.Has(Loc.T("smartRouting.discard")));
    }

    [Fact]
    public void A_missing_number_blocks_the_save_and_discard_brings_the_saved_one_back()
    {
        using var page = Open(RoutingData.Configured, Accept);
        page.Type(Loc.T("smartRouting.judge.timeout"), "9");
        page.Host.Key(AwAUI.Platform.PhysicalKey.Backspace, "Backspace");
        Assert.True(page.Has(Loc.T("smartRouting.numberMissing")));
        Assert.Throws<InvalidOperationException>(() => page.Host.Control(Loc.T("common.save")));
        Assert.Throws<InvalidOperationException>(() => page.Host.Control(Loc.T("smartRouting.enable")));
        page.Click(Loc.T("smartRouting.discard"));
        Assert.False(page.Has(Loc.T("smartRouting.numberMissing")));
        Assert.Equal("2000", Scenes.ValueOf(page.Host.Control(Loc.T("smartRouting.judge.timeout"))));
        // A double arrives as the number it was written as.
        Assert.Equal("0.6", Scenes.ValueOf(page.Host.Control(Loc.T("smartRouting.rules.minConfidence"))));
        page.Host.Control(Loc.T("smartRouting.rules.minConfidence")).Focus();
        page.Host.Key(AwAUI.Platform.PhysicalKey.ArrowUp, "ArrowUp");
        Assert.Equal("0.65", Scenes.ValueOf(page.Host.Control(Loc.T("smartRouting.rules.minConfidence"))));
    }

    [Fact]
    public void Another_host_drops_the_saved_key()
    {
        using var page = Open(RoutingData.Configured, Accept);
        page.Pick(Loc.T("smartRouting.judge.service"), Loc.T("smartRouting.preset.typesafe"));
        Assert.True(page.Has(Loc.T("smartRouting.judge.keyDropped")));
        page.Type(Loc.T("smartRouting.judge.apiKey"), "sk-new");
        Assert.False(page.Has(Loc.T("smartRouting.judge.keyDropped")));
        page.Click(Loc.T("smartRouting.judge.protocol.openai"));
        Assert.True(page.Has(Loc.T("smartRouting.judge.openaiDraft")));
        page.Click(Loc.T("smartRouting.rules.mode.turn"));
        Assert.False(page.Has(Loc.T("smartRouting.rules.ttl")));
    }

    [Fact]
    public void A_refused_switch_stays_off_and_says_why()
    {
        using var page = Open(RoutingData.Unconfigured);
        page.Click(Loc.T("smartRouting.enable"));
        page.Settle();
        Assert.True(Sent().GetProperty("enabled").GetBoolean());
        Assert.True(page.Has(Loc.T("smartRouting.problems")));
        Assert.Equal("false", page.Host.Control(Loc.T("smartRouting.enable")).GetAttribute("aria-checked"));
    }

    [Fact]
    public void A_failed_load_and_a_failed_test_say_so()
    {
        using (var page = Open(RoutingData.Configured, r => r.Method == HttpMethod.Post
            ? Scenes.AreaJson("""{"ok":false,"failure":"timeout","message":"no answer in 2000 ms","newConnection":true,"latencyMs":2000,"limitMs":2000,"inputTokens":0,"outputTokens":0}""") : null))
        {
            page.Type(Loc.T("smartRouting.test.title"), "hello");
            page.Click(Loc.T("smartRouting.test.run"));
            page.Host.Until(() => page.Has("no answer in 2000 ms"));
            Assert.True(page.Has(Loc.T("smartRouting.test.connecting")));
        }
        using var failed = new Scenes.Running(Scenes.AreaPage(Shell.AppRoute.SmartRouting, null, Scenes.Fixtures().Override("/api/smart-routing", """{"error":"no database"}""", 500), null));
        Assert.True(failed.Has(Loc.T("smartRouting.loadFailed")));
        Assert.True(failed.Has("no database"));
    }
}
