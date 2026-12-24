using System.Net;
using System.Text;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Skills;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

public static partial class Scenes
{
    internal const string RoutingModels = """
        [{"id":"claude-opus-4-1","name":"Claude Opus 4.1","providerId":"prov_anthropic","providerName":"Anthropic"},{"id":"gpt-5","name":"GPT-5","providerId":"prov_openai","providerName":"OpenAI"},{"id":"gpt-4.1-mini","name":"GPT-4.1 mini","providerId":"prov_openai","providerName":"OpenAI"}]
        """;

    internal const string SkillProbe = """
        {"probeId":"p1","skills":[{"name":"docx","description":"读写 Word 文档。","status":"new","reason":null},{"name":"pdf-tools","description":"读取、合并、拆分 PDF。","status":"exists","reason":null},{"name":"huge","description":"","status":"invalid","reason":"size"}]}
        """;

    internal const string SkillPreview = """
        [{"name":"review-helper","conflict":false,"inLibrary":false,"skip":null,"locations":[{"path":"/Users/demo/.claude/skills/review-helper","target":"claude-code","hash":"aa11","modified":"2026-10-06T12:00:00Z"}]},
         {"name":"sql-style","conflict":true,"inLibrary":false,"skip":null,"locations":[{"path":"/Users/demo/.claude/skills/sql-style","target":"claude-code","hash":"bb22","modified":"2026-10-21T12:00:00Z"},{"path":"/Users/demo/.codex/skills/sql-style","target":"codex","hash":"cc33","modified":"2026-09-16T12:00:00Z"}]}]
        """;

    internal const string McpTest = """{"ok":true,"status":"ok","message":null,"protocolVersion":"2026-07-28","toolCount":3,"tools":["create_issue","list_pull_requests","search_issues"]}""";

    // A gateway entry the user changed, one that is not Astra's, Astra's own server, an unreachable one, and the gateway off.
    internal const string McpClientStates = """
        [{"kind":"claude-code","state":"drifted","file":"/Users/dev/.claude.json","url":"http://127.0.0.1:17321/mcp","tokenId":"tok_pool","tokenName":"team-shared","gatewayEnabled":false,"gatewayUrl":"http://127.0.0.1:17321/mcp","error":null},
         {"kind":"codex","state":"conflict","file":"/Users/dev/.codex/config.toml","url":null,"tokenId":null,"tokenName":null,"gatewayEnabled":true,"gatewayUrl":"http://127.0.0.1:17321/mcp","error":null}]
        """;

    private const string McpServerStates = """
        [{"id":"builtin-astra","slug":"astra","name":"Astra","transport":"http","url":"astra://builtin","authType":"none","headerNames":[],"enabled":true,"timeoutSeconds":60,"status":"ok","statusMessage":null,"protocolVersion":null,"checkedAt":null,"oauth":null,"boundTokens":1,"createdAt":"2026-10-01T00:00:00Z","updatedAt":"2026-10-01T00:00:00Z"},
         {"id":"mcp_down","slug":"wiki","name":"Wiki","transport":"sse","url":"https://wiki.example.com/sse","authType":"header","headerNames":["Authorization"],"enabled":false,"timeoutSeconds":30,"status":"unreachable","statusMessage":"连接被拒绝","protocolVersion":null,"checkedAt":"2026-10-26T11:00:00Z","oauth":null,"boundTokens":0,"createdAt":"2026-10-01T00:00:00Z","updatedAt":"2026-10-01T00:00:00Z"}]
        """;

    private const string Failure = """{"error":"数据库被占用"}""";

