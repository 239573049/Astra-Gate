using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Plugins;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Plugins;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;

namespace Astra.Desktop.UiTests;

/// <summary>
/// Scenes of the Plugins page: installed with and without plugins, the market and a search, the runtime in its three Bun states, a job, and the options /
/// install / import sheets. The default fixture set has no plugin data, so each scene brings its own answers (<see cref="PluginData"/>).
/// </summary>
public static partial class Scenes
{
    static partial void AddPlugins(Dictionary<string, Func<Scene>> d)
    {
        d["plugins__installed"] = () => PluginsScene(PluginData.Fixtures());
        d["plugins__installed-empty"] = () => PluginsScene(PluginData.Fixtures().Override("/api/plugins", PluginData.List("[]", PluginData.BunReady)));
        d["plugins__market"] = () => PluginsScene(PluginData.Fixtures(), "market");
        d["plugins__market-search"] = () => PluginsScene(PluginData.Fixtures(), "market", async (page, queries) =>
        {
            page.Model.SearchText = "word";
            await Task.Delay(700); // the search waits for the text to rest (400 ms)
            await queries.WhenIdleAsync();
        });
        d["plugins__runtime-bun-missing"] = () => PluginsScene(PluginData.Fixtures().Override("/api/plugins", PluginData.List(PluginData.Installed, PluginData.BunMissing)), "runtime");
        d["plugins__runtime-bun-installing"] = () => PluginsScene(PluginData.Fixtures().Override("/api/plugins", PluginData.List(PluginData.Installed, PluginData.BunInstalling)), "runtime");
        d["plugins__runtime-bun-ready"] = () => PluginsScene(PluginData.Fixtures(), "runtime");
        d["plugins__job-running"] = () => PluginsScene(PluginData.Fixtures().Override("/api/plugins/jobs/j1", PluginData.JobRunning), null, async (page, queries) =>
        {
            page.Model.JobId = "j1";
            await queries.WhenIdleAsync();
        });
        d["plugins__detail-sheet"] = () => PluginsScene(PluginData.Fixtures(), null, async (page, queries) =>
        {
            page.Model.Editing = page.Model.Installed.First(p => p.Middleware is not null);
            await queries.WhenIdleAsync();
        });
        d["plugins__add-sheet"] = () => PluginsScene(PluginData.Fixtures(), null, (page, _) =>
        {
            page.Model.Adding = true;
            return Task.CompletedTask;
        });
        d["plugins__import-sheet"] = () => PluginsScene(PluginData.Fixtures(), null, async (page, queries) =>
        {
            page.Model.Importing = true;
            await queries.WhenIdleAsync();
        });
    }

    private static Scene PluginsScene(FixtureSet fixtures, string? tab = null, Func<PluginsPage, QueryClient, Task>? after = null)
    {
        // The web capture runs in UTC (index.timeZone); the machine's zone would shift every time text.
        PluginFormat.DisplayZone = TimeZoneInfo.Utc;
        var shell = BuildShell(fixtures);
        shell.Navigator.Navigate(AppRoute.Plugins, tab);
        return new Scene(new ShellView { Shell = shell }, async () =>
        {
            await shell.Context.Queries.WhenIdleAsync();
            await shell.Navigator.Current.WhenSettledAsync();
            if (after is null || shell.Navigator.Current is not PluginsPage page) return;
            await after(page, shell.Context.Queries);
            await shell.Context.Queries.WhenIdleAsync();
        }, null, () =>
        {
            shell.Navigator.Current.Deactivate();
            shell.Context.Queries.Dispose();
        });
    }
}

/// <summary>Admin API answers of the Plugins page's scenes (shapes of <c>PluginsDto</c>, <c>PluginHostStatusDto</c>, <c>MarketListingDto</c> …).</summary>
internal static class PluginData
{
    public const string BunReady = """{"path":"/Users/demo/.astra/plugins/runtime/bun-1.2.23/bun","version":"1.2.23","downloading":false,"target":"darwin-aarch64"}""";
    public const string BunMissing = """{"version":"1.2.23","downloading":false,"target":"darwin-aarch64"}""";
    public const string BunInstalling = """{"version":"1.2.23","downloading":true,"target":"darwin-aarch64"}""";

