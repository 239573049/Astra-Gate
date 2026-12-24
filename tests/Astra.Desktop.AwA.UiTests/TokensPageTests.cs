using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Tokens;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>The token list, its sheets and a token's detail driven with the pointer and the keyboard; writes are seen by a recording handler.</summary>
public sealed class TokensPageTests : IDisposable
{
    private readonly TestHost _host = new(1440, 1400);
    private readonly Writes _writes = new(Scenes.Fixtures().Handler());
    private readonly ShellViewModel _shell;

    public TokensPageTests()
    {
        _shell = OverviewAndTokens.BuildShell(_writes, Scenes.Fixtures().Now, () => _host.Root);
        _shell.Navigator.Navigate(AppRoute.Tokens);
        _host.Mount(new ShellView { Shell = _shell });
        Settle();
    }

    public void Dispose()
    {
        OverviewAndTokens.TearDown(_shell);
        _host.Dispose();
    }

    private TokensPage Page => (TokensPage)_shell.Navigator.Current;

    private void Settle()
    {
        _host.Await(OverviewAndTokens.Settled(_shell));
        _host.Advance(600);
    }

    private void Edit(string id)
    {
        Page.BeginEdit(Page.Tokens.Data!.First(t => t.Id == id));
        Settle();
    }

    private JsonNode Save()
    {
        _host.Click(Loc.T("common.save"));
        _host.Until(() => _writes.Log.Any(w => w.Method == "PATCH"));
        Settle();
        Assert.DoesNotContain(Loc.T("tokens.limitsHint"), _host.Text());
        return JsonNode.Parse(_writes.Log.Last(w => w.Method == "PATCH").Body)!;
    }

    private void MenuItem(int row, string label)
    {
        _host.Click(Loc.T("common.more"), row);
        _host.Advance(300);
        _host.Click(_host.All(e => e.Role == Role.MenuItem && TestHost.TextOf(e) == label)[0]);
        _host.Advance(600);
    }

    [Fact]
    public void Creating_needs_a_name_and_closes_when_made()
    {
        _host.Click(Loc.T("tokens.add"));
        _host.Advance(500);
        // Off until there is a name.
        Assert.Throws<InvalidOperationException>(() => _host.Control(Loc.T("common.create")));
        _host.Type(_host.Control(Loc.T("tokens.name")), new string('x', 70));
        _host.Click(Loc.T("common.create"));
        _host.Until(() => _writes.Log.Count > 0);
        Settle();
        Assert.Equal(64, ((string)JsonNode.Parse(_writes.Log[0].Body)!["name"]!).Length);
        Assert.DoesNotContain(Loc.T("tokens.directNone"), _host.Text());
    }

    [Fact]
    public void A_line_opens_and_leads_to_the_detail_and_back()
    {
        Assert.DoesNotContain(Loc.T("tokens.detail.open"), _host.Text());
        // Anywhere on the line, not only its arrow.
        _host.Click(_host.All(e => TestHost.TextOf(e) == "ci-bot" && e.Children.Count == 0)[0]);
        Assert.Contains(Loc.T("tokens.detail.open"), _host.Text());
        _host.Click(Loc.T("tokens.details"), 1);
        Assert.DoesNotContain(Loc.T("tokens.detail.open"), _host.Text());
        _host.Click(Loc.T("tokens.details"), 1);
        _host.Click(Loc.T("tokens.detail.open"));
        Settle();
        var detail = Assert.IsType<TokenDetailPage>(_shell.Navigator.Current);
        Assert.Equal("tok_ci", detail.Id);
        Assert.False(detail.NeedsBack);
        _host.Click(Loc.T(StatsRange.LabelKey(StatsRange.Today)));
        Settle();
        Assert.Equal(StatsRange.Today, detail.Range);
        Assert.Contains("$6.36", _host.Text());
        _shell.Navigator.GoBack();
        Settle();
        Assert.Contains(Loc.T("tokens.detail.open"), _host.Text());
        Assert.Empty(_host.Diagnostics);
    }

    [Fact]
    public void The_menu_edits_disables_and_deletes_but_not_the_default()
    {
        _host.Click(Loc.T("common.more"), 0);
        _host.Advance(300);
        Assert.DoesNotContain(_host.All(e => e.Role == Role.MenuItem), e => TestHost.TextOf(e) == Loc.T("tokens.delete"));
        _host.Key(PhysicalKey.Escape, "Escape");
        _host.Advance(300);

        MenuItem(1, Loc.T("tokens.disable"));
        Assert.Contains(Loc.T("tokens.disableDetail"), _host.Text());
        Assert.Empty(_writes.Log);
        _host.Click(Loc.T("tokens.disable"));
        _host.Until(() => _writes.Log.Count == 1);
        Settle();
        Assert.False((bool)JsonNode.Parse(_writes.Log[0].Body)!["enabled"]!);

        MenuItem(1, Loc.T("tokens.delete"));
        _host.Click(Loc.T("common.delete"));
        _host.Until(() => _writes.Log.Count == 2);
        Assert.Equal(("DELETE", "/api/tokens/tok_ci"), (_writes.Log[1].Method, _writes.Log[1].Path));
        Settle();
        MenuItem(1, Loc.T("tokens.settings"));
        Assert.Contains(Loc.T("tokens.settingsTitle", ("name", "ci-bot")), _host.Text());
    }

