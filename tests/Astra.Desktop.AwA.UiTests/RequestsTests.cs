using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Components.Requests;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Requests;
using Astra.Desktop.Shell;
using Astra.Desktop.Views;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

/// <summary>Passes requests on and remembers them ("GET /api/requests?…").</summary>
internal sealed class RecordingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _seen = new();

    public IReadOnlyList<string> Seen => [.. _seen];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _seen.Enqueue($"{request.Method} {request.RequestUri!.PathAndQuery}");
        return base.SendAsync(request, cancellationToken);
    }
}

/// <summary>Pointer input the host has no helper for: drags, wheels.</summary>
internal static class PointerScript
{
    private static TimeSpan _time = TimeSpan.FromHours(1);

    public static void Drag(this TestHost host, Point from, params ReadOnlySpan<Point> to)
    {
        Send(host, RawPointerEventType.Move, from, PointerButtons.None, PointerButtons.None);
        Send(host, RawPointerEventType.Down, from, PointerButtons.Left, PointerButtons.Left);
        host.Frame();
        foreach (var at in to)
        {
            Send(host, RawPointerEventType.Move, at, PointerButtons.None, PointerButtons.Left);
            host.Frame();
        }
        Send(host, RawPointerEventType.Up, to[^1], PointerButtons.Left, PointerButtons.None);
        host.Frame();
    }

    /// <summary>Scrolls <paramref name="element"/> into view and clicks it.</summary>
    public static void Reach(this TestHost host, Element element)
    {
        for (var box = element.GetScrollContainer(); box is not null; box = box.Element?.Parent?.GetScrollContainer()) _ = box.ScrollIntoView(element);
        host.Advance(600);
        host.Click(element);
    }

    private static void Send(TestHost host, RawPointerEventType type, Point at, PointerButtons changed, PointerButtons buttons)
    {
        _time += TimeSpan.FromMilliseconds(16);
        host.Root.Input.DispatchPointer(new RawPointerEvent(type, PointerType.Mouse, 1, at, changed, buttons, KeyModifiers.None, _time));
    }
}

/// <summary>The request list's table (<see cref="RequestTable"/>): sort, row reuse across updates, row height, activation, the sideways bar, virtualization.</summary>
public class RequestsTableTests
{
    private static RequestSummaryDto Row(string id, string startedAt, long tokens, string? model = "gpt-4.1-mini", string? effort = null, string status = "success")
        => new(id, DateTimeOffset.Parse(startedAt, CultureInfo.InvariantCulture), null, "prov_a", "OpenAI", "openai-chat", "openai-chat", true, model, model,
            model, model, true, status, 200, 120, 900, 50.0, tokens, 20, 10, 0, 0, 12_000_000, "reported", effort, null, null, "tok_a", "ci-bot", null, null, false, null);

    private static (TestHost Host, RequestsTableStage Stage) Open(IReadOnlyList<RequestRowViewModel> rows, int width = 1500)
    {
        var host = new TestHost(width, 600);
        var stage = new RequestsTableStage { Rows = rows };
        host.Mount(stage);
        host.Advance(100);
        return (host, stage);
    }

    private static List<Element> BodyRows(TestHost host) => host.All(e => e.Role == Role.Row && e.TabIndex == 0);

    private static List<string> Ids(TestHost host, RequestsTableStage stage) => [.. BodyRows(host).Select(r => stage.Rows.First(m => m.Model == r.AriaLabel).Id)];

    [Fact]
    public void Header_clicks_sort_ascending_then_descending_with_empty_values_last()
    {
        var (host, stage) = Open(
        [
            new(Row("a", "2026-10-26T11:00:00Z", 30, "m-a")), new(Row("b", "2026-10-26T11:01:00Z", 10, "")), new(Row("c", "2026-10-26T11:02:00Z", 20, "m-c")),
        ]);
        using var _ = host;
        Assert.Equal(["a", "b", "c"], Ids(host, stage));
        host.Click("输入/输出");
        Assert.Equal(["b", "c", "a"], Ids(host, stage));
        host.Click("输入/输出");
        Assert.Equal(["a", "c", "b"], Ids(host, stage));
        host.Click("模型");
        Assert.Equal(["a", "c", "b"], Ids(host, stage));
        host.Click("模型");
        Assert.Equal(["c", "a", "b"], Ids(host, stage)); // no model: empty, last in both directions
        Assert.Empty(host.Diagnostics);
    }

    [Fact]
    public void A_sorted_table_moves_a_row_whose_value_changed()
    {
        var a = new RequestRowViewModel(Row("a", "2026-10-26T11:00:00Z", 30, "m-a"));
        var (host, stage) = Open([a, new(Row("b", "2026-10-26T11:01:00Z", 40, "m-b"))]);
        using var _ = host;
        host.Click("输入/输出");
        Assert.Equal(["a", "b"], Ids(host, stage));
        a.Update(Row("a", "2026-10-26T11:00:00Z", 90, "m-a"));
        host.Frame();
        Assert.Equal(["b", "a"], Ids(host, stage));
        Assert.Contains("90 / 20", host.Text());
    }

