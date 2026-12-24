using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Plugins;

/// <summary>Monospace text in a bordered panel with a header (its language or title, a copy button) that scrolls after <c>lines</c> lines.</summary>
internal static class CodePanel
{
    private const double LineHeight = 20;

    /// <summary>The panel for <paramref name="code"/>; <paramref name="diff"/> colors added and removed lines.</summary>
    public static Node Create(string code, string? title, int lines, double? maxHeight = null, bool diff = false)
    {
        var height = maxHeight ?? lines * LineHeight + 24;
        return new Div
        {
            Class = "flex min-w-0 flex-col overflow-hidden rounded-panel border border-border bg-surface",
            Children =
            [
                new Div
                {
                    Class = "flex min-h-10 shrink-0 flex-row items-center gap-2 border-b border-border px-4 py-1",
                    Children = [Ui.Icon(LucideIconKind.FileCode, 14, Ink.Muted), Ui.Grow(Ui.Text(title, 11, Ink.Muted, mono: true)), Ui.CopyButton(code, Loc.T("common.copy"))],
                },
                new Div
                {
                    Class = "min-w-0 overflow-auto px-4 py-3",
                    Style = $"max-height:{KitStyle.Px(height)}",
                    Children = [diff ? Diff(code) : new SelectableTextBlock(code) { Class = "select-text whitespace-pre font-mono text-[12px] leading-5 text-foreground" }],
                },
            ],
        };
    }

    private static Node Diff(string code) => new Div
    {
        Class = "flex w-max min-w-full flex-col",
        Children =
        [
            .. code.Split('\n').Select((line, i) => new SelectableTextBlock(line.Length == 0 ? " " : line)
            {
                Key = i,
                Class = Ui.Join("select-text whitespace-pre font-mono text-[12px] leading-5", line switch
                {
                    ['+', '+', '+', ..] or ['-', '-', '-', ..] => "text-muted",
                    ['@', '@', ..] => "text-accent",
                    ['+', ..] => "bg-success-subtle text-success",
                    ['-', ..] => "bg-danger-subtle text-danger",
                    _ => "text-foreground",
                }),
            }),
        ],
    };
}
