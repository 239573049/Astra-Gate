using Astra.Desktop.Core.I18n;
using Astra.Desktop.Pages.Mcp;
using Astra.Desktop.Shell;

namespace Astra.Desktop.UiTests;

/// <summary>The MCP gateway page (plan mcp-gateway) over the fixture set, and every write it can make.</summary>
public class McpPageTests
{
    private static ResourcesDriver Open(Action<WriteServer>? server = null, FixtureSet? fixtures = null) => new(AppRoute.Mcp, server, fixtures);

    [Fact]
    public void The_page_loads_its_queries_and_asks_for_nothing_else()
    {
        using var d = Open();
        var page = Assert.IsType<McpPage>(d.Page);
        Assert.Equal("MCP 网关", page.Title);
        Assert.True(page.Api.Settings.Data!.Enabled);
        Assert.Equal(["github", "docs", "notion"], page.Api.Servers.Data!.Select(s => s.Slug));
        Assert.Equal(4, page.Api.Calls.Data!.Count);
        Assert.Equal(["claude-code", "codex"], page.ClientApi.Entries.Data!.Select(e => e.Kind));
        Assert.Equal(["filesystem"], page.ClientApi.Servers.Data!.Select(e => e.Name));
        Assert.Empty(d.Unmatched);
        // The OAuth state keeps the name the web uses: the contract pins it, not the C# property name.
        Assert.True(page.Api.Servers.Data![0].OAuth!.Authorized);
        Assert.False(page.Api.Servers.Data![2].OAuth!.Authorized);
    }

    [Fact]
    public void The_view_shows_each_server_with_its_status_and_the_recent_calls()
    {
        using var d = Open();
        var text = d.Host.Text();
        string[] expected =
        [
            "http://127.0.0.1:17321/mcp", "GitHub", "Docs search", "Notion", Loc.T("mcp.status.ok"), Loc.T("mcp.status.needs_auth"),
            "github/search_issues", "docs/search", // the calls: server and the upstream's own tool name
            Loc.T("mcp.clients.title"), "Claude Code", Loc.T("mcp.clients.usesToken", ("name", "team-shared")),
            Loc.T("mcp.local.title"), "filesystem",
            "npx -y @modelcontextprotocol/server-filesystem /Users/dev/docs · " + Loc.T("mcp.local.envCount", ("count", 1)),
        ];
        foreach (var part in expected) Assert.Contains(part, text);
        Assert.True(d.Has(Loc.T("mcp.local.rewrite")));
    }

    [Fact]
    public void The_gateway_switch_and_the_origins_are_saved_apart()
    {
        using var d = Open(s => s.Reply("PUT /api/mcp/settings", """{"enabled":false,"allowedOrigins":["https://a.example"],"endpoint":"http://127.0.0.1:17321/mcp","allowRemoteAdmin":false}"""));
        d.Press("mcp.gateway.enable");
        var body = d.Sent("PUT /api/mcp/settings")!.AsObject();
        Assert.False(body["enabled"]!.GetValue<bool>());
        Assert.False(body.ContainsKey("allowedOrigins"));

        d.Type("mcp.gateway.origins", "https://a.example\n\n https://b.example ");
        d.Press("mcp.gateway.originsSave");
        d.SeeKey("common.saved");
        body = d.Sent("PUT /api/mcp/settings")!.AsObject();
        Assert.Equal(["https://a.example", "https://b.example"], ResourcesDriver.Strings(body["allowedOrigins"]));
        Assert.False(body.ContainsKey("enabled"));
    }