    /// <summary>Installed plugins: gateway middleware with counters, a provider plugin another also serves, an agent, a local one that is off.</summary>
    public const string Installed = """
        [
          {"spec":"@astragate-community/middleware-word-guard","name":"@astragate-community/middleware-word-guard","shortName":"word-guard","version":"0.1.4","enabled":true,"kinds":["middleware"],"source":"market","options":{"words":["secret","password"],"action":"mask"},"optionsExample":{"words":["example"]},"isPath":false,
           "middleware":{"hooks":["onRequest","onResponse"],"calls":1280,"avgMicros":42.37,"failures":2,"lastError":"regex timed out on a 2 MB prompt"}},
          {"spec":"@astragate-community/middleware-model-map","name":"@astragate-community/middleware-model-map","shortName":"model-map","version":"0.1.4","enabled":true,"kinds":["middleware"],"source":"market","optionsExample":{"map":{"gpt-4":"gpt-5"}},"isPath":false,
           "middleware":{"hooks":["onRequest"],"calls":310,"avgMicros":8.5,"failures":0}},
          {"spec":"@astragate-community/cursor-auth","name":"@astragate-community/cursor-auth","shortName":"cursor-auth","version":"0.2.14","enabled":true,"kinds":["provider"],"source":"market","icon":"https://unpkg.com/@lobehub/icons-static-svg@1.95.1/icons/cursor.svg","isPath":false},
          {"spec":"@astragate-community/aider","name":"@astragate-community/aider","shortName":"aider","version":"0.1.1","enabled":true,"kinds":["agent"],"source":"market","isPath":false,"agent":{"id":"aider","kind":"plugin-aider","name":"Aider"}},
          {"spec":"/Users/demo/plugins/my-provider","name":"my-provider","shortName":"my-provider","enabled":false,"kinds":["provider","pi"],"source":"path","isPath":true,"error":"/Users/demo/plugins/my-provider/package.json is missing: install it again"}
        ]
        """;

    public static string List(string plugins, string bun) => $$"""{"plugins":{{plugins}},"preferences":{"cursor":"@astragate-community/cursor-auth"},"runtime":{{bun}}}""";

    public const string Host = """
        {"running":true,"plugins":[
          {"spec":"@astragate-community/cursor-auth","provides":["cursor","cursor-pro"],"servedBy":{"cursor-pro":"@someone/other-cursor"}},
          {"spec":"/Users/demo/plugins/my-provider","error":"Cannot find module 'zod'","provides":[],"servedBy":{}}],
         "recent":[
          {"at":"2026-10-26T11:48:00Z","variant":"success","title":"Cursor","message":"Signed in as demo@example.com"},
          {"at":"2026-10-26T10:02:00Z","variant":"warning","title":"","message":"Token expires in 3 days"},
          {"at":"2026-10-25T21:30:00Z","variant":"error","title":"my-provider","message":"Cannot find module 'zod'"}]}
        """;