    static partial void AddResources(Dictionary<string, Func<Scene>> d)
    {
        d["tools__data"] = () => Page(AppRoute.Tools, Fixtures());

        d["mcp__data"] = () => Page(AppRoute.Mcp, Fixtures());
        d["mcp__data-calls"] = () => Page(AppRoute.Mcp, Fixtures(), prepare: h => ScrollTo(h, Loc.T("mcp.calls.title")));
        d["mcp__states"] = () => Page(AppRoute.Mcp, Fixtures().Override("/api/mcp/servers", McpServerStates).Override("/api/clients/mcp", McpClientStates));
        d["mcp__empty"] = () => Page(AppRoute.Mcp, Fixtures().Override("/api/mcp/servers", "[]").Override("/api/mcp/local", "[]").Override("/api/mcp/calls", "[]").Override("/api/tokens", "[]"));
        d["mcp__error"] = () => Page(AppRoute.Mcp, Fixtures().Override("/api/mcp/settings", Failure, 500).Override("/api/mcp/servers", Failure, 500).Override("/api/clients/mcp", Failure, 500).Override("/api/mcp/local", Failure, 500));
        d["mcp__server-sheet"] = () => Page(AppRoute.Mcp, Fixtures(), prepare: h => Open(h, Loc.T("mcp.servers.add")));
        d["mcp__server-sheet-headers"] = () => Page(AppRoute.Mcp, Fixtures(), prepare: h => { OpenMenu(h, "Docs search", Loc.T("common.edit")); });
        d["mcp__test-sheet"] = () => Resource(AppRoute.Mcp, Fixtures(), s => s.Reply("POST /api/mcp/servers/mcp_github/test", McpTest), h =>
        {
            h.Click(Loc.T("mcp.server.test"));
            h.Until(() => h.Text().Contains("create_issue", StringComparison.Ordinal));
            h.Advance(500);
        });
        d["mcp__local-sheet"] = () => Page(AppRoute.Mcp, Fixtures(), prepare: h => OpenMenu(h, "filesystem", Loc.T("common.edit")));
        d["mcp__local-sheet-http"] = () => Page(AppRoute.Mcp, Fixtures(), prepare: h =>
        {
            Open(h, Loc.T("mcp.local.add"));
            h.Click(Loc.T("mcp.local.transport.http"));
            h.Type(h.Control(Loc.T("mcp.local.headers")), "Authorization");
            h.Advance(300);
        });
        d["mcp__import-sheet"] = () => Page(AppRoute.Mcp, Fixtures(), prepare: h =>
        {
            Open(h, Loc.T("mcp.local.import"));
            h.Until(() => h.Text().Contains("server-memory", StringComparison.Ordinal));
        });

        d["skills__data"] = () => Page(AppRoute.Skills, Fixtures());
        d["skills__found"] = () => Page(AppRoute.Skills, Fixtures(), prepare: h => Open(h, Loc.T("skills.tab.found")));
        d["skills__empty"] = () => Page(AppRoute.Skills, Fixtures().Override("/api/library/skills", """{"targets":[],"skills":[],"found":[],"libraryDir":"/h/.astra/library/skills","sharedDir":"/h/.agents/skills","canCreate":false}"""));
        d["skills__error"] = () => Page(AppRoute.Skills, Fixtures().Override("/api/library/skills", Failure, 500));
        d["skills__install-sheet"] = () => Page(AppRoute.Skills, Fixtures(), prepare: h => Open(h, Loc.T("skills.install")));
        d["skills__install-found"] = () => Resource(AppRoute.Skills, Fixtures(), s => s.Reply("POST /api/library/skills/probe", SkillProbe), h =>
        {
            Open(h, Loc.T("skills.install"));
            h.Type(h.Control(Loc.T("skills.install.repo")), "https://github.com/anthropics/skills");
            h.Click(Loc.T("skills.install.probe"));
            h.Until(() => h.Text().Contains("docx", StringComparison.Ordinal));
            h.Advance(300);
        });
        d["skills__migrate-sheet"] = () => Resource(AppRoute.Skills, Fixtures(), s => s.Reply("POST /api/library/skills/migrate/preview", SkillPreview), h =>
        {
            Open(h, Loc.T("skills.tab.found"));
            Open(h, Loc.T("skills.found.migrate"));
            h.Until(() => h.Text().Contains(Loc.T("skills.migrate.keepHint"), StringComparison.Ordinal));
        });

        d["library__data"] = () => Page(AppRoute.Library, Fixtures());
        d["library__hooks"] = () => Page(AppRoute.Library, Fixtures(), prepare: h => OpenTab(h, "library.tab.hook", "notify"));
        d["library__projects"] = () => Page(AppRoute.Library, Fixtures(), prepare: h => OpenTab(h, "library.tab.projects", "/Users/demo/code/app"));
        d["library__empty"] = () => Page(AppRoute.Library, Fixtures().Override("/api/library/instructions", """{"kind":"instruction","clients":[],"items":[],"projects":[],"canWrite":false}"""));
        d["library__error"] = () => Page(AppRoute.Library, Fixtures().Override("/api/library/instructions", Failure, 500));
        d["library__resource-sheet"] = () => Page(AppRoute.Library, Fixtures(), prepare: h => OpenMenu(h, "code-style", Loc.T("common.edit")));
        d["library__agent-sheet"] = () => Page(AppRoute.Library, Fixtures(), prepare: h =>
        {
            OpenTab(h, "library.tab.agent", Loc.T("library.hint.agent"));
            Open(h, Loc.T("library.add"));
        });
        d["library__hook-sheet"] = () => Page(AppRoute.Library, Fixtures(), prepare: h =>
        {
            OpenTab(h, "library.tab.hook", "notify");
            OpenMenu(h, "notify", Loc.T("common.edit"));
            Open(h, Loc.T("library.event.after-tool"));
        });

        d["routing-groups__data"] = () => Page(AppRoute.RoutingGroups, GroupFixtures());
        d["routing-groups__empty"] = () => Page(AppRoute.RoutingGroups, GroupFixtures().Override("/api/routing/groups", "[]").Override("/api/routing/groups/status", "[]"));
        d["routing-groups__error"] = () => Page(AppRoute.RoutingGroups, GroupFixtures().Override("/api/routing/groups", Failure, 500));
        d["routing-groups__sheet"] = () => Page(AppRoute.RoutingGroups, GroupFixtures(), prepare: h => Open(h, Loc.T("routingGroups.add")));
        d["routing-groups__sheet-edit"] = () => Page(AppRoute.RoutingGroups, GroupFixtures(), prepare: h => OpenMenu(h, "Fast and cheap", Loc.T("common.edit")));
        d["routing-groups__sheet-refused"] = () => Resource(AppRoute.RoutingGroups, GroupFixtures(), s => s.Reply("PATCH /api/routing/groups/rg-opus", """{"error":"此分组已被修改"}""", 409), h =>
        {
            OpenMenu(h, "Opus anywhere", Loc.T("common.edit"));
            h.Click(Loc.T("common.save"));
            h.Until(() => h.Text().Contains(Loc.T("routingGroups.refused"), StringComparison.Ordinal));
            ScrollTo(h, Loc.T("routingGroups.refused"));
        });
    }