    [Fact]
    public void A_new_server_is_saved_once_it_has_a_name_an_address_and_its_header()
    {
        using var d = Open(s => s.Reply("POST /api/mcp/servers", ResourcesDriver.Item("/api/mcp/servers", 1)));
        d.Press("mcp.servers.add");
        Assert.False(d.Has(Loc.T("common.save")));
        d.Type("mcp.server.name", " Linear ");
        d.Type("mcp.server.url", "https://mcp.linear.app/mcp");
        Assert.True(d.Has(Loc.T("common.save")));
        d.Press("mcp.server.auth.header");
        Assert.False(d.Has(Loc.T("common.save")));
        d.Press("mcp.server.addHeader");
        d.Host.Type(d.Host.All(e => e.IsFocusable && e.GetAttribute("aria-label") == Loc.T("mcp.server.headerName"))[^1], "Authorization");
        d.Type("mcp.server.headerValue", "Bearer x");
        d.Press("common.save");
        var body = d.Sent("POST /api/mcp/servers")!;
        Assert.Equal("Linear", body["name"]!.GetValue<string>());
        Assert.Equal("header", body["authType"]!.GetValue<string>());
        Assert.Equal("Bearer x", body["headers"]!["Authorization"]!.GetValue<string>());
        Assert.False(body.AsObject().ContainsKey("slug"));
        d.SeeKey("mcp.server.created", ("name", "Docs search"));
        d.Gone(Loc.T("mcp.server.addTitle"));
    }

    [Fact]
    public void Editing_a_server_keeps_a_stored_header_it_never_shows()
    {
        using var d = Open(s => s.Reply("PATCH /api/mcp/servers/mcp_docs", ResourcesDriver.Item("/api/mcp/servers", 1)));
        d.Menu("Docs search", "common.edit");
        d.SeeKey("mcp.server.editTitle", ("name", "Docs search"));
        d.Type("mcp.server.timeout", "45");
        d.Press("common.save");
        var body = d.Sent("PATCH /api/mcp/servers/mcp_docs")!;
        Assert.Equal(45, body["timeoutSeconds"]!.GetValue<int>());
        Assert.True(body["headers"]!.AsObject().ContainsKey("Authorization"));
        Assert.Null(body["headers"]!["Authorization"]);
        d.SeeKey("mcp.server.saved", ("name", "Docs search"));
    }

    [Fact]
    public void A_refused_save_is_told_and_the_sheet_stays()
    {
        using var d = Open(s => s.Reply("PATCH /api/mcp/servers/mcp_docs", """{"error":"标识已被占用"}""", 409));
        d.Menu("Docs search", "common.edit");
        d.Press("common.save");
        d.See("标识已被占用");
        Assert.Contains(Loc.T("mcp.server.editTitle", ("name", "Docs search")), d.Host.Text());
    }

    [Fact]
    public void A_test_lists_the_tools_or_says_why_it_failed()
    {
        using var d = Open(s => s.Reply("POST /api/mcp/servers/mcp_notion/test", Scenes.McpTest));
        d.Press("mcp.server.test");
        d.SeeKey("mcp.server.testToolsTitle", ("name", "Notion"));
        Assert.Contains("create_issue", d.Host.Text());
        d.Press("common.close");
        d.Gone("create_issue");

        d.Server.Reply("POST /api/mcp/servers/mcp_notion/test", """{"ok":false,"status":"unreachable","message":"连接被拒绝","protocolVersion":null,"toolCount":0,"tools":[]}""");
        d.Press("mcp.server.test");
        d.SeeKey("mcp.server.testFailed", ("message", "连接被拒绝"));
    }

    [Fact]
    public void Authorizing_without_an_address_says_so_and_forgetting_asks_first()
    {
        using var d = Open(s => s.Reply("POST /api/mcp/servers/mcp_notion/oauth/start", """{"authorizationUrl":null,"message":null}""")
            .Reply("DELETE /api/mcp/servers/mcp_github/oauth", ResourcesDriver.Item("/api/mcp/servers", 0)));
        d.Press("mcp.server.authorize");
        d.SeeKey("mcp.server.authorizeNotNeeded");
        d.Menu("GitHub", "mcp.server.forget");
        d.SeeKey("mcp.server.forgetConfirm", ("name", "GitHub"));
        Assert.DoesNotContain("DELETE /api/mcp/servers/mcp_github/oauth", d.Writes);
        d.Press("mcp.server.forget");
        d.Sent("DELETE /api/mcp/servers/mcp_github/oauth");
        d.SeeKey("mcp.server.forgotten");
    }

