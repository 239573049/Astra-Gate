using System.Text.Json.Nodes;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Components.Overview;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Overview;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.UI;
using QueryClient = Astra.Desktop.Core.Api.QueryClient;

namespace Astra.Desktop.UiTests;

/// <summary>The overview driven: its bill (both styles, copy, save), filters, tabs, heatmap bubble and toolbar layout.</summary>
public sealed class OverviewPageTests : IDisposable
{
    public void Dispose() => BillPrefs.Style = BillStyles.Receipt;

    private static (TestHost Host, ShellViewModel Shell, OverviewPage Page) Open(FixtureSet? fixtures = null, int width = 1440, int height = 900)
    {
        fixtures ??= Scenes.Fixtures();
        var host = new TestHost(width, height);
        var shell = OverviewAndTokens.BuildShell(fixtures.Handler(), fixtures.Now, () => host.Root);
        shell.Navigator.Navigate(AppRoute.Overview);
        host.Mount(new ShellView { Shell = shell });
        Settle(host, shell);
        return (host, shell, (OverviewPage)shell.Navigator.Current);
    }

    private static void Settle(TestHost host, ShellViewModel shell)
    {
        host.Await(OverviewAndTokens.Settled(shell));
        host.Advance(600);
    }

    /// <summary>Whether the bill on screen is drawn in the style whose root class is <paramref name="cls"/>.</summary>
    private static bool Shows(TestHost host, string cls) => host.All(e => e.GetAttribute("class")?.Split(' ').Contains(cls) == true).Count > 0;

    [Fact]
    public void The_header_opens_the_bill_again_and_again_and_through_a_language_change()
    {
        var (host, shell, page) = Open();
        using var _ = host;
        for (var i = 0; i < 3; i++)
        {
            host.Click(Loc.T("bill.generate"));
            Settle(host, shell);
            Assert.Contains(Loc.T("bill.description"), host.Text());
            Assert.True(Shows(host, "bill-rc"));
            host.Key(PhysicalKey.Escape, "Escape");
            host.Advance(1000);
            Assert.DoesNotContain(Loc.T("bill.description"), host.Text());
        }
        page.OpenBill(BillStyles.Manga);
        Settle(host, shell);
        Assert.True(Shows(host, "bill-mg"));
        Loc.Language = "en";
        host.Advance(200);
        Assert.Contains(Loc.T("bill.description"), host.Text());
        Assert.Empty(host.Diagnostics);
        OverviewAndTokens.TearDown(shell);
    }

    [Fact]
    public void Copy_and_save_hand_over_a_2x_picture_and_say_so()
    {
        using var host = new TestHost();
        var backend = new SoftwareRenderBackend();
        host.Root.SubtreeSnapshotProvider = (element, scale, clear, exclude) =>
        {
            var pipeline = (RenderPipeline)host.Root.Pipeline!;
            var list = pipeline.TryRecordSubtreeDisplayList(element, exclude, out Rect bounds);
            if (list is null) return null;
            var target = (BitmapRenderTarget)backend.CreateOffscreenTarget(PixelSize.FromSize(bounds.Size, scale ?? 1), scale ?? 1);
            target.Render(list, new RenderOptions(clear ?? Color.Transparent, visualSlots: pipeline.VisualSlots));
            return target.Bitmap;
        };
        var queries = new QueryClient(UiThread.Instance);
        var bill = new StatsQueries(Scenes.FixtureApi(Scenes.Fixtures().Handler()), queries, 0).DailyBill();
        var feedback = new Recorder();
        var target = new Target();
        host.Mount(new OverlayHost());
        _ = Overlays.Of(host.Root).ShowAsync(() => new DailyBillSheet { Bill = bill, Feedback = feedback, Target = target });
        host.Until(() => bill.HasData);
        host.Advance(600);

        host.Click(Loc.T("bill.copy"));
        host.Until(() => feedback.Successes.Count == 1);
        // The web's export: the 372 px receipt at pixel ratio 2.
        Assert.Equal(744, target.Width);

        host.Click(Loc.T(BillStyles.LabelKey(BillStyles.Manga)));
        host.Advance(300);
        Assert.Equal(BillStyles.Manga, BillPrefs.Style);
        host.Click(Loc.T("bill.save"));
        host.Until(() => feedback.Successes.Count == 2);
        // The 620 px page plus its 8 px hard shadow.
        Assert.Equal(1256, target.Width);
        Assert.Equal("astra-bill-2026-10-26-manga.png", target.SavedAs);
        Assert.Equal([Loc.T("bill.copied"), Loc.T("bill.saved")], feedback.Successes);

        // A cancelled save says nothing.
        target.Accept = false;
        host.Click(Loc.T("bill.save"));
        host.Advance(300);
        Assert.Equal(3, target.Calls);
        Assert.Equal(2, feedback.Successes.Count);
        Assert.Empty(feedback.Errors);
        queries.Dispose();
    }