    [Fact]
    public void A_refetch_keeps_the_rows_of_unchanged_requests()
    {
        var a = new RequestRowViewModel(Row("a", "2026-10-26T11:00:00Z", 30, "m-a"));
        var b = new RequestRowViewModel(Row("b", "2026-10-26T11:01:00Z", 10, "m-b"));
        var (host, stage) = Open([a, b]);
        using var _ = host;
        var before = BodyRows(host);
        stage.Show([new RequestRowViewModel(Row("n", "2026-10-26T11:05:00Z", 5, "m-n")), a, b]);
        host.Frame();
        var after = BodyRows(host);
        Assert.Equal(3, after.Count);
        Assert.Same(before[0], after[1]);
        Assert.Same(before[1], after[2]);
    }

    [Fact]
    public void Rows_are_at_least_52_px_and_grow_with_the_model_cell()
    {
        var (host, _) = Open([new(Row("a", "2026-10-26T11:00:00Z", 30, "m-a")), new(Row("b", "2026-10-26T11:01:00Z", 30, "m-b", effort: "medium"))]);
        using var h = host;
        Assert.All(BodyRows(host), r => Assert.InRange(r.GetBoundingClientRect().Height, 52, 60));
    }

    [Fact]
    public void Enter_on_a_row_opens_it_and_arrows_move_between_rows()
    {
        var (host, stage) = Open([new(Row("a", "2026-10-26T11:00:00Z", 30, "m-a")), new(Row("b", "2026-10-26T11:01:00Z", 10, "m-b")), new(Row("c", "2026-10-26T11:02:00Z", 10, "m-c"))]);
        using var _ = host;
        var body = BodyRows(host);
        body[0].Focus();
        host.Key(PhysicalKey.ArrowDown, "ArrowDown");
        Assert.True(body[1].IsFocused);
        host.Key(PhysicalKey.End, "End");
        Assert.True(body[2].IsFocused);
        host.Key(PhysicalKey.Home, "Home");
        Assert.True(body[0].IsFocused);
        host.Key(PhysicalKey.ArrowUp, "ArrowUp");
        Assert.True(body[0].IsFocused);
        host.Key(PhysicalKey.Enter, "Enter");
        Assert.Equal("a", stage.Opened);
        host.Click(body[1]);
        Assert.Equal("b", stage.Opened);
    }

    [Fact]
    public void A_waiting_request_counts_up_and_its_row_follows_its_updates()
    {
        var a = new RequestRowViewModel(Row("a", "2026-10-26T11:59:58Z", 0, "m-a", status: "pending") with { TtftMs = null });
        var (host, stage) = Open([a]);
        using var _ = host;
        Assert.Contains("2000 ms", host.Text());
        stage.Time.Now += TimeSpan.FromSeconds(1);
        host.Advance(300);
        Assert.Contains("3000 ms", host.Text());
        a.Update(Row("a", "2026-10-26T11:59:58Z", 77, "m-a") with { TtftMs = 640 });
        host.Frame();
        Assert.Contains("640 ms", host.Text());
        Assert.Contains("77 / 20", host.Text());
    }

    [Fact]
    public void The_columns_keep_the_web_widths_and_the_bar_at_the_bottom_of_the_page_scrolls_them()
    {
        // Issue #19: the bar sat under the last row (a page or more below the window), so the columns past the window's edge looked cut off.
        var (host, stage) = Open([.. Enumerable.Range(0, 30).Select(i => new RequestRowViewModel(Row($"r{i}", "2026-10-26T11:00:00Z", i, $"m-{i}")))], width: 900);
        using var _ = host;
        Assert.Equal(1444, BodyRows(host)[0].GetBoundingClientRect().Width, 1f);
        var bar = host.All(e => e.GetAttribute("data-slot") == "sideways-bar").Single();
        Assert.InRange(bar.GetBoundingClientRect().Bottom, 570, 600);

        // dragging its thumb moves the header and the rows together
        var left = BodyRows(host)[0].GetBoundingClientRect().Left;
        var at = new Point(bar.GetBoundingClientRect().Left + 60, bar.GetBoundingClientRect().Center.Y);
        host.Drag(at, new Point(at.X + 50, at.Y), new Point(at.X + 100, at.Y));
        var moved = left - BodyRows(host)[0].GetBoundingClientRect().Left;
        Assert.InRange(moved, 100, 250);
        var header = host.Control("时间").GetBoundingClientRect().Left;
        Assert.Equal(BodyRows(host)[0].GetBoundingClientRect().Left, header, 1f);

        // scrolled to the table's end, the bar is in its own place at the last row
        stage.Scroller.JumpTo(0, 100_000);
        host.Advance(100);
        var last = BodyRows(host)[^1].GetBoundingClientRect().Bottom;
        Assert.InRange(bar.GetBoundingClientRect().Bottom, last - 8, last + 2);
    }