    [Fact]
    public void Deleting_a_server_asks_first_and_cancel_keeps_it()
    {
        using var d = Open(s => s.Reply("DELETE /api/mcp/servers/mcp_docs", "", 204));
        d.Menu("Docs search", "common.delete");
        d.SeeKey("mcp.server.deleteConfirm", ("name", "Docs search"));
        d.Press("common.cancel");
        d.Gone(Loc.T("mcp.server.deleteDetail"));
        Assert.Empty(d.Writes);
        d.Menu("Docs search", "common.delete");
        d.Press("common.delete");
        d.Sent("DELETE /api/mcp/servers/mcp_docs");
        d.SeeKey("mcp.server.deleted", ("name", "Docs search"));
    }

    [Fact]
    public void The_gateway_entry_is_written_with_the_bound_token_and_taken_out()
    {
        using var d = Open(s => s.Reply("POST /api/clients/codex/mcp", ResourcesDriver.Item("/api/clients/mcp", 1)).Reply("DELETE /api/clients/claude-code/mcp", ResourcesDriver.Item("/api/clients/mcp", 0)));
        d.Press("mcp.clients.apply");
        var body = d.Sent("POST /api/clients/codex/mcp")!;
        Assert.Equal("tok_pool", body["tokenId"]!.GetValue<string>()); // the only token with MCP servers bound
        Assert.False(body["force"]!.GetValue<bool>());
        d.SeeKey("mcp.clients.applied", ("client", "Codex"));
        d.Press("mcp.clients.remove");
        d.Sent("DELETE /api/clients/claude-code/mcp");
        d.SeeKey("mcp.clients.removed", ("client", "Claude Code"));
    }

    [Fact]
    public void An_entry_the_user_changed_is_replaced_only_by_force_and_a_foreign_one_never()
    {
        var fixtures = Scenes.Fixtures().Override("/api/clients/mcp", Scenes.McpClientStates);
        using var d = Open(s => s.Reply("POST /api/clients/claude-code/mcp", ResourcesDriver.Item("/api/clients/mcp", 0)).Reply("DELETE /api/clients/claude-code/mcp?force=true", ResourcesDriver.Item("/api/clients/mcp", 0)), fixtures);
        Assert.False(d.Has(Loc.T("mcp.clients.apply"))); // Codex holds an entry that is not Astra's
        d.SeeKey("mcp.clients.conflict");
        d.SeeKey("mcp.clients.gatewayOff");
        d.PressNamed(Loc.T("mcp.clients.force"), 0); // the one below is the user's own server's
        Assert.True(d.Sent("POST /api/clients/claude-code/mcp")!["force"]!.GetValue<bool>());
        d.Press("mcp.clients.forceRemove");
        Assert.DoesNotContain("DELETE /api/clients/claude-code/mcp?force=true", d.Writes);
        d.Press("mcp.clients.forceRemove");
        d.Sent("DELETE /api/clients/claude-code/mcp?force=true");
    }

