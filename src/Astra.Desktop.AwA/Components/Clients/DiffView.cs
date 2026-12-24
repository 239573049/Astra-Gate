using Astra.Desktop.Core.Clients;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// A unified diff (web <c>DiffView</c>, ClientsPage.tsx) in a bordered, muted, monospace 11 px box that scrolls past <see cref="MaxHeight"/>: "+" lines green on a
/// green tint, "-" lines red on a red one, "@@" lines muted, every line wrapping, no line-number gutter. The whole text can be selected and copied.
/// </summary>
public sealed partial class DiffView : View
{
    /// <summary>The diff's text.</summary>
    public string? Diff { get; set; }

    /// <summary>The height in px past which it scrolls.</summary>
    public double MaxHeight { get; set; } = 300;

    /// <inheritdoc />
    protected override Node Render()
    {
        var lines = new Div { Class = "flex min-w-0 flex-col py-2" };
        foreach (var line in DiffLines.Parse(Diff))
            lines.Children.Add(new SelectableTextBlock(line.Text.Length == 0 ? " " : line.Text)
            {
                Class = Ui.Join("select-text", "min-w-0 whitespace-pre-wrap break-all px-3 font-mono text-[11px] leading-[18px]", line.Kind switch
                {
                    DiffLineKind.Added => "bg-success/12 text-success",
                    DiffLineKind.Removed => "bg-danger/10 text-danger",
                    DiffLineKind.Hunk => "text-muted",
                    _ => "text-foreground",
                }),
            });
        return new Div
        {
            Class = "min-w-0 overflow-y-auto overflow-x-hidden rounded-control border border-border bg-surface-muted",
            Style = $"max-height:{KitStyle.Px(MaxHeight)}",
            Children = [lines],
        };
    }
}
