using AwAUI.Platform;

namespace Astra.Desktop.Platform;

/// <summary>
/// The Windows title-bar overlay of the Electron shell (<c>titleBarOverlay</c>: minimize, maximize / restore and close at the top right,
/// <see cref="ChromeSpec.Toolbar"/> tall, transparent, <c>symbolColor</c> by theme). Drawn in Windows 11's shape: 46 px buttons, 10 px glyphs, a light hover
/// tint and the red close. The buttons carry window regions, so Windows treats them as the caption buttons (Snap Layouts open on the maximize button).
/// Hidden in full screen, like Electron's overlay.
/// </summary>
public sealed partial class CaptionButtons : View
{
    /// <summary>The window they act on.</summary>
    public Window Target { get; set; } = null!;

    /// <summary>The theme in effect.</summary>
    public Theme.ThemeService Theme { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        void Changed(Window window) => Refresh();
        var (target, theme) = (Target, Theme);
        target.StateChanged += Changed;
        theme.AppearanceChanged += Refresh;
        OnDetach(() =>
        {
            target.StateChanged -= Changed;
            theme.AppearanceChanged -= Refresh;
        });
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (Target.WindowState == WindowState.FullScreen) return new Fragment();
        var maximized = Target.WindowState == WindowState.Maximized;
        const string plain = "text-[var(--caption-symbol)] hover:bg-[var(--caption-hover)] active:bg-[var(--caption-pressed)]";
        return new Div
        {
            Class = "absolute right-0 top-0 z-[40] flex flex-row",
            Style = $"--caption-symbol:{ChromeSpec.OverlaySymbolColor(Theme.IsDark)};"
                + (Theme.IsDark ? "--caption-hover:#ffffff1a;--caption-pressed:#ffffff0f" : "--caption-hover:#0000000f;--caption-pressed:#0000000a"),
            Children =
            [
                Button("minimize", "Minimize", "M0,5.5 H10", plain, () => Target.Minimize()),
                Button("maximize", maximized ? "Restore" : "Maximize",
                    maximized ? "M2.5,2.5 V0.5 H9.5 V7.5 H7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z" : "M0.5,0.5 H9.5 V9.5 H0.5 Z", plain, () => Target.ToggleMaximize()),
                Button("close", "Close", "M0.5,0.5 L9.5,9.5 M9.5,0.5 L0.5,9.5",
                    "text-[var(--caption-symbol)] hover:bg-[#c42b1c] hover:text-white active:bg-[#c42b1ce6] active:text-white", () => Target.Close()),
            ],
        };
    }

    private static Div Button(string region, string name, string path, string cls, Action click)
    {
        var button = new Div
        {
            Key = region,
            Role = Role.Button,
            AriaLabel = name,
            Class = Ui.Join("flex items-center justify-center", cls),
            Style = $"width:{KitStyle.Px(ChromeSpec.CaptionButtonWidth)};height:{KitStyle.Px(ChromeSpec.Toolbar)}",
            OnClick = _ => click(),
            // Windows 11's Segoe Fluent caption glyphs, as 1 px strokes on half-pixel positions so the lines stay crisp.
            Children = [new Icon(AwAUI.Svg.SvgDocument.Parse($"<svg viewBox=\"0 0 10 10\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1\"><path d=\"{path}\"/></svg>")) { Size = "10px" }],
        };
        button.Attributes["data-window-region"] = region;
        return button;
    }
}
