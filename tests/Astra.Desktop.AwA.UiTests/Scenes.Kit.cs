using Astra.Desktop.Components.Kit;
using AwA.Arc;
using AwAUI.UI;

namespace Astra.Desktop.UiTests;

public static partial class Scenes
{
    static partial void AddKit(Dictionary<string, Func<Scene>> d)
    {
        d["kit__gallery"] = () => new Scene(new KitStage());
        d["kit__sheet-640"] = () => new Scene(new KitStage(), Prepare: h => h.Click("sheet"));
        d["kit__side-sheet"] = () => new Scene(new KitStage(), Prepare: h => h.Click("side"));
        d["kit__confirm"] = () => new Scene(new KitStage(), Prepare: h => h.Click("confirm"));
        d["kit__error-toast"] = () => new Scene(new KitStage(), Prepare: h => h.Click("toast"));
        d["kit__menu"] = () => new Scene(new KitStage(), Prepare: h => h.Click("更多"));
        d["kit__select"] = () => new Scene(new KitStage(), Prepare: h => h.Click("choice"));
    }
}

/// <summary>One of everything in the kit, and buttons that open what floats.</summary>
internal sealed partial class KitStage : View
{
    public string Typed { get; private set; } = "sk-1234";

    public bool On { get; private set; } = true;

    public string Mode { get; private set; } = "b";

    public object? Result { get; private set; }

    protected override Node Render() => new Div
    {
        Class = "h-full w-full overflow-y-auto bg-background p-6 text-[13px] leading-[1.45] text-foreground",
        Children =
        [
            Ui.Stack(16,
                Ui.Wrap(8, 8,
                    Ui.Button("主要", null, ButtonVariant.Primary, LucideIconKind.Plus), Ui.Button("次要", null), Ui.Button("幽灵", null, ButtonVariant.Ghost), Ui.Button("删除", null, ButtonVariant.Danger, LucideIconKind.Trash2),
                    Ui.Button("禁用", null, enabled: false), Ui.Button("加载", null, loading: true), Ui.IconButton(LucideIconKind.Settings, "设置", null), Ui.CopyButton("text", "复制"),
                    Ui.Button("sheet", async () => Result = await Overlays.ShowAsync(() => new KitSheet())),
                    Ui.Button("side", () => _ = Overlays.ShowAsync(() => new KitSheet { Side = true })),
                    Ui.Button("confirm", async () => Result = await Overlays.ConfirmAsync("删除令牌？", "删除后使用它的客户端会立即失效。", "删除", destructive: true)),
                    Ui.Button("toast", () => { Overlays.Error("保存失败", "上游返回 401：密钥无效"); Overlays.Toast(ToastTone.Success, "已保存"); }),
                    Ui.MoreMenu([new("编辑", LucideIconKind.Pencil, () => { }), new("复制", LucideIconKind.Copy, () => { }, Enabled: false), new("删除", LucideIconKind.Trash2, () => Result = "deleted", Destructive: true, SeparatorBefore: true)])),
                Ui.Wrap(8, 8, Ui.Badge("中性"), Ui.Badge("强调", Tone.Accent), Ui.Badge("成功", Tone.Green), Ui.Badge("警告", Tone.Orange), Ui.Badge("错误", Tone.Red, dot: true), Ui.Dot(Tone.Green), Ui.Dot(Tone.Orange, pulse: true)),
                Ui.Wrap(8, 8,
                    Ui.TextBox(Typed, v => { Typed = v; Refresh(); }, 220, name: "typed"), Ui.Secret("secret", _ => { }, 200, "secret"), Ui.Search("", _ => { }), Ui.Number(12.5m, _ => { }, 120, "number", unit: "USD"),
                    Ui.Choice([("a", "主备"), ("b", "轮询"), ("c", "最少使用")], Mode, v => { Mode = v; Refresh(); }, 160, "choice"),
                    Ui.Segmented([("d", "今天"), ("w", "7 天"), ("m", "30 天")], "w", _ => { }), Ui.Toggle(On, v => { On = v; Refresh(); }, "toggle"), Ui.Check(true, _ => { }, "勾选")),
                Ui.Chips([("x", "Claude"), ("y", "Codex"), ("z", "Gemini")], ["x"], _ => { }),
                Ui.Area("多行\n文本", _ => { }, 3),
                Ui.Row(8, BrandIcon.Provider("OpenAI", "openai"), BrandIcon.Provider("Anthropic", "anthropic"), BrandIcon.Provider("DeepSeek CN", "deepseek"), BrandIcon.Provider("My Relay", null), BrandIcon.Provider("Gemini", "gemini"),
                    BrandIcon.Provider("WorkBuddy", "workbuddy"), BrandIcon.Client("claude-code"), BrandIcon.Client("codex"), BrandIcon.Client("gemini-cli"), BrandIcon.Client("zed"), BrandIcon.Client("plugin-foo"),
                    BrandIcon.Client("claude-code", glyph: true), BrandIcon.Client("vscode-copilot", glyph: true), BrandIcon.Model("claude-opus-5"), BrandIcon.Model("gpt-5"), BrandIcon.Model("mistral-large"), BrandIcon.Model("x"), BrandIcon.Protocol("anthropic"), BrandIcon.Protocol("gemini")),
                RowBuilder.Group("分组标题", "分组下面的说明文字。", RowBuilder.Row("名称", "说明", Ui.Button("操作", null)), RowBuilder.Hinted("带提示", "提示", Ui.Toggle(false, _ => { })), RowBuilder.NoteLine("一条备注")),
                Ui.Alert(AlertTone.Warning, "有 2 个客户端的配置已过期", "点击更新以重新写入。"), Ui.Alert(AlertTone.Danger, "服务未运行", content: Ui.Row(0, Ui.Button("启动服务", null, ButtonVariant.Primary))),
                Ui.Card(Ui.Pad(Ui.Field("字段", Ui.TextBox("", _ => { }, placeholder: "占位"), "字段说明", "必填"))),
                Ui.Card(Ui.Empty("还没有令牌", "创建一个令牌让客户端访问网关。", LucideIconKind.KeyRound, Ui.Button("新建令牌", null, ButtonVariant.Primary))),
                Ui.CodeBox("curl http://127.0.0.1:17321/v1/models"), Ui.Loading(3)),
            new OverlayHost(),
        ],
    };
}

internal sealed partial class KitSheet : View
{
    private string _name = "";

    public bool Side { get; set; }

    protected override Node Render() => new Sheet
    {
        Title = "新建令牌", Description = "令牌供客户端访问网关。", Width = 640, Side = Side,
        Body = Ui.Stack(0, Ui.Field("名称", Ui.TextBox(_name, v => { _name = v; Refresh(); }, name: "sheet-name"), "只用于显示"), Ui.Field("备注", Ui.Area("", _ => { }))),
        Footer = [Ui.CancelButton(), Ui.Button("创建", () => CloseSheet(_name), ButtonVariant.Primary, enabled: _name.Length > 0)],
    };
}
