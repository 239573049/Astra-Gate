using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Views;

/// <summary>
/// The base of a page's view (web: a page component returning <c>&lt;Page title actions&gt;…&lt;/Page&gt;</c>): the page's body, and what the page puts in the
/// 52px toolbar. It rebuilds with the page's view model (<see cref="Page"/>) and whatever else it watches or reads (<see cref="View"/>).
/// </summary>
/// <typeparam name="T">The page's view model.</typeparam>
public abstract partial class PageView<T> : View where T : PageViewModel
{
    /// <summary>The page. A view shows one page for life (the shell keys it).</summary>
    public T Page { get; set; } = null!;

    /// <summary>The page's content under the toolbar.</summary>
    protected abstract Node? Body();

    /// <summary>Buttons at the right end of the toolbar.</summary>
    protected virtual Node? HeaderActions() => null;

    /// <summary>Something between the back button and the title.</summary>
    protected virtual Node? HeaderLeading() => null;

    /// <inheritdoc />
    protected override void Attached() => Watch(Page);

    /// <inheritdoc />
    protected sealed override Node Render() => new PageFrame { Page = Page, Actions = HeaderActions(), Leading = HeaderLeading(), Body = Body() };
}

/// <summary>The toolbar (sidebar toggle, back, title, actions) over the page's scrolling content, which fades out under it (web <c>layout/Page.tsx</c>).</summary>
public sealed partial class PageFrame : View
{
    /// <summary>The page shown.</summary>
    public PageViewModel? Page { get; set; }

    /// <summary>Right end of the toolbar.</summary>
    public Node? Actions { get; set; }

    /// <summary>Left of the title.</summary>
    public Node? Leading { get; set; }

    /// <summary>The content.</summary>
    public Node? Body { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (Page is not { } page) return new Fragment();
        var shell = Use<ShellViewModel>();
        var chrome = WindowChrome.Spec;
        var collapsed = shell.IsSidebarCollapsed;
        // On macOS the native traffic lights sit over the window's corner while the sidebar is hidden: the toolbar starts after them.
        var left = collapsed && WindowChrome.HasTrafficLights(HostWindow) ? 86 : 12;
        var right = 20 + (chrome.HasAppDragRegion ? chrome.CaptionOverlayWidth : 0);
        var toolbar = new Div
        {
            Class = "flex h-[52px] shrink-0 flex-row items-center",
            Style = $"padding-left:{KitStyle.Px(left)};padding-right:{KitStyle.Px(right)}",
            Children =
            [
                Ui.Tip(shell.CollapseToggleTooltip, Ui.Button(null, () => shell.IsSidebarCollapsed = !shell.IsSidebarCollapsed, ButtonVariant.Ghost, size: ControlSize.Medium, leading: Ui.Icon(LucideIconKind.PanelLeft, 16)), Side.Bottom),
                shell.CanGoBack
                    ? new Div { Class = "ml-2 shrink-0", Children = [Ui.Tip(Loc.T("common.back"), Ui.Button(null, shell.Navigator.GoBack, size: ControlSize.Medium, leading: Ui.Icon(LucideIconKind.ArrowLeft, 16)), Side.Bottom)] }
                    : null,
                Leading,
                new Div
                {
                    Class = "ml-2 flex min-w-0 flex-1 flex-col justify-center",
                    Children =
                    [
                        Ui.Text(page.Title, 15, weight: Weight.SemiBold, cls: "leading-[20px]"),
                        string.IsNullOrEmpty(page.Subtitle) ? null : Ui.Text(page.Subtitle, 11, Ink.Secondary, mono: page.SubtitleMono, cls: "leading-[16px]"),
                    ],
                },
                Actions is null ? null : new Div { Class = "ml-3 flex shrink-0 flex-row items-center gap-2", Children = [Actions] },
            ],
        };
        WindowChrome.MarkDragRegion(toolbar);
        var bodyLeft = collapsed ? 20 : 12;
        var body = page.HostScrolls
            ? new Div { Class = "scroll-edge min-h-0 flex-1 overflow-y-auto overflow-x-hidden", Children = [new Div { Class = "min-w-0", Style = $"padding:12px 20px 40px {KitStyle.Px(bodyLeft)}", Children = [Body] }] }
            : new Div { Class = "flex min-h-0 flex-1 flex-col", Style = $"padding:12px 20px 0 {KitStyle.Px(bodyLeft)}", Children = [Body] };
        return new Div { Class = "flex min-h-0 min-w-0 flex-1 flex-col", Children = [toolbar, body] };
    }

    /// <inheritdoc />
    protected override void Attached()
    {
        var shell = Use<ShellViewModel>();
        Watch(shell, nameof(ShellViewModel.IsSidebarCollapsed), nameof(ShellViewModel.CollapseToggleTooltip), nameof(ShellViewModel.CanGoBack));
        if (Page is { } page) Watch(page, nameof(PageViewModel.Title), nameof(PageViewModel.Subtitle));
    }
}

/// <summary>The empty page of a route whose real page is not registered: its title and the web path it stands for.</summary>
public sealed partial class PlaceholderPageView : PageView<PageViewModel>
{
    /// <inheritdoc />
    protected override Node Body() => Ui.Pad(Ui.Stack(4, Ui.Text(Page.Title, 18), Ui.Text((Page as PlaceholderPageViewModel)?.WebPath, 13, Ink.Muted)), 24, 8);
}
