using System.Net;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Shell;

namespace Astra.Desktop.UiTests;

/// <summary>The privacy guard and smart routing (same names as the Avalonia client's scenes).</summary>
public static partial class Scenes
{
    static partial void AddRouting(Dictionary<string, Func<Scene>> d)
    {
        d["privacy__overview"] = () => PrivacyScene(null, Privacy());
        d["privacy__overview-empty"] = () => PrivacyScene(null, Privacy().Override("/api/privacy/events/stats", """{"events":0,"blocked":0,"dryRun":0,"redactions":0,"categories":[]}"""));
        d["privacy__logs"] = () => PrivacyScene("logs", Privacy());
        d["privacy__logs-empty"] = () => PrivacyScene("logs", Privacy().Override("/api/privacy/events", """{"items":[],"total":0,"page":1,"pageSize":50}"""));
        d["privacy__logs-paged"] = () => PrivacyScene("logs", Privacy().Override("/api/privacy/events", PrivacyEvents(total: 137)));
        d["privacy__rules"] = () => PrivacyScene("rules", Privacy());
        d["privacy__rules-sheet"] = () => PrivacyScene("rules", Privacy(), host =>
        {
            host.Click(Loc.T("settings.privacy.addRule"));
            host.Advance(400);
        });
        d["privacy__tester"] = () => PrivacyScene("tester", Privacy(), host =>
        {
            host.Type(host.Control(Loc.T("settings.privacy.tester"), 1), "mail john@acme.com and ann@acme.org, key sk-123");
            host.Click(Loc.T("settings.privacy.runTest"));
            host.Until(() => host.Text().Contains("api-key-openai", StringComparison.Ordinal));
        });
        d["privacy__error"] = () => PrivacyScene(null, Privacy().Override("/api/privacy/events/stats", """{"error":"stats unavailable"}""", 500));
        d["privacy__disabled"] = () => PrivacyScene(null, Privacy(enabled: false));

        d["smart-routing__unconfigured"] = () => RoutingScene(RoutingData.Unconfigured);
        d["smart-routing__configured"] = () => RoutingScene(RoutingData.Configured);
        d["smart-routing__custom-judge"] = () => RoutingScene(RoutingData.CustomJudge);
        d["smart-routing__test-result"] = () => RoutingScene(RoutingData.Configured, host =>
        {
            host.Type(host.Control(Loc.T("smartRouting.test.title")), "Refactor this module so the parser streams its input and add tests.");
            var run = host.Control(Loc.T("smartRouting.test.run"));
            ScrollPageTo(host, run);
            host.Click(run);
            host.Until(() => host.Text().Contains(Loc.T("smartRouting.test.result", ("grade", "Deep")), StringComparison.Ordinal));
            PageScroll(run)?.JumpTo(0, 0);
        });
        d["smart-routing__validation-error"] = () => RoutingScene(RoutingData.Unconfigured, host =>
        {
            host.Type(host.Control(Loc.T("smartRouting.judge.model")), "x");
            host.Key(AwAUI.Platform.PhysicalKey.Backspace, "Backspace");
            host.Click(Loc.T("smartRouting.enable"));
            host.Until(() => host.Text().Contains(Loc.T("smartRouting.problems"), StringComparison.Ordinal));
        });
        // Further down the page than the Avalonia pictures reach.
        d["smart-routing__grades"] = () => RoutingScene(RoutingData.Configured, host => ScrollToEnd(host, host.Control(Loc.T("smartRouting.enable"))));
    }

    internal static Scene PrivacyScene(string? tab, FixtureSet fixtures, Action<TestHost>? prepare = null, List<(string Method, string Path, string Body)>? log = null)
    {
        SettingsFormat.DisplayZone = TimeZoneInfo.Utc;
        return AreaPage(AppRoute.Privacy, tab, fixtures, PrivacyAnswer, prepare, log);
    }

