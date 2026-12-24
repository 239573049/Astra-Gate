using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.ProviderDetail;
using Astra.Desktop.Pages.Providers;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.Platform;
using UiRole = AwAUI.UI.Role;

namespace Astra.Desktop.UiTests;

/// <summary>Answers chosen requests itself (keyed "METHOD /path") and records every write; the rest is the fixture set's.</summary>
internal sealed class RequestTap(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly Lock _gate = new();
    private readonly List<(string Call, string Body)> _calls = [];

    public Dictionary<string, string> Answers { get; } = [];

    /// <summary>The writes so far.</summary>
    public List<(string Call, string Body)> Calls
    {
        get { lock (_gate) return [.. _calls]; }
    }

    public int Count(string call) => Calls.Count(c => c.Call == call);

    /// <summary>The body of the only request of that kind.</summary>
    public string Body(string call) => Assert.Single(Calls, c => c.Call == call).Body;

    public JsonNode Json(string call) => JsonNode.Parse(Body(call))!;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = $"{request.Method} {request.RequestUri!.AbsolutePath}";
        if (request.Method != HttpMethod.Get)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (_gate) _calls.Add((call, body));
        }
        return Answers.TryGetValue(call, out var json)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
            : await base.SendAsync(request, cancellationToken);
    }
}

/// <summary>The app's shell on the providers page or a provider's page, with the writes recorded.</summary>
internal sealed class ProviderStage : IDisposable
{
    private ProviderStage(ShellViewModel shell, RequestTap tap, int width)
    {
        (Shell, Tap) = (shell, tap);
        Host = new TestHost(width);
        Host.Mount(new ShellView { Shell = shell });
        Settle();
    }

    public TestHost Host { get; }

    public ShellViewModel Shell { get; }

    public RequestTap Tap { get; }

    public NullFeedback Feedback => (NullFeedback)Shell.Context.Feedback;

    public ProviderDetailPage Detail => (ProviderDetailPage)Shell.Navigator.Current;

    public ProvidersViewModel List => (ProvidersViewModel)Shell.Navigator.Current;