    [Fact]
    public void A_long_list_draws_only_the_rows_near_the_window()
    {
        var (host, stage) = Open([.. Enumerable.Range(0, 2000).Select(i => new RequestRowViewModel(Row($"r{i}", "2026-10-26T11:00:00Z", i, $"m-{i}")))]);
        using var _ = host;
        Assert.Equal(2000, BodyRows(host).Count);
        Assert.InRange(BodyRows(host).Count(r => r.ChildCount > 0), 12, 60);
        stage.Scroller.JumpTo(0, 52 * 1000);
        host.Advance(200);
        var near = BodyRows(host).Where(r => r.GetBoundingClientRect() is { Bottom: > 0, Top: < 600 }).ToList();
        Assert.NotEmpty(near);
        Assert.All(near, r => Assert.True(r.ChildCount > 0));
        Assert.InRange(BodyRows(host).Count(r => r.ChildCount > 0), 12, 80);
    }
}

/// <summary>The table in a scrolling page.</summary>
public sealed partial class RequestsTableStage : View
{
    private IReadOnlyList<RequestRowViewModel>? _shown;
    private readonly RequestTableContext _context;

    public RequestsTableStage()
    {
        Time = new StageClock();
        _context = new RequestTableContext { Clock = Time, Provider = _ => null, TimeZone = TimeZoneInfo.Utc };
    }

    public IReadOnlyList<RequestRowViewModel> Rows { get; set; } = [];

    internal StageClock Time { get; }

    internal ScrollController Scroller { get; } = new();

    internal string? Opened { get; private set; }

    internal void Show(IReadOnlyList<RequestRowViewModel> rows)
    {
        _shown = rows;
        Refresh();
    }

    protected override Node Render() => new Div
    {
        Class = "h-full overflow-y-auto", Style = "height:600px", ScrollController = Scroller,
        Children = [new Div { Style = "padding-bottom:40px", Children = [new RequestTable { Rows = _shown ?? Rows, Context = _context, Opened = id => Opened = id }] }],
    };

    internal sealed class StageClock : IClock
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.Parse("2026-10-26T12:00:00Z", CultureInfo.InvariantCulture);
    }
}

/// <summary>The request log page driven as a user would: filters, paging, the detail sheet, its bodies and the way to the trace.</summary>
public class RequestsPageTests
{
    private static (TestHost Host, ShellViewModel Shell, RequestsPageViewModel Page, RecordingHandler Handler) Open(FixtureSet fixtures, string? param = null)
    {
        var host = new TestHost();
        var handler = new RecordingHandler(fixtures.Handler());
        var shell = Scenes.BuildRequestsShell(fixtures, null, handler);
        shell.Navigator.Navigate(AppRoute.Requests, param);
        var page = (RequestsPageViewModel)shell.Navigator.Current;
        page.TableContext.TimeZone = TimeZoneInfo.Utc;
        host.Mount(new ShellView { Shell = shell });
        host.Until(() => page.HasData && page.ClientsQuery.HasData && page.ProvidersQuery.HasData && page.Context!.Tokens.Tokens.HasData, what: "the first page");
        host.Advance(100);
        return (host, shell, page, handler);
    }

    private static void Close(TestHost host, ShellViewModel shell)
    {
        shell.Navigator.Current.Deactivate();
        shell.Context.Queries.Dispose();
        host.Dispose();
    }

    [Fact]
    public void Typing_a_keyword_asks_the_server_once_it_settles_and_clearing_shows_everything_again()
    {
        var (host, shell, page, handler) = Open(Scenes.Fixtures());
        host.Type(host.Control("搜索模型 ID（支持关键字）"), "gpt");
        Assert.Equal("gpt", page.Model);
        host.Until(() => handler.Seen.Any(r => r.StartsWith("GET /api/requests?", StringComparison.Ordinal) && r.Contains("model=gpt", StringComparison.Ordinal)), what: "the filtered list");
        host.Click("清空筛选");
        Assert.Equal("", page.Model);
        Assert.False(page.HasFilters);
        Assert.DoesNotContain("清空筛选", host.Text());
        Close(host, shell);
    }