    internal static Scene RoutingScene(string settings, Action<TestHost>? prepare = null, List<(string Method, string Path, string Body)>? log = null, Func<HttpRequestMessage, HttpResponseMessage?>? answer = null)
    {
        // The web capture runs in UTC (index.timeZone); the machine's zone would shift every time text.
        Astra.Desktop.Core.Plugins.PluginFormat.DisplayZone = TimeZoneInfo.Utc;
        return AreaPage(AppRoute.SmartRouting, null, RoutingData.Fixtures(settings), answer ?? RoutingData.Intercept, prepare, log);
    }

    // A saved policy is answered as it was sent, a dry run with two rules' hits.
    private static HttpResponseMessage? PrivacyAnswer(HttpRequestMessage request) => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
    {
        ("PUT", "/api/privacy") => AreaJson(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()),
        ("DELETE", "/api/privacy/events") => AreaJson("""{"cleared":137}"""),
        ("POST", "/api/privacy/dry-run") => AreaJson("""
            {"blocked":false,"hits":[{"ruleId":"email","category":"email","action":"redact","count":2,"samples":["jo••••om","an••••rg"]},{"ruleId":"api-key-openai","category":"api_key","action":"block","count":1,"samples":[]}],
             "wouldRedact":2,"categories":["email","api_key"]}
            """),
        _ => null,
    };

    internal const string PrivacyPolicy = """
        {"settings":{"enabled":true,"dryRun":false,"restoreResponses":true,"defaultAction":"redact","recordSamples":true,
          "categoryActions":{"email":"redact","phone":"warn","credit_card":"block","jwt":"off"},"clientDefaults":{},
          "customRules":[{"id":"custom-mj1k2l","name":"Internal ticket id","pattern":"TKT-\\d{6}","enabled":true},{"id":"custom-mj1k3m","name":"Employee no.","pattern":"EMP\\d{5}","enabled":false}]},
         "rules":[{"id":"api-key-openai","category":"api_key","description":"OpenAI / Anthropic / generic API keys"},{"id":"aws-access-key","category":"aws_key","description":"AWS access key ids and secrets"},
                  {"id":"jwt","category":"jwt","description":"JSON Web Tokens"},{"id":"private-key","category":"private_key","description":"PEM private keys"},
                  {"id":"email","category":"email","description":"Email addresses"},{"id":"phone-cn","category":"phone","description":"Mobile phone numbers"},
                  {"id":"ip-private","category":"intranet","description":"Private IP addresses and internal hosts"},{"id":"card","category":"credit_card","description":"Credit card numbers (Luhn)"},
                  {"id":"cn-id","category":"national_id","description":"National id numbers"},{"id":"password-kv","category":"credential","description":"password= / secret= pairs"}]}
        """;

    internal const string PrivacyStats = """
        {"events":214,"blocked":9,"dryRun":0,"redactions":187,"categories":[
          {"category":"email","requests":96,"hits":143,"warnHits":0,"blockHits":0,"redactHits":143},
          {"category":"api_key","requests":31,"hits":38,"warnHits":2,"blockHits":9,"redactHits":27},
          {"category":"phone","requests":22,"hits":25,"warnHits":25,"blockHits":0,"redactHits":0},
          {"category":"intranet","requests":12,"hits":17,"warnHits":0,"blockHits":0,"redactHits":17},
          {"category":"custom","requests":4,"hits":4,"warnHits":4,"blockHits":0,"redactHits":0}]}
        """;

