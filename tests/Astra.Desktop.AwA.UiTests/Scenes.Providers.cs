using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;

namespace Astra.Desktop.UiTests;

/// <summary>
/// Scenes of the Providers page (plan avalonia-page-inventory §5.4): the list in its states, the add wizard's steps and the import sheet.
/// The web side captures <c>providers__data</c> and <c>providers__empty</c>; the others have no web counterpart yet and are for review.
/// </summary>
public static partial class Scenes
{
    static partial void AddProviders(Dictionary<string, Func<Scene>> d)
    {
        d["providers__data"] = () => Page(AppRoute.Providers, Fixtures());
        d["providers__empty"] = () => Page(AppRoute.Providers, Fixtures().Override("/api/providers", "[]"));
        d["providers__error"] = () => Page(AppRoute.Providers, Fixtures().Override("/api/providers", "{\"error\":\"boom\"}", 500));
        d["providers__states"] = () => Page(AppRoute.Providers, Fixtures().Override("/api/providers", StatesJson()));
        d["providers__loading"] = () => ProvidersLoading();

        // The app menu's "New provider" opens Providers with the parameter "new".
        d["providers__add-wizard-1"] = () => Page(AppRoute.Providers, Fixtures().WithTemplates(), param: "new", prepare: host => host.Settle("providers.addTitle"));
        d["providers__add-wizard-1-search"] = () => Wizard(host => host.Type(host.Control(Loc.T("providers.searchTemplates")), "claude"));
        d["providers__add-wizard-2"] = () => Wizard(host =>
        {
            host.PickTemplate("OpenAI");
            host.Type(host.Control("API Key"), "sk-proj-1234567890");
        });
        d["providers__add-wizard-2-more"] = () => Wizard(host =>
        {
            host.PickTemplate("OpenAI");
            host.Type(host.Control("API Key"), "sk-proj-1234567890");
            host.Click(Loc.T("providers.moreOptions"));
        });
        d["providers__add-wizard-custom"] = () => Wizard(host => host.PickTemplate(Loc.T("providers.custom")));
        d["providers__add-wizard-subscription"] = () => Wizard(host => host.PickTemplate("Claude 订阅"));
        d["providers__add-wizard-alternative"] = () => Wizard(host => host.PickTemplate("Zhipu GLM"));
        d["providers__import-sheet"] = () => Page(AppRoute.Providers, Fixtures().Override("/api/providers/import/sources", ImportJson()), prepare: host =>
        {
            host.Click(Loc.T("providers.import"));
            host.Settle("CC Switch");
        });
    }

    // The add wizard, opened from the header and driven like a person does.
    private static Scene Wizard(Action<TestHost> drive) => Page(AppRoute.Providers, Fixtures().WithTemplates(), prepare: host =>
    {
        host.Click(Loc.T("providers.add"));
        host.Settle("providers.addTitle");
        drive(host);
        host.Advance(600);
    });

    /// <summary>Waits until a text (an i18n key or the text itself) shows and its entrance has ended.</summary>
    internal static void Settle(this TestHost host, string text)
    {
        host.Until(() => host.Text().Contains(Loc.T(text), StringComparison.Ordinal), what: text);
        host.Advance(600);
    }

    /// <summary>Scrolls <paramref name="element"/> into view, so a click on its middle reaches it.</summary>
    internal static void Reveal(this TestHost host, AwAUI.UI.Element element)
    {
        // a card that only clips counts as a scroll container too: every ancestor is asked, not the nearest one
        for (var e = element.Parent; e is not null; e = e.Parent) _ = e.ScrollController.ScrollIntoView(element, AwAUI.UI.ScrollAlignment.Center);
        host.Advance(600);
    }

    /// <summary>Picks a template of the add wizard and continues.</summary>
    internal static void PickTemplate(this TestHost host, string name)
    {
        host.Reveal(host.All(e => e.Role == AwAUI.UI.Role.Radio && e.AriaLabel == name)[0]);
        host.Click(host.All(e => e.Role == AwAUI.UI.Role.Radio && e.AriaLabel == name)[0]);
        host.Click(Loc.T("common.continue"));
        host.Advance(600);
    }