    public static ProviderStage OpenList(FixtureSet? fixtures = null, int width = 1440)
    {
        var fx = fixtures ?? Scenes.Fixtures();
        var tap = new RequestTap(fx.Handler());
        var api = Scenes.FixtureApi(tap);
        var context = PageContext.Create(api, UiThread.Instance, clock: new FixedClock(fx.Now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        var shell = new ShellViewModel(DesktopPrefs.InMemory(), connection, context, AppModules.All);
        shell.Navigator.Navigate(AppRoute.Providers);
        return new ProviderStage(shell, tap, width);
    }

    public static ProviderStage OpenDetail(string id, FixtureSet? fixtures = null, Scenes.PdTestStream test = Scenes.PdTestStream.Done)
    {
        var fx = fixtures ?? Scenes.Fixtures();
        var tap = new RequestTap(new Scenes.PdTestHandler(fx.Handler(), test));
        return new ProviderStage(Scenes.DetailShell(id, tap, fx.Now), tap, 1440);
    }

    /// <summary>Waits for what is being asked and for what it starts.</summary>
    public void Settle()
    {
        Host.Await(Shell.Context.Queries.WhenIdleAsync());
        Host.Await(Shell.Navigator.Current.WhenSettledAsync());
        Host.Advance(600);
    }

    /// <summary>Waits until a write was sent and what follows it has settled.</summary>
    public void Sent(string call, int times = 1)
    {
        Host.Until(() => Tap.Count(call) >= times, what: call);
        Settle();
    }

    /// <summary>The topmost control of that name (a sheet's button over the page's).</summary>
    public AwAUI.UI.Element Top(string key)
    {
        var name = Loc.T(key);
        var found = Host.All(e => e.IsFocusable && (e.AriaLabel == name || TestHost.TextOf(e) == name));
        return found.Count > 0 ? found[^1] : throw new InvalidOperationException($"No control \"{name}\". On screen: {Host.Text()}");
    }

    public bool Shows(string key) => Host.Text().Contains(Loc.T(key), StringComparison.Ordinal);

    public void ClickTop(string key)
    {
        var element = Top(key);
        Host.Reveal(element);
        Host.Click(element);
        Host.Advance(300);
    }

    /// <summary>Types into the topmost box of that name; a button whose label follows the text fades to the new one meanwhile.</summary>
    public void TypeTop(string key, string text)
    {
        Host.Type(Top(key), text);
        Host.Advance(400);
    }

    public void Dispose()
    {
        Host.Dispose();
        Shell.Navigator.Current.Deactivate();
        Shell.Context.Queries.Dispose();
    }
}

/// <summary>The providers page and a provider's page, each flow driven once with pointer and keyboard up to the request it sends.</summary>
public class ProviderFlowTests
{
    private const string OpenAi = "/api/providers/prov_openai";

    private static string OpenAiJson(Action<JsonObject>? change = null) => Scenes.PdProviderJson("prov_openai", change ?? (_ => { }));

    // ---- the list

    [Fact]
    public void The_wizard_creates_a_provider_and_opens_it()
    {
        using var s = ProviderStage.OpenList(Scenes.Fixtures().Override("/api/provider-templates", """
            [{"id":"openai","version":1,"name":"OpenAI","category":"official","icon":"openai","endpoints":[{"protocol":"openai-chat","baseUrl":"https://api.openai.com/v1"}],"preferredUpstreamProtocols":["openai-chat"],"auth":{"scheme":"bearer"},"authScheme":"bearer","requiresApiKey":true,"models":["m1"],"priceKey":"openai"}]
            """));
        s.Tap.Answers["POST /api/providers"] = OpenAiJson();
        s.Host.Click(Loc.T("providers.add"));
        s.Host.Settle("providers.addTitle");
        s.Host.PickTemplate("OpenAI");
        s.TypeTop("providers.name", "Work");
        s.TypeTop("providers.apiKey", "sk-new");
        s.ClickTop("providers.create");
        s.Sent("POST /api/providers");

        var body = s.Tap.Json("POST /api/providers");
        Assert.Equal("openai", (string?)body["templateId"]);
        Assert.Equal("Work", (string?)body["name"]);
        Assert.Equal("sk-new", (string?)body["apiKey"]);
        Assert.Equal("prov_openai", s.Detail.Id);
        Assert.Empty(s.Host.Diagnostics);
    }

    [Fact]
    public void Importing_sends_the_new_entries_that_stayed_ticked()
    {
        using var s = ProviderStage.OpenList(Scenes.Fixtures().Override("/api/providers/import/sources", """
            [{"id":"cc-switch","name":"CC Switch","path":"~/x","found":true,"error":null,"items":[
              {"ref":"1","source":"cc-switch","name":"One","fromApp":"Codex","endpoints":[{"protocol":"openai-chat","baseUrl":"https://one.example/v1"}],"authScheme":"bearer","hasKey":true,"keyMasked":"sk-1","keyFingerprint":"a","models":[],"headers":[],"templateId":null,"status":"new","existing":null,"off":false,"skipReason":null,"ignoredFields":[]},
              {"ref":"2","source":"cc-switch","name":"Two","fromApp":"Codex","endpoints":[{"protocol":"openai-chat","baseUrl":"https://two.example/v1"}],"authScheme":"bearer","hasKey":true,"keyMasked":"sk-2","keyFingerprint":"b","models":[],"headers":[],"templateId":null,"status":"new","existing":null,"off":false,"skipReason":null,"ignoredFields":[]}]}]
            """));
        s.Tap.Answers["POST /api/providers/import"] = """{"added":[],"skipped":[]}""";
        s.Host.Click(Loc.T("providers.import"));
        s.Host.Settle("CC Switch");
        s.Host.Click("Two"); // both start ticked
        s.Host.Advance(400);
        s.Host.Click(Loc.T("import.selected", ("count", 1)));
        s.Sent("POST /api/providers/import");

        var chosen = Assert.Single(s.Tap.Json("POST /api/providers/import").AsArray());
        Assert.Contains("\"1\"", chosen!.ToJsonString());
        Assert.False(s.Shows("import.detail"));
    }

    [Fact]
    public void The_table_sorts_opens_a_provider_and_the_batch_bar_writes_once()
    {
        using var s = ProviderStage.OpenList();
        try
        {
            s.Host.Click(s.Host.All(e => e.IsFocusable && TestHost.TextOf(e) == Loc.T("providers.view.table"))[0]);
            s.Host.Advance(300);
            Assert.True(s.Shows("providers.col.ttft"));

            s.Tap.Answers["POST /api/providers/batch/enabled"] = """{"affected":2}""";
            s.Host.Click(Loc.T("providers.batch.toggle"));
            s.Host.Advance(300);
            s.Host.Click(Loc.T("providers.batch.selectAll"));
            s.Host.Advance(300);
            Assert.True(s.Host.Text().Contains(Loc.T("providers.batch.selected", ("count", 2)), StringComparison.Ordinal));
            s.Host.Click(Loc.T("providers.batch.disable"));
            s.Sent("POST /api/providers/batch/enabled");
            Assert.False((bool)s.Tap.Json("POST /api/providers/batch/enabled")["enabled"]!);
            Assert.Empty(s.List.SelectedIds);

            s.Host.Click(Loc.T("providers.batch.done"));
            s.Host.Advance(300);
            s.Host.Click("Anthropic");
            s.Settle();
            Assert.Equal("prov_anthropic", s.Detail.Id);
            Assert.Empty(s.Host.Diagnostics);
        }
        finally
        {
            ProvidersPrefs.View = ProvidersPrefs.GridView; // remembered for the whole run
        }
    }

    [Fact]
    public void A_cards_switch_and_test_button_do_not_open_the_provider()
    {
        using var s = ProviderStage.OpenList();
        s.Tap.Answers["PATCH " + OpenAi] = OpenAiJson(p => p["enabled"] = false);
        var card = s.Host.Control("OpenAI");
        s.Host.Click(s.Host.All(e => e.IsFocusable && e.AriaLabel == Loc.T("common.enabled"))[0]);
        s.Sent("PATCH " + OpenAi);
        Assert.Equal("""{"enabled":false}""", s.Tap.Body("PATCH " + OpenAi));
        Assert.IsType<ProvidersViewModel>(s.Shell.Navigator.Current);

        s.Host.Click(s.Host.Control(Loc.T("providers.test")));
        s.Host.Settle("providers.testDialog.subtitle");
        Assert.IsType<ProvidersViewModel>(s.Shell.Navigator.Current);
        s.ClickTop("common.close");
        s.Host.Advance(600);

        s.Host.Control("OpenAI").Focus();
        s.Host.Key(PhysicalKey.Enter, "Enter");
        s.Settle();
        Assert.Equal("prov_openai", s.Detail.Id);
        Assert.NotNull(card);
    }

    // ---- models

    [Fact]
    public void Models_are_added_and_mapped()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Tap.Answers[$"POST {OpenAi}/models"] = "[]";
        s.Tap.Answers[$"PUT {OpenAi}/model-map"] = OpenAiJson();
        s.Host.Click(Loc.T("providers.addModels"));
        s.Host.Settle("providers.addModelsDetail");
        s.TypeTop("providers.modelIds", "a-1, b-2");
        s.Host.Click(Loc.T("providers.addSelected", ("count", 2)));
        s.Sent($"POST {OpenAi}/models");
        Assert.Equal("""{"modelIds":["a-1","b-2"]}""", s.Tap.Body($"POST {OpenAi}/models"));

        var add = s.Host.Row(Loc.T("providers.modelMap.add"));
        s.Host.Reveal(add);
        s.Host.Click(s.Host.Row(Loc.T("providers.modelMap.add")));
        s.Host.Settle("providers.modelMap.addDetail");
        s.TypeTop("providers.modelMap.from", "asked");
        s.Host.Choose(Loc.T("providers.modelMap.to"), "gpt-5");
        s.ClickTop("common.save");
        s.Sent($"PUT {OpenAi}/model-map");
        Assert.Equal("gpt-5", (string?)s.Tap.Json($"PUT {OpenAi}/model-map")["map"]!["asked"]);
        Assert.False(s.Shows("providers.modelMap.addDetail"));
    }

    [Fact]
    public void A_models_name_is_overridden_and_the_row_switch_does_not_open_it()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        var model = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "providers", "prov_openai.models.json"));
        s.Tap.Answers[$"PATCH {OpenAi}/models/100"] = JsonNode.Parse(model)![0]!.ToJsonString();
        s.Host.Click(s.Host.All(e => e.IsFocusable && e.AriaLabel == Loc.T("common.enabled"))[0]);
        s.Sent($"PATCH {OpenAi}/models/100");
        Assert.Equal("""{"enabled":false}""", s.Tap.Body($"PATCH {OpenAi}/models/100"));
        Assert.False(s.Shows("providers.linkedModelHint"));

        s.Host.OpenModel("gpt-4.1");
        s.TypeTop("models.field.displayName", "Team model");
        s.ClickTop("common.save");
        s.Sent($"PATCH {OpenAi}/models/100", 2);
        Assert.Contains("Team model", s.Tap.Calls[^1].Body);
        Assert.False(s.Shows("providers.linkedModelHint"));
    }

    // ---- keys and quota

    [Fact]
    public void The_key_is_saved_and_a_second_one_is_added()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Tap.Answers["PATCH " + OpenAi] = OpenAiJson();
        s.Tap.Answers[$"POST {OpenAi}/keys"] = "[]";
        s.Host.OpenTab("providers.tab.apiKey");
        s.TypeTop("providers.apiKey", "sk-replaced");
        s.Host.Click(Loc.T("common.save"));
        s.Sent("PATCH " + OpenAi);
        Assert.Equal("""{"apiKey":"sk-replaced"}""", s.Tap.Body("PATCH " + OpenAi));

        s.ClickTop("providers.keys.add");
        s.Host.Settle("providers.keys.addTitle");
        // the sheet starts in the key's box: typing needs no click
        Assert.Equal("input", s.Host.Root.FocusManager.FocusedElement?.Tag);
        Assert.Equal(Loc.T("providers.apiKey"), s.Host.Root.FocusManager.FocusedElement?.AriaLabel);
        s.Host.Type(s.Host.Root.FocusManager.FocusedElement!, "sk-second");
        s.TypeTop("providers.keys.weight", "3");
        s.ClickTop("common.save");
        s.Sent($"POST {OpenAi}/keys");
        var key = s.Tap.Json($"POST {OpenAi}/keys");
        Assert.Equal("sk-second", (string?)key["key"]);
        Assert.Equal(3, (int)key["weight"]!);
    }

    [Fact]
    public void A_key_list_shows_its_rows_and_reorders_and_removes_them()
    {
        const string keys = """
            [{"id":"k1","providerId":"prov_openai","kind":"api_key","displayName":"Key 1","isCurrent":true,"enabled":true,"weight":1,"keyMasked":"sk-1","sortOrder":0},
             {"id":"k2","providerId":"prov_openai","kind":"api_key","displayName":"Key 2","isCurrent":false,"enabled":true,"weight":4,"keyMasked":"sk-2","sortOrder":1}]
            """;
        using var s = ProviderStage.OpenDetail("prov_openai", Scenes.PdUsage(Scenes.Fixtures(), "prov_openai")
            .Override(OpenAi, OpenAiJson(p => p["settings"] = new JsonObject { ["key_pool"] = true }))
            .Override(OpenAi + "/keys", keys)
            .Override(OpenAi + "/subscription-policy", """{"switchMode":"manual"}"""));
        s.Tap.Answers[$"PUT {OpenAi}/keys/order"] = keys;
        s.Tap.Answers[$"POST {OpenAi}/keys/k2/activate"] = keys;
        s.Tap.Answers[$"DELETE {OpenAi}/keys/k1"] = keys;
        s.Host.OpenTab("providers.tab.apiKey");
        s.Settle();
        Assert.Contains("Key 2", s.Host.Text());
        Assert.Contains("×4", s.Host.Text());

        s.Host.Click(Loc.T("providers.keys.moveDown"));
        s.Sent($"PUT {OpenAi}/keys/order");
        Assert.Contains("[\"k2\",\"k1\"]", s.Tap.Body($"PUT {OpenAi}/keys/order"));
        s.Host.Click(Loc.T("providers.keys.use"));
        s.Sent($"POST {OpenAi}/keys/k2/activate");
        s.Host.Click(s.Host.Control(Loc.T("common.delete")));
        s.Sent($"DELETE {OpenAi}/keys/k1");
    }

    [Fact]
    public void The_quota_query_is_tested_and_saved()
    {
        using var s = ProviderStage.OpenDetail("prov_anthropic", Scenes.PdUsage(Scenes.Fixtures(), "prov_anthropic"));
        const string at = "/api/providers/prov_anthropic";
        var saved = JsonNode.Parse(Scenes.PdProviderJson("prov_anthropic", _ => { }))!;
        s.Tap.Answers[$"PUT {at}/quota/config"] = new JsonObject { ["config"] = saved["quotaConfig"]!.DeepClone(), ["snapshot"] = saved["quota"]?.DeepClone() }.ToJsonString();
        s.Host.OpenTab("providers.tab.apiKey");
        s.Settle();
        s.TypeTop("providers.quota.timeout", "42");
        s.ClickTop("providers.quota.test");
        s.Sent($"POST {at}/quota/test");
        s.Host.Settle("providers.quota.rawResponse");
        s.Host.Key(PhysicalKey.Escape, "Escape");
        s.Host.Advance(1000);
        Assert.False(s.Shows("providers.quota.rawResponse"));

        s.ClickTop("common.save");
        s.Sent($"PUT {at}/quota/config");
        Assert.Equal(42, (int)s.Tap.Json($"PUT {at}/quota/config")["timeoutSec"]!);
    }

    // ---- settings

    [Fact]
    public void Settings_are_reverted_or_saved_as_the_fields_that_changed()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Tap.Answers["PATCH " + OpenAi] = OpenAiJson(p => p["name"] = "Renamed");
        s.Host.OpenTab("providers.tab.settings");
        s.TypeTop("providers.name", "Other");
        Assert.True(s.Detail.HoldsUnsavedWork);
        s.Host.Click(Loc.T("common.revert"));
        s.Host.Advance(300);
        Assert.False(s.Detail.HoldsUnsavedWork);
        Assert.False(s.Shows("common.unsaved"));

        s.TypeTop("providers.name", "Renamed");
        s.ClickTop("providers.addHeader");
        s.Host.Settle("providers.addHeaderDetail");
        s.TypeTop("providers.headerName", "X-Team");
        s.TypeTop("providers.headerValue", "blue");
        s.ClickTop("common.add");
        s.Host.Advance(600);
        s.ClickTop("providers.addEndpoint");
        s.Host.Settle("providers.addEndpointDetail");
        s.TypeTop("providers.baseUrl", "https://extra.example/v1");
        s.ClickTop("common.add");
        s.Host.Advance(600);
        s.Host.Click(s.Top("common.save")); // the bar's
        s.Sent("PATCH " + OpenAi);

        var patch = s.Tap.Json("PATCH " + OpenAi).AsObject();
        Assert.Equal(["endpoints", "extraHeaders", "name"], patch.Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.Equal("Renamed", (string?)patch["name"]);
        Assert.Equal("blue", (string?)patch["extraHeaders"]!["X-Team"]);
        Assert.Equal("https://extra.example/v1", (string?)patch["endpoints"]![2]!["baseUrl"]);
    }

    // ---- the header's menu

    [Fact]
    public void The_template_is_switched()
    {
        using var s = ProviderStage.OpenDetail("prov_openai", Scenes.Fixtures().Override("/api/provider-templates", """
            [{"id":"openai","version":1,"name":"OpenAI","category":"official","icon":"openai","endpoints":[{"protocol":"openai-chat","baseUrl":"https://api.openai.com/v1"}],"preferredUpstreamProtocols":["openai-chat"],"auth":{"scheme":"bearer"},"authScheme":"bearer","requiresApiKey":true,"models":[],"priceKey":"openai"},
             {"id":"deepseek","version":1,"name":"DeepSeek","category":"cn","icon":"deepseek","endpoints":[{"protocol":"openai-chat","baseUrl":"https://api.deepseek.com/v1"}],"preferredUpstreamProtocols":["openai-chat"],"auth":{"scheme":"bearer"},"authScheme":"bearer","requiresApiKey":true,"models":[],"priceKey":"deepseek"}]
            """));
        s.Tap.Answers[$"POST {OpenAi}/template-switch"] = OpenAiJson();
        s.Host.More("providers.templateSwitch");
        s.Host.Settle("providers.templateSwitchEndpoints");
        s.Host.Choose(Loc.T("providers.templateSwitchTarget"), "DeepSeek");
        Assert.Contains("https://api.deepseek.com/v1", s.Host.Text());
        s.ClickTop("common.apply");
        s.Sent($"POST {OpenAi}/template-switch");
        Assert.Equal("deepseek", (string?)s.Tap.Json($"POST {OpenAi}/template-switch")["templateId"]);
    }

    [Fact]
    public void Duplicating_opens_the_copy_and_deleting_asks_first()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Feedback.Answer = false;
        s.Host.More("common.delete");
        s.Settle();
        Assert.Empty(s.Tap.Calls);

        s.Tap.Answers[$"POST {OpenAi}/duplicate"] = Scenes.PdProviderJson("prov_anthropic", _ => { });
        s.Host.More("providers.duplicate");
        s.Sent($"POST {OpenAi}/duplicate");
        Assert.Equal("prov_anthropic", s.Detail.Id);

        s.Feedback.Answer = true;
        s.Tap.Answers["DELETE /api/providers/prov_anthropic"] = "{}";
        s.Host.More("common.delete");
        s.Sent("DELETE /api/providers/prov_anthropic");
        Assert.IsType<ProvidersViewModel>(s.Shell.Navigator.Current);
    }

    // ---- the connection test

    [Fact]
    public void The_model_picker_works_from_the_keyboard_and_escape_closes_only_its_list()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Host.OpenTest();
        var box = s.Top("providers.testDialog.model");
        List<AwAUI.UI.Element> Options() => s.Host.All(e => e.Role == UiRole.Option);
        s.Host.Click(box);
        s.Host.Advance(300);
        Assert.Equal(4, Options().Count);
        s.Host.Key(PhysicalKey.Escape, "Escape");
        s.Host.Advance(300);
        Assert.Empty(Options());
        Assert.True(s.Shows("providers.testDialog.subtitle"));

        s.Host.Type(box, "4.1");
        s.Host.Advance(300);
        Assert.Equal(["gpt-4.1", "gpt-4.1-mini"], Options().Select(o => o.AriaLabel));
        s.Host.Key(PhysicalKey.ArrowDown, "ArrowDown");
        s.Host.Key(PhysicalKey.Enter, "Enter");
        s.Host.Advance(300);
        Assert.Empty(Options());
        s.ClickTop("providers.testDialog.start");
        s.Sent($"POST {OpenAi}/test");
        Assert.Equal("gpt-4.1-mini", (string?)s.Tap.Json($"POST {OpenAi}/test")["modelId"]);
        s.Host.Settle("the connection works. (gpt-4.1-mini)");
    }

    [Fact]
    public void A_running_test_holds_the_dialog_until_it_is_stopped()
    {
        using var s = ProviderStage.OpenDetail("prov_openai", test: Scenes.PdTestStream.Running);
        s.Host.OpenTest();
        s.ClickTop("providers.testDialog.start");
        s.Host.Settle("The user asks");
        s.Host.Key(PhysicalKey.Escape, "Escape");
        s.Host.Advance(600);
        Assert.True(s.Shows("providers.testDialog.subtitle"));
        s.ClickTop("providers.testDialog.stop");
        s.Host.Until(() => s.Shows("providers.testDialog.retest"), what: "stopped");
        s.ClickTop("common.close");
        s.Host.Advance(600);
        Assert.False(s.Shows("providers.testDialog.subtitle"));
    }

    [Fact]
    public void A_batch_tests_the_ticked_models_and_shows_one_result_in_full()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Host.OpenTest();
        s.Host.Click(Loc.T("providers.testDialog.modeBatch"));
        s.Host.Advance(300);
        s.Host.Click(s.Host.All(e => e.Role == UiRole.CheckBox && e.AriaLabel == "o4-mini")[^1]);
        s.Host.Click(s.Host.All(e => e.Role == UiRole.CheckBox && e.AriaLabel == "gpt-5")[^1]);
        s.Host.Advance(300);
        var count = s.Host.All(e => e.Role == UiRole.CheckBox && e.AriaLabel is "gpt-4.1" or "gpt-4.1-mini" or "o4-mini" or "gpt-5").Count;
        Assert.Equal(4, count);
        s.Host.Click(Loc.T("providers.testDialog.testN", ("count", 2)));
        s.Host.Settle(Loc.T("providers.testDialog.progressDone", ("total", 2), ("ok", 2), ("failed", 0)));
        Assert.Equal(["gpt-5", "o4-mini"], s.Tap.Calls.Where(c => c.Call == $"POST {OpenAi}/test").Select(c => (string?)JsonNode.Parse(c.Body)!["modelId"]).Order(StringComparer.Ordinal));

        var view = s.Host.All(e => e.IsFocusable && TestHost.TextOf(e) == Loc.T("providers.testDialog.view"))[0];
        s.Host.Reveal(view);
        s.Host.Click(view);
        s.Host.Settle("the connection works");
        s.ClickTop("common.back");
        Assert.True(s.Shows("providers.testDialog.ownFilter"));
        Assert.Empty(s.Host.Diagnostics);
    }
}