    internal static string PrivacyEvents(int total = 5) => $$"""
        {"items":[
          {"id":"req_a1","startedAtUtc":"2026-10-26T11:42:10Z","clientKind":"claude-code","providerId":"anthropic","providerName":"Anthropic","requestedModel":"claude-sonnet-4","status":"success","dryRun":false,"blocked":true,"redactions":0,"hits":[{"ruleId":"api-key-openai","category":"api_key","action":"block","count":1,"samples":["sk-••••9f3a"]}]},
          {"id":"req_a2","startedAtUtc":"2026-10-26T11:20:41Z","clientKind":"codex","providerId":"openai","providerName":"OpenAI","requestedModel":"gpt-5","status":"success","dryRun":false,"blocked":false,"redactions":3,"hits":[{"ruleId":"email","category":"email","action":"redact","count":2,"samples":["jo••••om","an••••rg"]},{"ruleId":"phone-cn","category":"phone","action":"redact","count":1,"samples":["138••••5678"]},{"ruleId":"ip-private","category":"intranet","action":"redact","count":1,"samples":[]}]},
          {"id":"req_a3","startedAtUtc":"2026-10-26T09:05:12Z","clientKind":"gemini-cli","providerId":"openai","providerName":"OpenAI","requestedModel":"gemini-2.5-pro","status":"success","dryRun":true,"blocked":false,"redactions":0,"hits":[{"ruleId":"email","category":"email","action":"warn","count":1,"samples":["li••••om"]}]},
          {"id":"req_a4","startedAtUtc":"2026-10-25T17:31:00Z","clientKind":"opencode","providerId":"anthropic","providerName":"Anthropic","requestedModel":null,"status":"error","dryRun":false,"blocked":false,"redactions":0,"hits":[{"ruleId":"custom-mj1k2l","category":"custom","action":"warn","count":1,"samples":[]}]},
          {"id":"req_a5","startedAtUtc":"2026-10-25T08:12:44Z","clientKind":"plugin-demo","providerId":"anthropic","providerName":"Anthropic","requestedModel":"claude-opus-4","status":"success","dryRun":false,"blocked":false,"redactions":1,"hits":[]}],
         "total":{{total}},"page":1,"pageSize":50}
        """;

    internal static FixtureSet Privacy(bool enabled = true) => Fixtures()
        .Override("/api/privacy", enabled ? PrivacyPolicy : PrivacyPolicy.Replace("\"enabled\":true", "\"enabled\":false"))
        .Override("/api/privacy/events/stats", PrivacyStats)
        .Override("/api/privacy/events", PrivacyEvents());
}

/// <summary>Admin API answers of the Smart routing scenes (shapes of <c>SmartRoutingDto</c> and its test / refusal bodies).</summary>
internal static class RoutingData
{
    private const string Protocols = """[{"id":"typesafe","defaultBaseUrl":"https://api.typesafe.ai","defaultModel":"jev-latest"},{"id":"openai","defaultBaseUrl":"https://api.openai.com","defaultModel":"gpt-5-mini"}]""";

    private const string Instructions = "Read the user's latest request and choose the grade whose description fits it best.";

    private const string Models = """
        [{"id":"gpt-5-mini","name":"gpt-5-mini","providerId":"prov_openai","providerName":"OpenAI"},
         {"id":"gpt-5","name":"gpt-5","providerId":"prov_openai","providerName":"OpenAI"},
         {"id":"claude-sonnet-4","name":"claude-sonnet-4","providerId":"prov_anthropic","providerName":"Anthropic"},
         {"id":"claude-opus-4","name":"claude-opus-4","providerId":"prov_anthropic","providerName":"Anthropic"}]
        """;

    private static string Fill(string json) => json.Replace("@@INSTRUCTIONS@@", Instructions, StringComparison.Ordinal).Replace("@@PROTOCOLS@@", Protocols, StringComparison.Ordinal);

    /// <summary>Fresh install: off, no key, grades without models.</summary>
    public static readonly string Unconfigured = Fill("""
        {"enabled":false,"virtualModel":"astra-auto",
         "judge":{"protocol":"typesafe","effectiveBaseUrl":"https://api.typesafe.ai","hasApiKey":false,"model":"jev-latest","timeoutMs":2000},
         "grades":[{"id":"simple","name":"","description":"Quick questions, small edits, lookups","model":""},
                   {"id":"medium","name":"","description":"Everyday coding work and explanations","model":""},
                   {"id":"hard","name":"","description":"Architecture, hard debugging, long reasoning","model":""}],
         "rules":{"mode":"session","sessionTtlMinutes":30,"fallbackGrade":"medium","minConfidence":0.6,"contextTurns":2,"maxChars":4000},
         "status":{"breakerOpen":false,"pins":0,"recent":{"total":0,"outcomes":{}},"unreachable":[]},
         "defaultInstructions":"@@INSTRUCTIONS@@","protocols":@@PROTOCOLS@@}
        """);