    // The list never answers: what the page shows for the first second of a slow server (the scene does not wait for it).
    private static Scene ProvidersLoading()
    {
        var fixtures = Fixtures();
        var api = FixtureApi(new PathHangingHandler(fixtures.Handler(), "/api/providers"));
        var context = PageContext.Create(api, UiThread.Instance, clock: new FixedClock(fixtures.Now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        var prefs = DesktopPrefs.InMemory();
        var shell = new ShellViewModel(prefs, connection, context, AppModules.All);
        shell.Navigator.Navigate(AppRoute.Providers);
        return new Scene(new ShellView { Shell = shell }, TearDown: () =>
        {
            shell.Navigator.Current.Deactivate();
            shell.Context.Queries.Dispose();
        });
    }

    /// <summary>Delegates everything to the fixtures but never answers one path (a request that stays loading); shared by the scene files.</summary>
    private sealed class PathHangingHandler(HttpMessageHandler inner, string path) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == path) await Task.Delay(Timeout.Infinite, cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private static FixtureSet WithTemplates(this FixtureSet fixtures) => fixtures.Override("/api/provider-templates", TemplatesJson());

    // A broader catalog than the default fixture: the wizard's categories, a subscription (single instance), key alternatives.
    private static string TemplatesJson()
    {
        static JsonObject Tpl(string id, string name, string category, string icon, string[] protocols, string url, string scheme = "bearer", bool needsKey = true, string[]? alternatives = null, bool variants = false)
        {
            var o = new JsonObject
            {
                ["id"] = id, ["version"] = 1, ["name"] = name, ["category"] = category, ["icon"] = icon, ["website"] = url, ["apiKeyUrl"] = needsKey ? url + "/keys" : null,
                ["endpoints"] = new JsonArray(protocols.Select(p => (JsonNode)new JsonObject { ["protocol"] = p, ["baseUrl"] = url + "/v1" }).ToArray()),
                ["preferredUpstreamProtocols"] = new JsonArray(protocols.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
                ["auth"] = new JsonObject { ["scheme"] = scheme }, ["authScheme"] = scheme, ["requiresApiKey"] = needsKey,
                ["models"] = new JsonArray("m1", "m2", "m3"), ["priceKey"] = id,
            };
            if (alternatives is not null) o["keyAlternatives"] = new JsonArray(alternatives.Select(a => (JsonNode)JsonValue.Create(a)!).ToArray());
            if (variants) o["variants"] = new JsonArray(new JsonObject { ["id"] = "intl", ["name"] = "International", ["priceKey"] = id });
            return o;
        }
        var all = new JsonArray(
            Tpl("openai", "OpenAI", "official", "openai", ["openai-chat", "openai-responses"], "https://api.openai.com"),
            Tpl("anthropic", "Anthropic", "official", "anthropic", ["anthropic"], "https://api.anthropic.com"),
            Tpl("gemini", "Google Gemini", "official", "gemini", ["gemini"], "https://generativelanguage.googleapis.com"),
            Tpl("claude-subscription", "Claude 订阅（Pro/Max）", "subscription", "anthropic", ["anthropic"], "https://claude.ai", "oauth-subscription", false),
            Tpl("deepseek", "DeepSeek", "cn", "deepseek", ["openai-chat", "anthropic"], "https://api.deepseek.com"),
            Tpl("zhipu", "Zhipu GLM", "cn", "glm", ["openai-chat"], "https://open.bigmodel.cn", alternatives: ["zhipu-coding"], variants: true),
            Tpl("zhipu-coding", "Zhipu GLM Coding Plan", "coding", "glm", ["openai-chat", "anthropic"], "https://open.bigmodel.cn"),
            Tpl("openrouter", "OpenRouter", "aggregator", "openrouter", ["openai-chat"], "https://openrouter.ai"),
            Tpl("ollama", "Ollama", "local", "ollama", ["openai-chat"], "http://localhost:11434", "none", false));
        return all.ToJsonString();
    }

    // The default providers plus a disabled one, one without a key, one with a template update and many bound clients, one whose usage query failed.
    private static string StatesJson()
    {
        var list = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "providers.json")))!.AsArray();
        JsonObject Copy(int from, string id, string name, Action<JsonObject> edit)
        {
            var o = JsonNode.Parse(list[from]!.ToJsonString())!.AsObject();
            o["id"] = id;
            o["name"] = name;
            edit(o);
            return o;
        }
        var extra = new[]
        {
            Copy(0, "prov_off", "DeepSeek", o => { o["enabled"] = false; o["icon"] = "deepseek"; o["templateId"] = "deepseek"; }),
            Copy(1, "prov_nokey", "OpenRouter", o => { o["hasApiKey"] = false; o["apiKeyMasked"] = null; o["icon"] = "openrouter"; o["authScheme"] = "bearer"; o["quotaConfig"]!["enabled"] = false; o["quota"] = null; }),
            Copy(0, "prov_update", "Zhipu GLM", o =>
            {
                o["templateUpdateAvailable"] = true;
                o["icon"] = "glm";
                o["priceMultiplier"] = 0.5;
                o["boundClients"] = new JsonArray("codex", "claude-code", "opencode", "gemini-cli", "zed", "crush", "droid", "pi", "my-agent");
            }),
            Copy(1, "prov_fail", "Moonshot Kimi", o =>
            {
                o["icon"] = "kimi";
                o["quota"] = JsonNode.Parse("""{"fetchedAtUtc":"2026-10-26T10:00:00Z","isValid":true,"plans":[{"unit":"CNY","remaining":110,"total":200,"used":90,"usedPercent":45}],"error":"x","errorCode":"timeout","errorAtUtc":"2026-10-26T11:50:00Z"}""");
            }),
        };
        foreach (var e in extra) list.Add((JsonNode)e);
        return list.ToJsonString();
    }