    [Fact]
    public void An_own_server_is_a_command_or_an_address()
    {
        using var d = Open(s => s.Reply("POST /api/mcp/local", ResourcesDriver.Item("/api/mcp/local", 0)));
        d.Press("mcp.local.add");
        d.Type("mcp.local.name", "memory");
        Assert.False(d.Has(Loc.T("common.save")));
        d.Type("mcp.local.command", "npx");
        d.Type("mcp.local.args", "-y\nserver-memory");
        d.Type("mcp.local.env", "API_KEY");
        d.SeeKey("mcp.local.envInvalid");
        Assert.False(d.Has(Loc.T("common.save")));
        d.Type("mcp.local.env", "API_KEY=a=b");
        d.Gone(Loc.T("mcp.local.envInvalid"));
        d.PressNamed("OpenCode");
        d.Press("common.save");
        var body = d.Sent("POST /api/mcp/local")!;
        Assert.Equal("stdio", body["transport"]!.GetValue<string>());
        Assert.Equal(["-y", "server-memory"], ResourcesDriver.Strings(body["args"]));
        Assert.Equal("a=b", body["env"]!["API_KEY"]!.GetValue<string>());
        Assert.Equal(["claude-code", "codex", "gemini-cli", "qwen-code"], ResourcesDriver.Strings(body["clients"]));
        d.SeeKey("mcp.local.created", ("name", "filesystem"));

        d.Gone(Loc.T("mcp.local.addTitle"));
        d.Press("mcp.local.add");
        d.Type("mcp.local.name", "remote");
        d.Press("mcp.local.transport.http");
        d.Type("mcp.local.url", "https://mcp.example.com/mcp");
        d.Type("mcp.local.headers", "Authorization: Bearer x");
        d.Press("common.save");
        d.Host.Until(() => d.Writes.Count == 2);
        body = d.Sent("POST /api/mcp/local")!;
        Assert.Equal("http", body["transport"]!.GetValue<string>());
        Assert.Equal("Bearer x", body["headers"]!["Authorization"]!.GetValue<string>());
        Assert.Null(body["command"]);
    }

    [Fact]
    public void Editing_an_own_server_leaves_its_stored_variables_alone()
    {
        using var d = Open(s => s.Reply("PUT /api/mcp/local/loc_files", ResourcesDriver.Item("/api/mcp/local", 0)));
        d.Menu("filesystem", "common.edit");
        d.SeeKey("mcp.local.envKept", ("names", "API_KEY"));
        d.Press("common.save");
        var body = d.Sent("PUT /api/mcp/local/loc_files")!;
        Assert.Null(body["env"]);
        Assert.Equal(["claude-code", "codex"], ResourcesDriver.Strings(body["clients"]));
    }

    [Fact]
    public void An_own_server_is_written_again_overwritten_and_deleted()
    {
        using var d = Open(s => s.Reply("POST /api/mcp/local/loc_files/apply", ResourcesDriver.Item("/api/mcp/local", 0))
            .Reply("POST /api/mcp/local/loc_files/apply?force=true", ResourcesDriver.Item("/api/mcp/local", 0)).Reply("DELETE /api/mcp/local/loc_files", "", 204));
        d.Press("mcp.local.rewrite");
        d.Sent("POST /api/mcp/local/loc_files/apply");
        d.SeeKey("mcp.local.applied", ("name", "filesystem"));
        d.Press("mcp.clients.force");
        d.Sent("POST /api/mcp/local/loc_files/apply?force=true");
        d.Menu("filesystem", "common.delete");
        d.Press("common.delete");
        d.Sent("DELETE /api/mcp/local/loc_files");
        d.SeeKey("mcp.local.deleted", ("name", "filesystem"));
    }

    [Fact]
    public void Importing_takes_only_what_is_ticked_and_says_what_was_left()
    {
        using var d = Open(s => s.Reply("POST /api/mcp/local/import", $$"""{"imported":[{{ResourcesDriver.Item("/api/mcp/local", 0)}}],"skipped":[{"kind":"codex","name":"x","reason":"同名"}]}"""));
        d.Press("mcp.local.import");
        d.See("server-memory");
        Assert.False(d.Has(Loc.T("mcp.local.importRun")));
        Assert.False(d.Has("Claude Code · legacy")); // shown, but it cannot be carried
        d.PressNamed("Claude Code · memory");
        d.Press("mcp.local.importRun");
        var items = d.Sent("POST /api/mcp/local/import")!["items"]!.AsArray();
        Assert.Equal("memory", Assert.Single(items)!["name"]!.GetValue<string>());
        d.SeeKey("mcp.local.importDone", ("count", 1));
        d.See("x: 同名");
    }
}
