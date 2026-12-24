using Astra.Desktop.Components.Kit;
using AwAUI.Platform;
using CodeBlock = AwA.Arc.CodeBlock;
using Div = AwAUI.UI.Div;

namespace Astra.Desktop.UiTests;

/// <summary>The kit's controls driven with a pointer and a keyboard.</summary>
public class KitTests
{
    private static (TestHost Host, KitStage Stage) Open()
    {
        var host = new TestHost();
        var stage = new KitStage();
        host.Mount(stage);
        return (host, stage);
    }

    [Fact]
    public void A_text_box_reports_what_is_typed_and_keeps_it()
    {
        var (host, stage) = Open();
        using var _ = host;
        host.Type(host.Control("typed"), "hello");
        Assert.Equal("hello", stage.Typed);
        host.Click("toggle");
        Assert.False(stage.On);
        Assert.Equal("hello", stage.Typed);
    }

    [Fact]
    public void A_sheet_returns_its_result_and_closes()
    {
        var (host, stage) = Open();
        using var _ = host;
        host.Click("sheet");
        host.Advance(500);
        Assert.Contains("新建令牌", host.Text());
        host.Type(host.Control("sheet-name"), "ci");
        host.Click("创建");
        host.Advance(1000);
        Assert.Equal("ci", stage.Result);
        Assert.DoesNotContain("只用于显示", host.Text());
    }

    [Fact]
    public void Escape_dismisses_a_sheet_without_a_result()
    {
        var (host, stage) = Open();
        using var _ = host;
        host.Click("sheet");
        host.Advance(500);
        host.Key(PhysicalKey.Escape, "Escape");
        host.Advance(1000);
        Assert.Null(stage.Result);
        Assert.DoesNotContain("只用于显示", host.Text());
    }

    [Fact]
    public void A_confirmation_answers_yes()
    {
        var (host, stage) = Open();
        using var _ = host;
        host.Click("confirm");
        host.Advance(500);
        host.Click("删除", 1);
        host.Advance(1000);
        Assert.Equal(true, stage.Result);
    }

    [Fact]
    public void A_select_and_a_menu_pick()
    {
        var (host, stage) = Open();
        using var _ = host;
        host.Click("choice");
        host.Advance(300);
        host.Click(host.All(e => TestHost.TextOf(e) == "最少使用" && e.Role == AwAUI.UI.Role.Option)[0]);
        host.Advance(300);
        Assert.Equal("c", stage.Mode);
        host.Click("更多");
        host.Advance(300);
        host.Click(host.All(e => TestHost.TextOf(e) == "删除" && e.Role == AwAUI.UI.Role.MenuItem)[0]);
        host.Advance(300);
        Assert.Equal("deleted", stage.Result);
    }

    [Fact]
    public void Labels_cannot_be_selected_and_copyable_text_can()
    {
        using var host = new TestHost();
        host.Mount(new Div { Class = "flex flex-col gap-4", Children = [Ui.Text("a-label"), Ui.Selectable("req_123"), new Div { Class = "select-text", Children = [new CodeBlock { Code = "payload_1", Language = "text" }] }] });
        Assert.False(DoubleClick("a-label"));
        Assert.True(DoubleClick("req_123"));
        Assert.True(DoubleClick("payload_1"));

        bool DoubleClick(string text)
        {
            host.Root.Selection.Clear();
            var element = host.All(e => TestHost.TextOf(e) == text)[^1];
            host.Click(element);
            host.Click(element);
            return host.Root.Selection.HasSelection;
        }
    }
}