    private static string ImportJson() => """
        [
          {"id":"cc-switch","name":"CC Switch","path":"~/.cc-switch/cc-switch.db","found":true,"error":null,"items":[
            {"ref":"1","source":"cc-switch","name":"Anthropic Official","fromApp":"Claude Code","endpoints":[{"protocol":"anthropic","baseUrl":"https://api.anthropic.com"}],"authScheme":"x-api-key","hasKey":true,"keyMasked":"sk-ant-…9xyz","keyFingerprint":"ab12","models":["claude-sonnet-4","claude-opus-4"],"headers":[],"templateId":"anthropic","status":"new","existing":null,"off":false,"skipReason":null,"ignoredFields":[]},
            {"ref":"2","source":"cc-switch","name":"OpenAI","fromApp":"Codex","endpoints":[{"protocol":"openai-responses","baseUrl":"https://api.openai.com/v1"}],"authScheme":"bearer","hasKey":true,"keyMasked":"sk-…a1b2","keyFingerprint":"cd34","models":[],"headers":[],"templateId":"openai","status":"same","existing":{"id":"prov_openai","name":"OpenAI"},"off":false,"skipReason":null,"ignoredFields":[]},
            {"ref":"3","source":"cc-switch","name":"My Relay","fromApp":"Claude Code","endpoints":[{"protocol":"openai-chat","baseUrl":"https://relay.example.com/v1"},{"protocol":"anthropic","baseUrl":"https://relay.example.com"}],"authScheme":"bearer","hasKey":false,"keyMasked":null,"keyFingerprint":null,"models":["gpt-5"],"headers":["X-Org"],"templateId":null,"status":"sameHost","existing":{"id":"prov_x","name":"Relay"},"off":false,"skipReason":null,"ignoredFields":["proxy","timeout"]},
            {"ref":"4","source":"cc-switch","name":"Broken","fromApp":null,"endpoints":[],"authScheme":"bearer","hasKey":false,"keyMasked":null,"keyFingerprint":null,"models":[],"headers":[],"templateId":null,"status":"skip","existing":null,"off":false,"skipReason":"no-base-url","ignoredFields":[]}
          ]},
          {"id":"codex","name":"Codex","path":"~/.codex/config.toml","found":false,"error":null,"items":[]},
          {"id":"alma","name":"Alma","path":null,"found":true,"error":"cannot read settings.json","items":[]}
        ]
        """;
}