    public const string Market = """
        [
          {"package":"@astragate-community/middleware-word-guard","name":"Word Guard","kind":"middleware","providers":[],"summary":{"en":"Masks or blocks configured words in requests before they leave your machine.","zh":"在请求离开本机之前，遮盖或拦截配置的敏感词。"},"latest":"0.1.4","origin":"upstream","tags":[],"tarballs":[]},
          {"package":"@astragate-community/middleware-model-map","name":"Model Map","kind":"middleware","providers":[],"summary":{"en":"Rewrites the model a client asks for.","zh":"改写客户端请求的模型名。"},"latest":"0.1.4","origin":"upstream","tags":[],"tarballs":[]},
          {"package":"@astragate-community/middleware-think-tags","name":"Think Tags","kind":"middleware","providers":[],"summary":{"en":"Moves <think> blocks into reasoning content.","zh":"把 <think> 段落移到 reasoning 字段。"},"latest":"0.1.3","origin":"astra","tags":[],"minAstraVersion":"0.11.0","tarballs":[]},
          {"package":"@astragate-community/cursor-auth","name":"Cursor","kind":"provider","providers":["cursor"],"summary":{"en":"Use your Cursor subscription as a provider.","zh":"把 Cursor 订阅作为提供商使用。"},"latest":"0.2.14","origin":"upstream","tags":[],"tarballs":[]},
          {"package":"@astragate-community/kiro-auth","name":"Kiro","kind":"provider","providers":["kiro"],"summary":{"en":"Use your Kiro subscription as a provider.","zh":"把 Kiro 订阅作为提供商使用。"},"latest":"0.1.12","origin":"upstream","tags":[],"tarballs":[]},
          {"package":"@astragate-community/qoder-auth","name":"Qoder","kind":"provider","providers":["qoder"],"summary":{"en":"Use your Qoder subscription as a provider.","zh":"把 Qoder 订阅作为提供商使用。"},"latest":"0.2.17","origin":"upstream","tags":[],"tarballs":[]},
          {"package":"@astragate-community/aider","name":"Aider","kind":"agent","providers":[],"summary":{"en":"Aider on the Clients page: pick one of the gateway's models for it, and switch it off to put its config back.","zh":"把 Aider 加到客户端页。"},"latest":"0.1.1","origin":"upstream","tags":[],"tarballs":[]},
          {"package":"@astragate-community/zed-auth","name":"Zed","kind":"provider","providers":["zed"],"summary":{"en":"Use your Zed subscription as a provider.","zh":"把 Zed 订阅作为提供商使用。"},"latest":"0.1.9","origin":"upstream","tags":[],"tarballs":[]},
          {"package":"@astragate-community/trae-auth","name":"Trae","kind":"provider","providers":["trae"],"summary":{"en":"Use your Trae subscription as a provider.","zh":"把 Trae 订阅作为提供商使用。"},"latest":"0.2.11","origin":"upstream","tags":[],"tarballs":[]}
        ]
        """;

    public const string Search = """
        [
          {"spec":"@astragate-community/middleware-word-guard","name":"Word Guard","description":"Masks or blocks configured words in requests before they leave your machine.","version":"0.1.4","source":"astra","kind":"middleware","stars":0},
          {"spec":"opencode-word-filter","name":"opencode-word-filter","description":"Filter words from OpenCode prompts.","version":"1.0.2","source":"npm","kind":"provider","stars":0},
          {"spec":"github:someone/magpie-wordlist","name":"magpie-wordlist","description":"A word list plugin for magpie.","source":"github","kind":"middleware","stars":42}
        ]
        """;

    public const string Magpie = """{"found":true,"path":"/Users/demo/.magpie/plugins.json","plugins":[{"spec":"opencode-gemini-auth","off":false,"hasOptions":false,"installed":false},{"spec":"@astragate-community/cursor-auth","off":false,"hasOptions":true,"installed":true},{"spec":"magpie-plugin-notify","off":true,"hasOptions":false,"installed":false}],"signIns":2}""";

    public const string JobRunning = """{"id":"j1","action":"add","target":"@astragate-community/kiro-auth","state":"running","startedAt":"2026-10-26T11:59:30Z","log":["Installing @astragate-community/kiro-auth from the market","downloading kiro-auth-0.1.12.tgz (4.1 kB)","verifying sha256 …","bun add /Users/demo/.astra/plugins/packages/kiro-auth-0.1.12.tgz"],"result":null}""";

    public static FixtureSet Fixtures() => Scenes.Fixtures()
        .Override("/api/plugins", List(Installed, BunReady))
        .Override("/api/plugins/host", Host)
        .Override("/api/plugins/market", Market)
        .Override("/api/plugins/search", Search)
        .Override("/api/plugins/import-magpie", Magpie);
}