    [Fact]
    public void Settings_are_saved_as_edited()
    {
        Edit("tok_ci");
        _host.Type(_host.Control(Loc.T("tokens.name")), "ci-2");
        _host.Type(_host.Control(Loc.T("tokens.limitValue"), 0), "7.5");
        _host.Click(Loc.T("tokens.removeLimit"), 1);
        _host.Click(Loc.T("tokens.addLimit"));
        _host.Type(_host.Control(Loc.T("tokens.limitValue"), 1), "9");
        _host.Type(_host.Control(Loc.T("tokens.rpm")), "30");
        _host.Click("GitHub");
        _host.Click(Loc.T("tokens.allowedClientsAny"));
        var body = Save();
        Assert.Equal("ci-2", (string)body["name"]!);
        Assert.Equal(2, body["limits"]!["budgets"]!.AsArray().Count);
        Assert.Equal(7.5m, (decimal)body["limits"]!["budgets"]![0]!["limit"]!);
        Assert.Equal(30, (int)body["limits"]!["rpm"]!);
        Assert.Single(body["mcpServers"]!.AsArray());
        Assert.Null(body["allowedClients"]);
    }

    [Fact]
    public void The_pool_is_reordered_by_the_grip_and_the_keyboard()
    {
        Edit("tok_pool");
        List<Element> Grips() => _host.All(e => e.AriaLabel?.StartsWith(Loc.T("tokens.pool.title") + " · ", StringComparison.Ordinal) == true);
        Assert.EndsWith("OpenAI", Grips()[0].AriaLabel);
        var from = Grips()[0].GetBoundingClientRect().Center;
        Pointer(RawPointerEventType.Down, from, PointerButtons.Left, PointerButtons.Left);
        Pointer(RawPointerEventType.Move, new Point(from.X, from.Y + 40), PointerButtons.None, PointerButtons.Left);
        // Escape gives the drag up and leaves the sheet open.
        _host.Key(PhysicalKey.Escape, "Escape");
        Pointer(RawPointerEventType.Up, new Point(from.X, from.Y + 40), PointerButtons.Left, PointerButtons.None);
        Assert.EndsWith("OpenAI", Grips()[0].AriaLabel);

        Pointer(RawPointerEventType.Down, from, PointerButtons.Left, PointerButtons.Left);
        Pointer(RawPointerEventType.Move, new Point(from.X, from.Y + 40), PointerButtons.None, PointerButtons.Left);
        Pointer(RawPointerEventType.Up, new Point(from.X, from.Y + 40), PointerButtons.Left, PointerButtons.None);
        Assert.EndsWith("Anthropic", Grips()[0].AriaLabel);

        Grips()[0].Focus();
        _host.Key(PhysicalKey.ArrowDown, "ArrowDown", KeyModifiers.Alt);
        Assert.EndsWith("OpenAI", Grips()[0].AriaLabel);
        _host.Key(PhysicalKey.ArrowUp, "ArrowUp", KeyModifiers.Alt);
        Assert.EndsWith("Anthropic", Grips()[0].AriaLabel);

        _host.Click(Loc.T("tokens.strategy.tiered"));
        _host.Advance(200);
        Assert.NotNull(_host.Control(Loc.T("tokens.pool.tier")));
        _host.Click(Loc.T("tokens.pool.sticky"));
        var pool = Save()["pool"]!;
        Assert.Equal(["tiered", "off"], [(string)pool["strategy"]!, (string)pool["sticky"]!]);
        Assert.Equal("prov_anthropic", (string)pool["members"]![0]!["providerId"]!);
        Assert.Empty(_host.Diagnostics);
    }

    private TimeSpan _at = TimeSpan.FromMinutes(5);

    private void Pointer(RawPointerEventType type, Point at, PointerButtons changed, PointerButtons buttons)
    {
        _at += TimeSpan.FromMilliseconds(16);
        _host.Root.Input.DispatchPointer(new RawPointerEvent(type, PointerType.Mouse, 1, at, changed, buttons, KeyModifiers.None, _at));
        _host.Frame();
    }

    /// <summary>The fixtures; a write is noted and answered with the first token.</summary>
    private sealed class Writes(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public List<(string Method, string Path, string Body)> Log { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get || !path.StartsWith("/api/tokens", StringComparison.Ordinal)) return await base.SendAsync(request, cancellationToken);
            Log.Add((request.Method.Method, path, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            var tokens = (JsonArray)JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "tokens.json"), cancellationToken))!;
            var body = request.Method == HttpMethod.Delete ? """{"token":null,"rewritten":[],"skipped":[]}""" : tokens[0]!.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