    [Fact]
    public void Tabs_and_filters_swap_the_sections()
    {
        var (host, shell, page) = Open(height: 1800);
        using var _ = host;
        host.Click(host.All(e => e.Role == Role.Tab && TestHost.TextOf(e) == Loc.T("nav.models"))[0]);
        Settle(host, shell);
        Assert.Equal("models", page.Section);
        Assert.Contains(Loc.T("usage.hitRate"), host.Text());
        Assert.DoesNotContain(Loc.T("overview.viewAll"), host.Text());
        host.Click(Loc.T(StatsRange.LabelKey(StatsRange.Days7)));
        Settle(host, shell);
        Assert.Equal(StatsRange.Days7, page.Range);
        Assert.Contains("$38.90", host.Text());
        host.Click(ClientCatalog.Name("codex"));
        Settle(host, shell);
        Assert.Equal("codex", page.ClientKind);
        OverviewAndTokens.TearDown(shell);
    }

    [Fact]
    public void A_heatmap_cell_shows_its_day()
    {
        var (host, shell, _) = Open();
        using var __ = host;
        var before = host.Text();
        // The painted cells: the only 102 px high surface.
        host.Hover(host.All(e => Math.Abs(e.GetBoundingClientRect().Height - 102) < 0.6 && e.Children.Count == 0)[0]);
        host.Advance(200);
        Assert.NotEqual(before, host.Text());
        OverviewAndTokens.TearDown(shell);
    }

    /// <summary>Issue #22: the filters never overlap, also when the client list arrives after the toolbar was first laid out.</summary>
    [Fact]
    public void Clients_answering_late_do_not_push_the_filters_over_the_range_switch()
    {
        var fixtures = Scenes.Fixtures().Override("/api/clients", "[]");
        var (host, shell, _) = Open(fixtures, 1280);
        using var __ = host;
        fixtures.Override("/api/clients", EveryClientInstalled());
        shell.Context.Queries.Invalidate("clients");
        Settle(host, shell);
        Element Named(string name) => host.All(e => e.GetAttribute("aria-label") == name || e.AriaLabel == name)[0];
        var token = Named(Loc.T("overview.tokenFilter")).GetBoundingClientRect();
        var range = Named(Loc.T("overview.range")).GetBoundingClientRect();
        Assert.True(token.Right <= range.Left, $"the token filter ends at {token.Right}, the range switch starts at {range.Left}");
        Assert.True(Math.Abs(token.Top - range.Top) < 20, "the filters broke into two lines");
        OverviewAndTokens.TearDown(shell);
    }

    /// <summary>One copy of a fixture client per kind the filter knows, all of them detected.</summary>
    private static string EveryClientInstalled()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ui", "default", "clients.json");
        var sample = ((JsonArray)JsonNode.Parse(File.ReadAllText(path))!)[0]!;
        var list = new JsonArray();
        foreach (var kind in ClientCatalog.Order)
        {
            var client = sample.DeepClone().AsObject();
            client["kind"] = kind;
            client["detection"]!["installed"] = true;
            list.Add((JsonNode)client);
        }
        return list.ToJsonString();
    }

    private sealed class Target : IBillImageTarget
    {
        public bool Accept { get; set; } = true;
        public int Calls { get; private set; }
        public int Width { get; private set; }
        public string? SavedAs { get; private set; }

        public Task<bool> CopyAsync(Bitmap image) => Take(image);

        public Task<bool> SaveAsync(string suggestedName, Bitmap image)
        {
            SavedAs = suggestedName;
            return Take(image);
        }

        private Task<bool> Take(Bitmap image)
        {
            Calls++;
            Width = image.Width;
            return Task.FromResult(Accept);
        }
    }

    private sealed class Recorder : IFeedback
    {
        public List<string> Successes { get; } = [];
        public List<string> Errors { get; } = [];
        public void Success(string title, string? description = null) => Successes.Add(title);
        public void Error(string title, string? description = null) => Errors.Add(title);
        public void Info(string title, string? description = null) { }
        public Task<bool> ConfirmAsync(ConfirmRequest request, CancellationToken ct = default) => Task.FromResult(true);
    }
}