    /// <summary>On, with a key and models, a status of recent decisions (most fell back) and a caller that cannot reach a grade.</summary>
    public static readonly string Configured = Fill("""
        {"enabled":true,"virtualModel":"astra-auto",
         "judge":{"protocol":"typesafe","baseUrl":"https://openrouter.ai/api","effectiveBaseUrl":"https://openrouter.ai/api","hasApiKey":true,"apiKeyMasked":"sk-or-…7f3a","model":"~typesafe/jev-latest","timeoutMs":2000},
         "grades":[{"id":"simple","name":"Quick","description":"Quick questions, small edits, lookups","model":"gpt-5-mini","providerId":"prov_openai"},
                   {"id":"medium","name":"Everyday","description":"Everyday coding work and explanations","model":"claude-sonnet-4","providerId":"prov_anthropic"},
                   {"id":"hard","name":"Deep","description":"Architecture, hard debugging, long reasoning","model":"claude-opus-4","providerId":"prov_anthropic"}],
         "rules":{"mode":"session","sessionTtlMinutes":30,"fallbackGrade":"medium","minConfidence":0.6,"contextTurns":2,"maxChars":4000},
         "status":{"breakerOpen":false,"pins":3,
           "recent":{"total":12,"outcomes":{"judge":4,"timeout":6,"low_confidence":2},"medianJudgeMs":1450,"lastFallback":"timeout","lastFallbackAt":"2026-10-26T11:41:00Z"},
           "unreachable":[{"caller":"claude-code","grade":"hard","model":"claude-opus-4","usedGrade":"medium","count":5,"lastAt":"2026-10-26T11:30:00Z","reason":"token_limited","providerName":"Anthropic"}]},
         "defaultInstructions":"@@INSTRUCTIONS@@","protocols":@@PROTOCOLS@@}
        """);

    /// <summary>A judge at an address of its own, with a key saved for another one: the key is about to be dropped.</summary>
    public static readonly string CustomJudge = Fill("""
        {"enabled":false,"virtualModel":"astra-auto",
         "judge":{"protocol":"openai","baseUrl":"https://judge.internal.example/v1","effectiveBaseUrl":"https://judge.internal.example/v1","hasApiKey":true,"apiKeyMasked":"sk-…91c2","model":"gpt-5-mini","timeoutMs":3000},
         "grades":[{"id":"simple","name":"Quick","description":"Quick questions","model":"gpt-5-mini","providerId":"prov_openai"},
                   {"id":"hard","name":"Deep","description":"Hard problems","model":"gpt-5","providerId":"prov_openai"}],
         "rules":{"mode":"turn","sessionTtlMinutes":30,"fallbackGrade":"hard","minConfidence":0.7,"contextTurns":2,"maxChars":4000},
         "status":{"breakerOpen":true,"pins":0,"recent":{"total":0,"outcomes":{}},"unreachable":[]},
         "defaultInstructions":"@@INSTRUCTIONS@@","protocols":@@PROTOCOLS@@}
        """);

    public static FixtureSet Fixtures(string settings) => Scenes.Fixtures()
        .Override("/api/smart-routing", settings)
        .Override("/api/smart-routing/models", Models);

    /// <summary>The writes of the scenes: a test answers, a save is refused with the problems the web shows.</summary>
    public static HttpResponseMessage? Intercept(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Post && path == "/api/smart-routing/test")
            return Scenes.AreaJson(
                """{"ok":true,"grade":"hard","gradeName":"Deep","model":"claude-opus-4","confidence":0.82,"confident":true,"judgeModel":"~typesafe/jev-latest","latencyMs":1180,"inputTokens":214,"outputTokens":3,"limitMs":2000,"newConnection":false}""");
        if (request.Method == HttpMethod.Put && path == "/api/smart-routing")
            return Scenes.AreaJson(
                """{"error":"invalid smart routing settings","details":{"problems":[{"code":"judge_key_missing","message":"The judge key is missing."},{"code":"judge_model_missing","message":"The judge model is missing.","field":"judge.model"},{"code":"grade_model_missing","message":"Grade has no model.","field":"grades[0].model"},{"code":"grade_model_missing","message":"Grade has no model.","field":"grades[1].model"}]}}""", HttpStatusCode.BadRequest);
        return null;
    }
}
