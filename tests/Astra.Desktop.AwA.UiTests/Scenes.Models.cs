using System.Net;
using System.Text;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Models;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The model catalog, its sheets and the model detail page (same names as the Avalonia client's scenes).</summary>
public static partial class Scenes
{
    static partial void AddModels(Dictionary<string, Func<Scene>> d)
    {
        d["models__data"] = () => Page(AppRoute.Models, Fixtures());
        d["models__empty"] = () => Page(AppRoute.Models, Fixtures().Override("/api/models", "[]"));
        d["models__error"] = () => Page(AppRoute.Models, Fixtures().Override("/api/models", "{\"error\":\"database is locked\"}", 500));
        d["models__search-no-result"] = () => Page(AppRoute.Models, Fixtures().Override("/api/models", "[]"), prepare: host =>
        {
            host.Type(host.Control(Loc.T("models.search")), "gpt-9");
            // the search is debounced (250 ms), then the filtered list is fetched
            host.Await(Task.Delay(500));
        });
        d["models__create-sheet"] = () => Page(AppRoute.Models, Fixtures(), prepare: host =>
        {
            host.Click(Loc.T("models.new"));
            host.Advance(400);
        });
        d["models__sync-preview"] = () => AreaPage(AppRoute.Models, null, Fixtures(), AreaAnswer("POST", "/api/models/sync/preview", SyncPreviewJson), host =>
        {
            host.Click(Loc.T("models.sync"));
            host.Advance(400);
            host.Click(Loc.T("models.sync.check"));
            host.Until(() => host.Text().Contains("gemini-2.5-pro", StringComparison.Ordinal) && host.Text().Contains("cache_write_5m", StringComparison.Ordinal));
        });

        d["model-detail__data"] = () => Detail(SeedModelJson, "gpt-4.1");
        d["model-detail__user"] = () => Detail(UserModelJson, "my-model-1");
        d["model-detail__error"] = () => Detail("{\"error\":\"Model 'gpt-4.1' was not found\"}", "gpt-4.1", status: 404);
        d["model-detail__price-editor"] = () => Detail(SeedModelJson, "gpt-4.1", OpenPriceSheet);
        d["model-detail__rule-dialog"] = () => Detail(SeedModelJson, "gpt-4.1", host =>
        {
            OpenPriceSheet(host);
            // the page's own editor has the same button
            host.Click(host.All(e => e.IsFocusable && TestHost.TextOf(e) == Loc.T("pricing.addWindow"))[^1]);
            host.Advance(400);
        });
        d["model-detail__dirty"] = () => Detail(SeedModelJson, "gpt-4.1", host =>
        {
            host.Type(host.Control(Loc.T("models.field.displayName")), "GPT-4.1 (edited)");
            host.Type(host.Control("output"), "9");
        });
        d["model-detail__simulator"] = () => Detail(SeedModelJson, "gpt-4.1", host =>
        {
            var run = host.Control(Loc.T("simulator.run"));
            ScrollToEnd(host, run);
            host.Click(run);
            host.Until(() => host.Text().Contains("$2.41", StringComparison.Ordinal));
            ScrollToEnd(host, run);
        }, AreaAnswer("POST", "/api/billing/simulate", SimulationJson));
        d["model-detail__delete-confirm"] = () => Detail(UserModelJson, "my-model-1", host =>
        {
            host.Click(Loc.T("common.delete"));
            host.Advance(600);
        });
    }

    private static void OpenPriceSheet(TestHost host)
    {
        host.Click(Loc.T("common.edit"));
        host.Advance(400);
    }

    /// <summary>Scrolls the page <paramref name="inside"/> is on to its end.</summary>
    internal static void ScrollToEnd(TestHost host, Element inside)
    {
        PageScroll(inside)?.JumpTo(0, 100_000);
        host.Advance(200);
    }

    // A card clips its content, which makes it a scroll container too: the page is the first one that can scroll.
    internal static ScrollController? PageScroll(Element element)
    {
        for (var e = element; e is not null; e = e.Parent)
            if (e.GetScrollContainer() is { MaxOffset.Y: > 0 } page) return page;
        return null;
    }

    /// <summary>Scrolls the page until <paramref name="element"/> can be clicked.</summary>
    internal static void ScrollPageTo(TestHost host, Element element)
    {
        if (PageScroll(element) is not { } page) return;
        page.JumpTo(0, page.OffsetY + element.GetBoundingClientRect().Center.Y - 450);
        host.Advance(200);
    }

    internal static Scene Detail(string json, string id, Action<TestHost>? prepare = null, Func<HttpRequestMessage, HttpResponseMessage?>? answer = null, int status = 200)
    {
        // The detail page shows dates in UTC like the web capture (timezoneId: UTC in index.json).
        ModelDetailPage.DisplayZone = TimeZoneInfo.Utc;
        return AreaPage(AppRoute.ModelDetail, id, Fixtures().Override("/api/models/" + id, json, status), answer, prepare);
    }

    /// <summary>One route answered with <paramref name="body"/>.</summary>
    internal static Func<HttpRequestMessage, HttpResponseMessage?> AreaAnswer(string method, string path, string body, HttpStatusCode status = HttpStatusCode.OK)
        => request => request.Method.Method == method && request.RequestUri!.AbsolutePath == path ? AreaJson(body, status) : null;

    internal static HttpResponseMessage AreaJson(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary><see cref="Page"/> with <paramref name="answer"/> asked before the fixtures (they only answer GETs) and the requests written to <paramref name="log"/>.</summary>
    internal static Scene AreaPage(
        AppRoute route, string? param, FixtureSet fixtures, Func<HttpRequestMessage, HttpResponseMessage?>? answer, Action<TestHost>? prepare = null, List<(string Method, string Path, string Body)>? log = null)
        => AreaPage(route, param, fixtures, answer, prepare, log, out _);

    internal static Scene AreaPage(
        AppRoute route, string? param, FixtureSet fixtures, Func<HttpRequestMessage, HttpResponseMessage?>? answer, Action<TestHost>? prepare, List<(string Method, string Path, string Body)>? log, out ShellViewModel shell)
    {
        var api = FixtureApi(new AreaHandler(fixtures.Handler(), answer, log));
        ShellView? view = null;
        var context = PageContext.Create(api, UiThread.Instance, feedback: new Astra.Desktop.Components.Kit.WindowFeedback(() => view?.Root), clock: new FixedClock(fixtures.Now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        var model = shell = new ShellViewModel(DesktopPrefs.InMemory(), connection, context, AppModules.All);
        model.Navigator.Navigate(route, param);
        return new Scene(view = new ShellView { Shell = model }, async () =>
        {
            await model.Context.Queries.WhenIdleAsync();
            await model.Navigator.Current.WhenSettledAsync();
        }, prepare, () =>
        {
            model.Navigator.Current.Deactivate();
            model.Context.Queries.Dispose();
        });
    }

    private sealed class AreaHandler(HttpMessageHandler inner, Func<HttpRequestMessage, HttpResponseMessage?>? answer, List<(string, string, string)>? log) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get)
                log?.Add((request.Method.Method, request.RequestUri!.PathAndQuery, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return answer?.Invoke(request) ?? await base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>What a text box holds.</summary>
    internal static string? ValueOf(Element element) => (element as InputElement)?.Value;

    /// <summary>A scene on a host a test goes on driving.</summary>
    internal sealed class Running : IDisposable
    {
        private readonly Scene _scene;

        public Running(Scene scene)
        {
            _scene = scene;
            Host.Mount(scene.View);
            Settle();
        }

        public TestHost Host { get; } = new();

        public void Settle()
        {
            if (_scene.Settled is { } settled) Host.Await(settled());
            Host.Advance(400);
        }

        public bool Has(string text) => Host.Text().Contains(text, StringComparison.Ordinal);

        /// <summary>Waits for a toast: an element with exactly this text (the page may hold the words in a longer one).</summary>
        public void Toast(string text) => Host.Until(() => Host.All(e => TestHost.TextOf(e) == text).Any(), what: "the toast " + text);

        /// <summary>Scrolls to a control and clicks it.</summary>
        public void Click(string name, int index = 0)
        {
            ScrollPageTo(Host, Host.Control(name, index));
            Host.Click(name, index);
            Host.Advance(400);
        }

        public void Type(string name, string text, int index = 0) => Host.Type(Host.Control(name, index), text);

        /// <summary>Opens the select or menu <paramref name="trigger"/> and takes the entry <paramref name="option"/>.</summary>
        public void Pick(string trigger, string option, int index = 0)
        {
            Click(trigger, index);
            Choose(option);
        }

        /// <summary>Takes the entry of an open menu: what was drawn last with that text.</summary>
        public void Choose(string option)
        {
            Host.Click(Host.All(e => TestHost.TextOf(e) == option)[^1]);
            Host.Advance(400);
        }

        public void Dispose()
        {
            Assert.Empty(Host.Diagnostics);
            _scene.TearDown?.Invoke();
            Host.Dispose();
        }
    }

    // ---------- scene data ----------

    internal const string SyncPreviewJson = """
        {
          "source": "models.dev",
          "fetchedAt": "2026-10-26T12:00:00Z",
          "changes": [
            { "id": "c1", "modelId": "gpt-5.1", "kind": "new_model", "skippedBecauseUserModified": false,
              "before": null, "after": { "displayName": "GPT-5.1", "vendor": "openai", "contextWindow": 400000 } },
            { "id": "c2", "modelId": "gpt-4.1", "kind": "field", "field": "contextWindow", "skippedBecauseUserModified": false,
              "before": 1000000, "after": 1047576 },
            { "id": "c3", "modelId": "gpt-4.1", "kind": "price", "priceKey": "openai", "skippedBecauseUserModified": false,
              "before": { "upstreamModelId": null, "pricing": { "base": { "input": 2, "output": 8, "cache_read": 0.5 } } },
              "after":  { "upstreamModelId": null, "pricing": { "base": { "input": 2.5, "output": 8, "cache_read": 0.25 } } } },
            { "id": "c4", "modelId": "gpt-4.1", "kind": "field", "field": "displayName", "skippedBecauseUserModified": true,
              "before": "GPT-4.1", "after": "GPT 4.1" },
            { "id": "c5", "modelId": "claude-sonnet-4-5", "kind": "field", "field": "pricing", "skippedBecauseUserModified": false,
              "before": { "base": { "input": 3, "output": 15 } },
              "after":  { "base": { "input": 3, "output": 15, "cache_read": 0.3, "cache_write_5m": 3.75, "cache_write_1h": 6, "reasoning": 15 }, "per_request": 0.001 } },
            { "id": "c6", "modelId": "gemini-2.5-pro", "kind": "price", "priceKey": "google", "skippedBecauseUserModified": false,
              "before": null, "after": { "upstreamModelId": "gemini-2.5-pro", "pricing": { "base": { "input": 1.25, "output": 10 } } } }
          ]
        }
        """;

    internal const string SimulationJson = """
        {
          "items": [
            { "tokenType": "input", "tokens": 1000000, "isPerCall": false, "baseUnitPrice": 2, "unitPrice": 2, "multiplier": 1, "multiplierSources": [], "tier": "base", "pricedAs": "input", "costNanos": 2000000000, "note": null },
            { "tokenType": "output", "tokens": 100000, "isPerCall": false, "baseUnitPrice": 8, "unitPrice": 4, "multiplier": 0.5, "multiplierSources": ["off-peak"], "tier": "off-peak", "pricedAs": "output", "costNanos": 400000000, "note": null },
            { "tokenType": "cache_write_5m", "tokens": 5000, "isPerCall": false, "baseUnitPrice": 2.5, "unitPrice": 2.5, "multiplier": 1, "multiplierSources": [], "tier": "base", "pricedAs": "input", "costNanos": 12500000, "note": null }
          ],
          "totalNanos": 2412500000, "totalUsd": 2.4125, "priced": true, "trace": [],
          "description": "1,000,000 input tokens at $2 / 1M = $2.00\n100,000 output tokens at $8 / 1M x 0.5 (off-peak) = $0.40",
          "pricingSource": "provider_price", "priceKey": "openai"
        }
        """;

    internal const string SeedModelJson = """
        {
          "id": "gpt-4.1", "displayName": "GPT-4.1", "vendor": "openai", "family": "gpt-4", "aliases": ["gpt4.1", "gpt-4.1-latest"],
          "contextWindow": 1047576, "maxOutputTokens": 32768,
          "capabilities": { "vision": true, "tools": true, "reasoning": false, "promptCache": true, "audio": false, "pdf": false, "structuredOutput": true },
          "pricing": { "currency": "USD", "unit": "per_1m_tokens", "base": { "input": 2, "output": 8, "cache_read": 0.5 },
                       "service_tiers": null, "context_tiers": null, "time_windows": null, "per_request": null, "notes": null },
          "source": "seed", "userModifiedFields": ["contextWindow", "pricing"], "enabled": true, "providerPriceKeys": ["openai", "azure"],
          "updatedAt": "2026-10-06T12:00:00Z",
          "providerPrices": [
            { "priceKey": "openai", "upstreamModelId": null, "source": "seed", "userModified": false, "updatedAt": "2026-10-06T12:00:00Z",
              "pricing": { "currency": "USD", "unit": "per_1m_tokens", "base": { "input": 2, "output": 8, "cache_read": 0.5, "reasoning": 0.000003 },
                "context_tiers": [ { "name": ">200K", "threshold_input_tokens": 200000, "mode": "whole", "output_policy": "highest", "prices": { "input": 4, "output": 12 } } ],
                "time_windows": [ { "name": "off-peak", "timezone": "Asia/Shanghai", "start": "00:30", "end": "08:30", "multiplier": 0.5, "days": [1,2,3,4,5], "exclude_dates": ["2026-10-01"] } ],
                "service_tiers": { "flex": { "multiplier": 0.5 }, "priority": { "multiplier": 2 } },
                "notes": "Official list price" } },
            { "priceKey": "azure", "upstreamModelId": "gpt-4.1-2025-04-14", "source": "user", "userModified": true, "updatedAt": "2026-10-06T12:00:00Z",
              "pricing": { "currency": "USD", "unit": "per_1m_tokens", "base": { "input": 2.2, "output": 8.8 } } }
          ],
          "providerOverrides": [
            { "providerId": "prov_openai", "providerName": "OpenAI", "providerModelId": 3, "modelId": "gpt-4.1",
              "pricing": { "currency": "USD", "unit": "per_1m_tokens", "base": { "input": 1.5, "output": 6 } } }
          ]
        }
        """;

    internal const string UserModelJson = """
        {
          "id": "my-model-1", "displayName": "My model", "vendor": "acme", "family": null, "aliases": [],
          "contextWindow": 128000, "maxOutputTokens": null,
          "capabilities": { "vision": false, "tools": true },
          "pricing": null,
          "source": "user", "userModifiedFields": [], "enabled": true, "providerPriceKeys": [],
          "updatedAt": "2026-10-20T08:30:00Z", "providerPrices": [], "providerOverrides": []
        }
        """;
}
