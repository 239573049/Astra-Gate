using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using UiRole = AwAUI.UI.Role;

namespace Astra.Desktop.UiTests;

/// <summary>
/// Scenes of the provider detail page (plan avalonia-page-inventory §5.4): the three tabs, the sheets the page opens, the connection test dialog (running /
/// done / failed, single and batch), loading and the 404. Each is reached the way a person reaches it.
/// </summary>
public static partial class Scenes
{
    private const string PdOpenAi = "prov_openai";
    private const string PdAnthropic = "prov_anthropic";

    static partial void AddProviderDetail(Dictionary<string, Func<Scene>> d)
    {
        d["provider-detail__models"] = () => Detail(PdOpenAi, Fixtures());
        d["provider-detail__models-mapping"] = () => Detail(PdOpenAi, Fixtures().Override("/api/providers/" + PdOpenAi, PdProviderJson(PdOpenAi, p =>
            p["settings"] = new JsonObject { ["model_map"] = new JsonObject { ["gpt-5-codex"] = "gpt-4.1", ["o3"] = "o3-pro" } })));
        d["provider-detail__models-empty"] = () => Detail(PdOpenAi, Fixtures().Override($"/api/providers/{PdOpenAi}/models", "[]"));
        d["provider-detail__model-sheet"] = () => Detail(PdOpenAi, Fixtures(), host => host.OpenModel("gpt-4.1"));
        d["provider-detail__model-sheet-custom"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.OpenModel("gpt-4.1");
            host.Type(host.Control(Loc.T("models.field.displayName")), "GPT 4.1 (team)");
            host.Click(Loc.T("providers.customPrice"));
        });
        d["provider-detail__add-models"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.Click(Loc.T("providers.addModels"));
            host.Settle("providers.modelIds");
            host.Type(host.Control(Loc.T("providers.modelIds")), "gpt-5, gpt-5-mini, o3");
        });
        d["provider-detail__remote-models"] = () => Detail(PdOpenAi, Fixtures().Override($"/api/providers/{PdOpenAi}/remote-models", PdRemoteJson()), host =>
        {
            host.Click(Loc.T("providers.fetchRemote"));
            host.Settle("gpt-5-mini");
            host.Click("gpt-5");
        });
        d["provider-detail__remote-models-401"] = () => Detail("prov_zhipu", PdZhipu(Fixtures())
            .Override("/api/providers/prov_zhipu/remote-models", "{\"error\":\"上游拒绝了 API Key（HTTP 401）\",\"details\":{\"httpStatus\":401}}", 502), host =>
        {
            host.Click(Loc.T("providers.fetchRemote"));
            host.Settle("providers.keyAlternative.title");
        });
        d["provider-detail__map-sheet"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.Click(host.Row(Loc.T("providers.modelMap.add")));
            host.Settle("providers.modelMap.addDetail");
            host.Type(host.Control(Loc.T("providers.modelMap.from")), "gpt-5-codex");
            host.Choose(Loc.T("providers.modelMap.to"), "gpt-4.1");
        });

        d["provider-detail__accounts-apikey"] = () => Detail(PdOpenAi, PdUsage(Fixtures(), PdOpenAi), host => host.OpenTab("providers.tab.apiKey"));
        d["provider-detail__quota"] = () => Detail(PdAnthropic, PdUsage(Fixtures(), PdAnthropic), host => host.OpenTab("providers.tab.apiKey"));
        d["provider-detail__quota-custom"] = () => Detail(PdOpenAi, PdUsage(Fixtures(), PdOpenAi), host =>
        {
            host.OpenTab("providers.tab.apiKey");
            host.Click(Loc.T("providers.quota.enable"));
            host.Choose(Loc.T("providers.quota.template"), Loc.T("providers.quota.custom"));
        });
        d["provider-detail__quota-test"] = () => Detail(PdAnthropic, PdUsage(Fixtures(), PdAnthropic), host =>
        {
            host.OpenTab("providers.tab.apiKey");
            host.Reveal(host.Control(Loc.T("providers.quota.test")));
            host.Click(Loc.T("providers.quota.test"));
            host.Settle("providers.quota.testFailed");
        });
        // The accounts of both kinds are the Accounts area's views; its own scenes show them.
        d["provider-detail__accounts-subscription"] = () => Detail(PdAnthropic, Fixtures().Override("/api/providers/" + PdAnthropic,
            PdProviderJson(PdAnthropic, p => p["authScheme"] = "oauth-subscription")), host => host.OpenTab("providers.tab.accounts"));
        d["provider-detail__accounts-plugin"] = () => Detail(PdAnthropic, Fixtures().Override("/api/providers/" + PdAnthropic,
            PdProviderJson(PdAnthropic, p => p["authScheme"] = "plugin")), host => host.OpenTab("providers.tab.accounts"));

        // In the shell's scroller: the bulk bar of a long account grid is held at the viewport's bottom (web sticky bottom-3).
        d["provider-detail__accounts-selection"] = () => Detail("prov_claude", PdAccounts(Fixtures()), host =>
        {
            host.OpenTab("providers.tab.accounts");
            // The box shows while the pointer is on the card; one selected shows them all.
            host.Until(() => host.Text().Contains("bob@example.com", StringComparison.Ordinal), what: "the accounts");
            foreach (var name in new[] { "alice@example.com", "bob@example.com" })
            {
                host.Hover(host.Control(name));
                host.Click(Loc.T("providers.accounts.select", ("name", name)));
            }
        });
        d["provider-detail__settings"] = () => Detail(PdOpenAi, Fixtures(), host => host.OpenTab("providers.tab.settings"));
        d["provider-detail__settings-dirty"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.OpenTab("providers.tab.settings");
            host.Type(host.Control(Loc.T("providers.name")), "OpenAI (team)");
            host.Click("Gemini");
        });
        d["provider-detail__add-endpoint"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.OpenTab("providers.tab.settings");
            host.Click(Loc.T("providers.addEndpoint"));
            host.Settle("providers.addEndpointDetail");
            host.Type(host.All(e => e.Tag == "input" && e.AriaLabel == Loc.T("providers.baseUrl"))[^1], "ftp://bad");
        });

        d["provider-detail__template-switch"] = () => Detail("prov_zhipu", PdZhipu(Fixtures()), host =>
        {
            host.More("providers.templateSwitch");
            host.Settle("providers.templateSwitchEndpoints");
            host.Choose(Loc.T("providers.templateSwitchTarget"), "Zhipu GLM Coding Plan");
        });
        d["provider-detail__template-update"] = () => Detail(PdOpenAi, Fixtures().Override($"/api/providers/{PdOpenAi}/template-update",
            "{\"currentVersion\":1,\"latestVersion\":3,\"changes\":[\"新增模型 gpt-5、gpt-5-mini\",\"Responses 接口地址改为 https://api.openai.com/v1\"]}"), host =>
        {
            host.More("providers.templateUpdate");
            host.Settle("gpt-5-mini");
        });

        d["provider-detail__test-idle"] = () => Detail(PdOpenAi, Fixtures(), host => host.OpenTest());
        d["provider-detail__test-running"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.OpenTest();
            host.Click(Loc.T("providers.testDialog.start"));
            host.Settle("The user asks");
        }, PdTestStream.Running);
        d["provider-detail__test-done"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.OpenTest();
            host.Click(Loc.T("providers.testDialog.start"));
            host.Settle("the connection works");
        });
        d["provider-detail__test-failed"] = () => Detail("prov_zhipu", PdZhipu(Fixtures()), host =>
        {
            host.OpenTest();
            host.Type(host.Control(Loc.T("providers.testDialog.model")), "glm-4.6");
            host.Click(Loc.T("providers.testDialog.start"));
            host.Settle("providers.keyAlternative.title");
        }, PdTestStream.Failed);
        d["provider-detail__test-batch"] = () => Detail(PdOpenAi, Fixtures(), host =>
        {
            host.OpenTest();
            host.Click(Loc.T("providers.testDialog.modeBatch"));
            host.Advance(300);
            host.Click(host.All(e => e.Role == UiRole.CheckBox && e.AriaLabel == Loc.T("providers.testDialog.clearSelection"))[0]);
            host.Click(Loc.T("providers.testDialog.testN", ("count", 4)));
            host.Settle(Loc.T("providers.testDialog.progressDone", ("total", 4), ("ok", 4), ("failed", 0)));
        });

        d["provider-detail__loading"] = () => DetailLoading();
        d["provider-detail__404"] = () => Detail("prov_missing", Fixtures().Override("/api/providers/prov_missing", "{\"error\":\"Provider 'prov_missing' not found\"}", 404));
    }

    /// <summary>Selects a tab by the i18n key of its label.</summary>
    internal static void OpenTab(this TestHost host, string key)
    {
        host.Click(host.All(e => e.Role == UiRole.Tab && TestHost.TextOf(e) == Loc.T(key))[0]);
        host.Advance(600);
    }

    /// <summary>The clickable row that shows <paramref name="text"/>.</summary>
    internal static AwAUI.UI.Element Row(this TestHost host, string text)
        => host.All(e => e.Role == UiRole.Button && e.Tag == "div" && TestHost.TextOf(e).StartsWith(text, StringComparison.Ordinal))[0];

    /// <summary>Opens the edit sheet of a model row.</summary>
    internal static void OpenModel(this TestHost host, string id)
    {
        host.Click(host.Row(id));
        host.Settle("providers.linkedModelHint");
    }

    /// <summary>Picks an option of a select, both by their names.</summary>
    internal static void Choose(this TestHost host, string select, string option)
    {
        host.Reveal(host.Control(select));
        host.Click(select);
        host.Advance(400);
        var item = host.All(e => e.Role == UiRole.Option && TestHost.TextOf(e).StartsWith(option, StringComparison.Ordinal))
            .OrderBy(e => TestHost.TextOf(e).Length).First();
        host.Click(item);
        host.Advance(400);
    }

    /// <summary>Picks an entry of the header's "more" menu by its i18n key.</summary>
    internal static void More(this TestHost host, string key)
    {
        host.Click(Loc.T("common.more"));
        host.Advance(400);
        host.Click(host.All(e => e.Role == UiRole.MenuItem && TestHost.TextOf(e) == Loc.T(key))[0]);
        host.Advance(400);
    }

    /// <summary>Opens the connection test from the header.</summary>
    internal static void OpenTest(this TestHost host)
    {
        host.Click(Loc.T("providers.test"));
        host.Settle("providers.testDialog.subtitle");
    }

    /// <summary>How the fixture answers <c>POST …/test</c>.</summary>
    internal enum PdTestStream
    {
        /// <summary>Headers and part of the answer, then the stream stays open.</summary>
        Running,

        /// <summary>A complete successful run.</summary>
        Done,

        /// <summary>The upstream refuses the key (401).</summary>
        Failed,
    }

    private static Scene Detail(string id, FixtureSet fixtures, Action<TestHost>? drive = null, PdTestStream test = PdTestStream.Done)
    {
        var shell = DetailShell(id, new PdTestHandler(fixtures.Handler(), test), fixtures.Now);
        return DetailScene(shell, async () =>
        {
            await shell.Context.Queries.WhenIdleAsync();
            await shell.Navigator.Current.WhenSettledAsync();
        }, drive is null ? null : host =>
        {
            drive(host);
            host.Advance(600);
        });
    }

    // The provider never answers: the skeleton under the list's title (the scene does not wait for it).
    private static Scene DetailLoading()
    {
        var fixtures = Fixtures();
        return DetailScene(DetailShell(PdOpenAi, new PathHangingHandler(fixtures.Handler(), "/api/providers/" + PdOpenAi), fixtures.Now), null, null);
    }

    private static Scene DetailScene(ShellViewModel shell, Func<Task>? settled, Action<TestHost>? prepare) => new(new ShellView { Shell = shell }, settled, prepare, () =>
    {
        shell.Navigator.Current.Deactivate();
        shell.Context.Queries.Dispose();
    });

    /// <summary>The shell on a provider's page, pushed over the list.</summary>
    internal static ShellViewModel DetailShell(string id, HttpMessageHandler handler, DateTimeOffset now)
    {
        // The accounts tab shows dates in UTC like the web capture (timezoneId: UTC).
        Astra.Desktop.Core.Accounts.AccountRules.DisplayZone = TimeZoneInfo.Utc;
        var api = FixtureApi(handler);
        var context = PageContext.Create(api, UiThread.Instance, clock: new FixedClock(now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        var shell = new ShellViewModel(DesktopPrefs.InMemory(), connection, context, AppModules.All);
        shell.Navigator.Navigate(AppRoute.Providers);
        shell.Navigator.Push(AppRoute.ProviderDetail, id);
        return shell;
    }

    internal static string PdProviderJson(string id, Action<JsonObject> change)
    {
        var o = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "providers", id + ".json")))!;
        change(o);
        return o.ToJsonString();
    }

    /// <summary>The Claude subscription of <see cref="AccountsData"/>.</summary>
    private static FixtureSet PdAccounts(FixtureSet f)
    {
        f.Override("/api/providers/prov_claude", AccountsData.Claude);
        foreach (var (key, (body, status)) in AccountsData.Routes(AccountsData.Claude))
            if (key.StartsWith("GET ", StringComparison.Ordinal)) f.Override(key[4..], body, status);
        return f;
    }

    internal static FixtureSet PdUsage(FixtureSet f, string id) => f
        .Override($"/api/providers/{id}/usage", "{\"day\":\"2026-10-26\",\"timeZone\":\"UTC\",\"accounts\":[{\"accountId\":null,\"total\":{\"requests\":1824,\"inputTokens\":5120000,\"outputTokens\":930000,\"costNanoUsd\":48210000000},\"today\":{\"requests\":64,\"inputTokens\":182000,\"outputTokens\":30500,\"costNanoUsd\":1520000000}}]}")
        .Override("/api/provider-quota/templates", "[{\"id\":\"anthropic\",\"name\":\"Anthropic\",\"kind\":\"balance\",\"params\":[],\"request\":{\"method\":\"GET\",\"url\":\"{{origin}}/v1/organizations/usage\",\"auth\":\"provider\",\"headers\":{}},\"extract\":{\"remaining\":\"balance\"}},{\"id\":\"newapi\",\"name\":\"New API\",\"kind\":\"balance\",\"params\":[{\"name\":\"userId\",\"secret\":false,\"required\":true},{\"name\":\"accessToken\",\"secret\":true,\"required\":true}],\"request\":{\"method\":\"GET\",\"url\":\"{{origin}}/api/user/self\",\"auth\":\"none\",\"headers\":{}},\"extract\":{}},{\"id\":\"glm-coding\",\"name\":\"GLM Coding Plan\",\"kind\":\"plan\",\"params\":[],\"request\":{\"method\":\"GET\",\"url\":\"{{origin}}/api/monitor/usage/quota/limit\",\"auth\":\"provider\",\"headers\":{}},\"extract\":{}}]");

    /// <summary>A Zhipu provider whose template names a key alternative (and the catalog that says so).</summary>
    private static FixtureSet PdZhipu(FixtureSet f) => f
        .Override("/api/providers/prov_zhipu", PdProviderJson(PdOpenAi, p =>
        {
            p["id"] = "prov_zhipu";
            p["templateId"] = "zhipu";
            p["name"] = "Zhipu GLM";
            p["icon"] = "glm";
            p["priceKey"] = "zhipu";
            p["endpoints"] = new JsonArray(new JsonObject { ["protocol"] = "openai-chat", ["baseUrl"] = "https://open.bigmodel.cn/api/paas/v4", ["fullUrl"] = false });
            p["preferredUpstreamProtocols"] = new JsonArray("openai-chat");
            p["boundClients"] = new JsonArray();
        }))
        .Override("/api/providers/prov_zhipu/models", "[]")
        .Override("/api/provider-templates", TemplatesJson());

    internal static string PdRemoteJson() => new JsonArray(
        new JsonObject { ["id"] = "gpt-4.1", ["displayName"] = "GPT-4.1", ["linkedSystemModelId"] = "gpt-4.1", ["alreadyAdded"] = true },
        new JsonObject { ["id"] = "gpt-5", ["displayName"] = "GPT-5", ["linkedSystemModelId"] = "gpt-5", ["alreadyAdded"] = false },
        new JsonObject { ["id"] = "gpt-5-mini", ["displayName"] = null, ["linkedSystemModelId"] = null, ["alreadyAdded"] = false },
        new JsonObject { ["id"] = "o3", ["displayName"] = null, ["linkedSystemModelId"] = "o3", ["alreadyAdded"] = false }).ToJsonString();

    /// <summary>The fixtures plus the event stream of <c>POST /api/providers/{id}/test</c>.</summary>
    internal sealed class PdTestHandler(HttpMessageHandler inner, PdTestStream mode) : DelegatingHandler(inner)
    {
        private const string QuotaRefusal = "{\"ok\":false,\"errorCode\":\"unauthorized\",\"error\":\"HTTP 401: invalid x-api-key\",\"httpStatus\":401,\"url\":\"https://api.anthropic.com/v1/organizations/usage\",\"raw\":{\"error\":{\"type\":\"authentication_error\"}},\"snapshot\":null,\"template\":\"anthropic\"}";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/quota/test", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(QuotaRefusal, Encoding.UTF8, "application/json") };
            if (request.Method != HttpMethod.Post || !request.RequestUri!.AbsolutePath.EndsWith("/test", StringComparison.Ordinal))
                return await base.SendAsync(request, cancellationToken);
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            var model = body["modelId"]!.GetValue<string>();
            var frames = new StringBuilder();
            void Frame(string ev, JsonObject data) => frames.Append("event: ").Append(ev).Append("\ndata: ").Append(data.ToJsonString()).Append("\n\n");
            Frame("start", new JsonObject { ["protocol"] = body["protocol"]?.GetValue<string>(), ["model"] = model, ["stream"] = true });
            var headers = new JsonObject { ["content-type"] = "text/event-stream", ["x-request-id"] = "req_8f2c1a", ["openai-processing-ms"] = "412" };
            if (mode == PdTestStream.Failed)
            {
                Frame("headers", new JsonObject { ["httpStatus"] = 401, ["httpMs"] = 238, ["contentType"] = "application/json", ["headers"] = new JsonObject { ["content-type"] = "application/json" } });
                Frame("done", new JsonObject
                {
                    ["ok"] = false, ["error"] = "上游拒绝了 API Key（HTTP 401）：invalid api key", ["httpStatus"] = 401, ["httpMs"] = 238, ["ttftMs"] = null, ["totalMs"] = 241,
                    ["text"] = "", ["reasoning"] = "", ["raw"] = "{\"error\":{\"code\":\"1000\",\"message\":\"invalid api key\"}}", ["rawTruncated"] = false,
                    ["contentType"] = "application/json", ["headers"] = new JsonObject { ["content-type"] = "application/json" },
                });
            }
            else
            {
                Frame("headers", new JsonObject { ["httpStatus"] = 200, ["httpMs"] = 412, ["contentType"] = "text/event-stream", ["headers"] = headers.DeepClone() });
                Frame("delta", new JsonObject { ["kind"] = "reasoning", ["text"] = "The user asks for a short confirmation." });
                Frame("delta", new JsonObject { ["kind"] = "text", ["text"] = "OK" });
                if (mode == PdTestStream.Done)
                    Frame("done", new JsonObject
                    {
                        ["ok"] = true, ["error"] = null, ["httpStatus"] = 200, ["httpMs"] = 412, ["ttftMs"] = 655, ["totalMs"] = 812,
                        ["text"] = "OK — the connection works. (" + model + ")", ["reasoning"] = "The user asks for a short confirmation.",
                        ["raw"] = "data: {\"choices\":[{\"delta\":{\"content\":\"OK\"}}]}\n\ndata: [DONE]", ["rawTruncated"] = false, ["contentType"] = "text/event-stream", ["headers"] = headers.DeepClone(),
                    });
            }
            var pipe = new Pipe();
            await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(frames.ToString()), cancellationToken);
            // a running test keeps its stream open; the others end it
            if (mode != PdTestStream.Running) await pipe.Writer.CompleteAsync();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) { Headers = { { "Content-Type", "text/event-stream" } } } };
        }
    }
}
