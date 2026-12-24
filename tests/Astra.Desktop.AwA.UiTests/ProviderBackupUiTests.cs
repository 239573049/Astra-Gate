using System.Text.Json.Nodes;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Pages.Providers;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>Opens the backup sheet with its file dialogs replaced.</summary>
internal sealed partial class BackupStage : View
{
    public ProvidersViewModel Page { get; set; } = null!;

    public IBackupFiles Files { get; set; } = null!;

    protected override Node Render() => new Div
    {
        Class = "h-full w-full",
        Children = [Ui.Button("open", () => _ = Overlays.ShowAsync(() => new ProviderBackupSheet { Host = Page, Files = Files })), new OverlayHost()],
    };
}

/// <summary>Issue #33 on the desktop: removing several of a provider's models at once, batches of providers, and the backup and restore sheet.</summary>
public class ProviderBackupUiTests
{
    private const string Delete = "POST /api/providers/prov_openai/models/delete";
    private const string PlainFile = """{"format":"astra-providers","version":1,"secrets":"none","providers":[{"name":"Alpha"},{"name":"Beta"}]}""";
    private const string EncryptedFile = """{"format":"astra-providers","version":1,"secrets":"passphrase","providers":[{"name":"Alpha"}]}""";
    private const string PreviewCall = "POST /api/providers/backup/preview";
    private const string ImportCall = "POST /api/providers/backup/import";
    private const string DavSaved = """{"configured":true,"url":"https://dav.example.com/dav","username":"me","hasPassword":true,"folder":"astra"}""";
    private const string Phrase = "correct horse battery";

    private sealed class FakeFiles(string? toRead) : IBackupFiles
    {
        public string? Saved { get; private set; }

        public string? SavedName { get; private set; }

        public Task<string?> ReadAsync() => Task.FromResult(toRead);

        public Task<bool> SaveAsync(string suggestedName, string text)
        {
            (SavedName, Saved) = (suggestedName, text);
            return Task.FromResult(true);
        }
    }

    /// <summary>The sheet, open, over a server that answers every backup route.</summary>
    private sealed class Sheet : IDisposable
    {
        private readonly ProvidersViewModel _page;

        public Sheet(string? file = null, bool dav = false, string restored = PlainFile)
        {
            var fx = Scenes.Fixtures();
            Tap = new RequestTap(fx.Handler());
            Tap.Answers["POST /api/providers/backup/export"] = EncryptedFile;
            Tap.Answers[PreviewCall] = """
                {"secrets":"none","items":[
                  {"index":0,"name":"Alpha","status":"new","modelCount":2,"hasKey":false,"endpoints":[{"protocol":"openai-chat","baseUrl":"https://a.example/v1"}],"ignored":[]},
                  {"index":1,"name":"Beta","status":"same","modelCount":1,"hasKey":true,"keyMasked":"sk-…1234","existing":{"id":"p1","name":"Beta"},"ignored":[]}]}
                """;
            Tap.Answers[ImportCall] = """{"added":[{"id":"n1","name":"Alpha"}],"skipped":[{"index":1,"reason":"same"}]}""";
            const string none = """{"configured":false,"url":"","username":"","hasPassword":false,"folder":"astra"}""";
            Tap.Answers["GET /api/backup/webdav"] = dav ? DavSaved : none;
            Tap.Answers["PUT /api/backup/webdav"] = DavSaved;
            Tap.Answers["DELETE /api/backup/webdav"] = none;
            Tap.Answers["POST /api/backup/webdav/test"] = """{"ok":true}""";
            Tap.Answers["POST /api/backup/webdav/upload"] = """{"uploaded":3,"name":"providers-20261113T000000Z.json"}""";
            Tap.Answers["POST /api/backup/webdav/restore"] = restored;
            Files = new FakeFiles(file);
            Host = new TestHost();
            var context = Astra.Desktop.Shell.PageContext.Create(Scenes.FixtureApi(Tap), Astra.Desktop.Platform.UiThread.Instance, clock: new Astra.Desktop.Core.Shell.FixedClock(fx.Now));
            _page = new ProvidersViewModel(context, null);
            Host.Mount(new BackupStage { Page = _page, Files = Files });
            Host.Click("open");
            Host.Settle("backup.title");
            if (dav) Host.Until(() => Has("backup.webdav.upload"), what: "WebDAV settings");
        }

        public TestHost Host { get; }

        public RequestTap Tap { get; }

        public FakeFiles Files { get; }

        public bool Has(string key) => Host.Text().Contains(Loc.T(key), StringComparison.Ordinal);

        public Element Named(string key) => Host.Control(Loc.T(key));

        public void Press(string key)
        {
            var button = Named(key);
            Host.Reveal(button);
            Host.Click(button);
            Host.Advance(300);
        }