    internal static FixtureSet GroupFixtures() => Fixtures().Override("/api/smart-routing/models", RoutingModels);

    /// <summary>Presses a control and lets what it opens come to rest.</summary>
    internal static void Open(TestHost h, string name)
    {
        var control = h.Control(name);
        ScrollTo(h, control);
        h.Click(control);
        h.Advance(500);
    }

    /// <summary>Opens the "⋯" menu named <paramref name="menu"/> and picks <paramref name="item"/>.</summary>
    internal static void OpenMenu(TestHost h, string menu, string item)
    {
        var button = h.All(e => e.IsFocusable && e.GetAttribute("aria-label") == menu && e.Tag == "button")[0];
        ScrollTo(h, button);
        h.Click(button);
        h.Advance(300);
        h.Click(h.All(e => e.Role == Role.MenuItem && TestHost.TextOf(e) == item)[0]);
        h.Advance(500);
    }

    private static void OpenTab(TestHost h, string key, string shown)
    {
        h.Click(Loc.T(key));
        h.Until(() => h.Text().Contains(shown, StringComparison.Ordinal));
        h.Advance(300);
    }

    internal static void ScrollTo(TestHost h, string text)
    {
        // The innermost element around the text: a text node itself cannot be scrolled to.
        ScrollTo(h, h.All(e => e is not TextNodeElement && TestHost.TextOf(e) == text)[^1]);
    }

    internal static void ScrollTo(TestHost h, Element element)
    {
        // The nearest container is the card that clips it: what scrolls is further up.
        for (var scroller = element.GetScrollContainer(); scroller is not null; scroller = scroller.Element?.GetScrollContainer())
        {
            if (scroller.MaxOffset.Y <= 1) continue;
            _ = scroller.ScrollIntoView(element, ScrollAlignment.Center);
            h.Advance(300);
        }
    }

    /// <summary>A page over a server that also answers writes, with toasts and confirmations in its window.</summary>
    internal static Scene Resource(AppRoute route, FixtureSet fixtures, Action<WriteServer> server, Action<TestHost>? prepare = null)
    {
        var handler = new WriteServer(fixtures);
        server(handler);
        var (shell, attach) = ResourceShell(route, handler, fixtures.Now);
        return new Scene(new ShellView { Shell = shell }, async () =>
        {
            await shell.Context.Queries.WhenIdleAsync();
            await shell.Navigator.Current.WhenSettledAsync();
        }, h =>
        {
            attach(h);
            prepare?.Invoke(h);
        }, () =>
        {
            shell.Navigator.Current.Deactivate();
            shell.Context.Queries.Dispose();
        });
    }

    /// <summary>The shell over <paramref name="handler"/>; the action connects its toasts and confirmations to a window.</summary>
    internal static (ShellViewModel Shell, Action<TestHost> Attach) ResourceShell(AppRoute route, HttpMessageHandler handler, DateTimeOffset now)
    {
        UIRoot? root = null;
        var api = FixtureApi(handler);
        var context = PageContext.Create(api, UiThread.Instance, new WindowFeedback(() => root), clock: new FixedClock(now));
        var connection = new ConnectionViewModel(null, api, context.Queries);
        connection.AssumeConnected("http://127.0.0.1:17321");
        var shell = new ShellViewModel(DesktopPrefs.InMemory(), connection, context, AppModules.All);
        shell.Navigator.Navigate(route);
        return (shell, h => root = h.Root);
    }
}

/// <summary>The fixture set plus answers to writes, by <c>METHOD /path</c>; every write is logged with its body.</summary>
internal sealed class WriteServer(FixtureSet fixtures) : DelegatingHandler(fixtures.Handler())
{
    private readonly Dictionary<string, (int Status, string Body)> _replies = new(StringComparer.Ordinal);

    /// <summary>The writes received: method, path and query, body.</summary>
    public List<(string Request, string Body)> Log { get; } = [];

    public WriteServer Reply(string request, string body, int status = 200)
    {
        _replies[request] = (status, body);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Get) return await base.SendAsync(request, cancellationToken);
        var name = $"{request.Method} {request.RequestUri!.PathAndQuery}";
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Log) Log.Add((name, body));
        var (status, answer) = _replies.TryGetValue(name, out var reply) ? reply : (404, "{\"error\":\"no fixture\"}");
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
    }
}