    [Fact]
    public void Picking_a_status_filters_and_the_choice_shows_as_a_chip()
    {
        var (host, shell, page, handler) = Open(Scenes.Fixtures());
        host.Click("状态");
        host.Advance(300);
        host.Click("上游错误", host.All(e => e.IsFocusable && TestHost.TextOf(e) == "上游错误").Count - 1);
        Assert.Equal(["upstream_error"], page.Filters.Get(Core.Requests.RequestFilterId.Status));
        host.Until(() => handler.Seen.Any(r => r.Contains("status=upstream_error", StringComparison.Ordinal)), what: "the filtered list");
        Assert.Contains("清空筛选", host.Text());
        Close(host, shell);
    }

    [Fact]
    public void The_find_command_focuses_the_keyword_box()
    {
        var (host, shell, page, _) = Open(Scenes.Fixtures());
        Assert.True(page.OnMenuCommand(MenuCommands.Find));
        host.Frame();
        Assert.True(host.Control("搜索模型 ID（支持关键字）").IsFocused);
        Close(host, shell);
    }

    [Fact]
    public void The_pager_loads_another_page()
    {
        var (host, shell, page, handler) = Open(Scenes.WithList(Scenes.Fixtures(), list => list["total"] = 230));
        host.Reach(host.All(e => e.IsFocusable && TestHost.TextOf(e) == "3" && e.GetAttribute("data-slot") == "arc-pagination-page").Single());
        Assert.Equal(3, page.Page);
        host.Until(() => handler.Seen.Any(r => r.Contains("page=3", StringComparison.Ordinal)), what: "page 3");
        Close(host, shell);
    }

    [Fact]
    public void Refresh_asks_again()
    {
        var (host, shell, _, handler) = Open(Scenes.Fixtures());
        host.Until(() => handler.Seen.Count(r => r.StartsWith("GET /api/requests?", StringComparison.Ordinal)) >= 1);
        var before = handler.Seen.Count(r => r.StartsWith("GET /api/requests?", StringComparison.Ordinal));
        host.Until(() => host.All(e => e.IsFocusable && e.GetAttribute("aria-label") == "刷新").Count > 0);
        host.Click("刷新");
        host.Until(() => handler.Seen.Count(r => r.StartsWith("GET /api/requests?", StringComparison.Ordinal)) > before, what: "a refetch");
        Close(host, shell);
    }

    [Fact]
    public void A_row_opens_its_detail_whose_raw_sections_open_one_at_a_time_and_whose_trace_button_leaves_for_the_trace()
    {
        var fixtures = Scenes.Patch(Scenes.Fixtures(), "req_0050", n =>
        {
            Scenes.Billing(n);
            n["bodies"]!["sizes"]!["clientRequest"] = 3_500_000;
            n["bodies"]!["previewLimit"] = 1200;
        }).Override("/api/requests/req_0050/bodies/client-request", "THE WHOLE BODY");
        var (host, shell, page, handler) = Open(fixtures);
        page.Open("req_0050");
        host.Until(() => host.Text().Contains("耗时", StringComparison.Ordinal), what: "the detail");
        host.Advance(500);
        Assert.Contains("普通输入", host.Text());
        host.Reach(host.Control("原始 usage"));
        host.Advance(500);
        Assert.Contains("prompt_tokens", host.Text());
        Assert.Equal(0, page.Detail!.ExpandedRawIndex);
        host.Reach(host.Control("客户端请求体"));
        host.Advance(500);
        Assert.DoesNotContain("prompt_tokens", host.Text());
        host.Reach(host.Control("加载全部"));
        host.Until(() => host.Text().Contains("THE WHOLE BODY", StringComparison.Ordinal), what: "the whole body");
        Assert.DoesNotContain("加载全部", host.Text());
        host.Click("查看链路");
        host.Advance(600);
        Assert.Null(page.Detail);
        Assert.Equal(AppRoute.Traces, shell.Navigator.Current.Route);
        Assert.Contains("req_0050", shell.Navigator.Current.Param, StringComparison.Ordinal);
        Assert.Empty(host.Diagnostics);
        Close(host, shell);
    }

    [Fact]
    public void Closing_the_sheet_closes_the_pages_detail_and_leaving_the_page_closes_the_sheet()
    {
        var (host, shell, page, _) = Open(Scenes.Fixtures());
        page.Open("req_0049");
        host.Until(() => host.Text().Contains("耗时", StringComparison.Ordinal), what: "the detail");
        host.Advance(500);
        host.Key(PhysicalKey.Escape, "Escape");
        host.Advance(600);
        Assert.Null(page.Detail);
        Assert.DoesNotContain("耗时", host.Text());
        page.Open("req_0049");
        host.Until(() => host.Text().Contains("耗时", StringComparison.Ordinal), what: "the detail again");
        shell.Navigator.Navigate(AppRoute.Tools);
        host.Advance(1000);
        host.Until(() => !host.Text().Contains("耗时", StringComparison.Ordinal), what: "the sheet to go");
        Close(host, shell);
    }
}