        public void Type(string key, string text) => Host.Type(Named(key), text);

        public void Sent(string call) => Host.Until(() => Tap.Count(call) > 0, what: call);

        // Choosing the file and waiting for its preview.
        public void Preview(string by)
        {
            Press(by);
            Sent(PreviewCall);
            Host.Until(() => Host.Text().Contains("https://a.example/v1", StringComparison.Ordinal), what: "preview");
        }

        public void Dispose()
        {
            Host.Dispose();
            _page.Context!.Queries.Dispose();
        }
    }

    [Fact]
    public void Ticked_models_are_removed_in_one_request_and_the_selection_clears()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Tap.Answers[Delete] = """{"deleted":2}""";
        Assert.False(s.Shows("providers.removeSelected")); // nothing ticked: no button
        s.Host.Click(Loc.T("providers.selectModel", ("id", "gpt-4.1")));
        s.Host.Click(Loc.T("providers.selectModel", ("id", "gpt-5")));
        s.Host.Click(Loc.T("providers.removeSelected"));
        s.Sent(Delete);
        Assert.Equal("""{"ids":[100,103]}""", s.Tap.Body(Delete));
        Assert.False(s.Shows("providers.removeSelected"));
    }

    [Fact]
    public void Declining_the_confirmation_removes_nothing()
    {
        using var s = ProviderStage.OpenDetail("prov_openai");
        s.Feedback.Answer = false;
        s.Host.Click(Loc.T("providers.selectModel", ("id", "gpt-4.1-mini")));
        s.Host.Click(Loc.T("providers.removeSelected"));
        s.Settle();
        Assert.Empty(s.Tap.Calls);
        Assert.True(s.Shows("providers.removeSelected")); // still ticked
    }

    [Fact]
    public void A_chosen_file_is_previewed_and_only_the_new_entries_are_imported()
    {
        using var s = new Sheet(PlainFile);
        s.Preview("backup.import.choose");
        Assert.Contains("sk-…1234", s.Host.Text());
        s.Host.Click(Loc.T("backup.import.run", ("count", 1)));
        s.Sent(ImportCall);
        Assert.Equal([0], s.Tap.Json(ImportCall)["indexes"]!.AsArray().Select(i => (int)i!));
        s.Host.Advance(1000);
        Assert.False(s.Has("backup.detail")); // done: closed
    }

    [Fact]
    public void A_file_that_is_not_a_backup_is_refused_without_asking_the_server()
    {
        using var s = new Sheet("""{"hello":1}""");
        s.Press("backup.import.choose");
        Assert.True(s.Has("backup.import.badFile"));
        Assert.Empty(s.Tap.Calls);
    }

    [Fact]
    public void An_encrypted_file_waits_for_its_passphrase_before_it_is_previewed()
    {
        using var s = new Sheet(EncryptedFile);
        s.Press("backup.import.choose");
        Assert.True(s.Has("backup.import.encrypted"));
        Assert.Empty(s.Tap.Calls);
        s.Type("backup.passphrase", Phrase);
        s.Preview("backup.import.preview");
        Assert.Equal(Phrase, (string?)s.Tap.Json(PreviewCall)["passphrase"]);
    }

    [Fact]
    public void Export_saves_the_servers_file_under_a_dated_name()
    {
        using var s = new Sheet();
        s.Host.Choose(Loc.T("backup.export.secrets"), ProviderBackupLogic.ModeLabel(ProviderBackupLogic.Passphrase));
        s.Type("backup.passphrase", Phrase);
        s.Press("backup.export.run");
        s.Host.Until(() => s.Files.Saved is not null, what: "saved");
        Assert.Equal($$"""{"secrets":"passphrase","passphrase":"{{Phrase}}"}""", s.Tap.Body("POST /api/providers/backup/export"));
        Assert.StartsWith("astra-providers-", s.Files.SavedName);
        Assert.EndsWith(".json", s.Files.SavedName);
        Assert.Equal("astra-providers", (string?)JsonNode.Parse(s.Files.Saved!)!["format"]);
    }

    [Fact]
    public void Opening_the_sheet_loads_the_saved_webdav_settings()
    {
        using var s = new Sheet(dav: true);
        Assert.Equal("https://dav.example.com/dav", ((InputElement)s.Named("backup.webdav.url")).Value);
        Assert.Equal("me", ((InputElement)s.Named("backup.webdav.username")).Value);
        Assert.Equal("", ((InputElement)s.Named("backup.webdav.password")).Value);
        Assert.DoesNotContain(Loc.T("common.error"), s.Host.Text());
    }

    [Fact]
    public void Saving_sends_the_form_and_leaves_an_empty_password_out()
    {
        const string put = "PUT /api/backup/webdav";
        using var s = new Sheet();
        s.Type("backup.webdav.url", "https://dav.example.com/dav");
        s.Type("backup.webdav.username", "me");
        s.Press("backup.webdav.save");
        s.Sent(put);
        Assert.Equal("""{"url":"https://dav.example.com/dav","username":"me","folder":"astra"}""", s.Tap.Body(put));

        s.Host.Until(() => s.Has("backup.webdav.upload"), what: "configured");
        s.Type("backup.webdav.password", "s3cret");
        s.Press("backup.webdav.save");
        s.Host.Until(() => s.Tap.Count(put) == 2, what: put);
        Assert.Equal("s3cret", (string?)JsonNode.Parse(s.Tap.Calls[^1].Body)!["password"]);
    }

    [Fact]
    public void Testing_uploading_and_forgetting_call_the_servers_webdav_routes()
    {
        const string upload = "POST /api/backup/webdav/upload";
        using var s = new Sheet(dav: true);
        s.Press("backup.webdav.test");
        s.Sent("POST /api/backup/webdav/test");
        var policy = s.Host.Control(Loc.T("backup.export.secrets"), 1);
        s.Host.Reveal(policy);
        s.Host.Click(policy);
        s.Host.Advance(400);
        // The cloud copy never offers plaintext keys.
        var modes = s.Host.All(e => e.Role == Role.Option).Select(TestHost.TextOf).ToList();
        Assert.DoesNotContain(ProviderBackupLogic.ModeLabel(ProviderBackupLogic.Plaintext), modes);
        s.Host.Click(s.Host.All(e => e.Role == Role.Option && TestHost.TextOf(e) == ProviderBackupLogic.ModeLabel(ProviderBackupLogic.Passphrase))[0]);
        s.Host.Advance(400);
        s.Host.Type(s.Host.Control($"{Loc.T("backup.webdav.title")} {Loc.T("backup.passphrase")}"), Phrase);
        s.Press("backup.webdav.upload");
        s.Sent(upload);
        Assert.Equal($$"""{"secrets":"passphrase","passphrase":"{{Phrase}}"}""", s.Tap.Body(upload));

        s.Host.Advance(300);
        s.Press("backup.webdav.forget");
        s.Sent("DELETE /api/backup/webdav");
        s.Host.Until(() => !s.Has("backup.webdav.upload"), what: "forgotten");
    }

    [Fact]
    public void Restoring_from_the_cloud_previews_the_file_and_imports_nothing()
    {
        using var s = new Sheet(dav: true);
        s.Preview("backup.webdav.restore");
        Assert.NotNull(s.Host.Control(Loc.T("backup.import.run", ("count", 1))));
        Assert.Equal(0, s.Tap.Count(ImportCall));
    }

    [Fact]
    public void An_encrypted_cloud_backup_waits_for_its_passphrase()
    {
        using var s = new Sheet(dav: true, restored: EncryptedFile);
        s.Press("backup.webdav.restore");
        s.Host.Until(() => s.Has("backup.import.encrypted"), what: "passphrase");
        Assert.Equal(0, s.Tap.Count(PreviewCall));
    }

    [Fact]
    public void The_providers_page_opens_the_backup_sheet()
    {
        using var s = ProviderStage.OpenList();
        s.Host.Click(Loc.T("providers.backup"));
        s.Host.Settle("backup.title");
        Assert.True(s.Shows("backup.export.title"));
    }

    [Fact]
    public void Batch_mode_disables_and_deletes_selected_providers_in_one_request()
    {
        const string enabled = "POST /api/providers/batch/enabled", delete = "POST /api/providers/batch/delete";
        using var s = ProviderStage.OpenList();
        s.Tap.Answers[enabled] = s.Tap.Answers[delete] = """{"affected":2}""";
        s.Host.Click(Loc.T("providers.batch.toggle"));
        s.Host.Advance(300);
        void TickBoth()
        {
            foreach (var name in (string[])["OpenAI", "Anthropic"]) s.Host.Click(s.Host.All(e => e.Role == Role.CheckBox && e.AriaLabel == name)[0]);
        }
        TickBoth();
        s.Host.Click(Loc.T("providers.batch.disable"));
        s.Sent(enabled);
        Assert.Equal("""{"ids":["prov_openai","prov_anthropic"],"enabled":false}""", s.Tap.Body(enabled));
        Assert.Empty(s.List.SelectedIds);
        TickBoth();
        s.Host.Click(Loc.T("providers.batch.delete"));
        s.Sent(delete);
        Assert.Equal("""{"ids":["prov_openai","prov_anthropic"]}""", s.Tap.Body(delete));
        Assert.Empty(s.List.SelectedIds);
    }
}
