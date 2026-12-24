using Astra.Desktop.Core.I18n;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;
using AwAUI.Svg;

namespace Astra.Desktop.Views;

/// <summary>
/// The shell's frameless navigation sidebar (web <c>Sidebar</c> in AppShell.tsx): 224 px wide, hidden completely when collapsed. The v2 plugins' pages are
/// a group of their own under the built-in entries.
/// </summary>
public sealed partial class Sidebar : View
{
    /// <summary>The shell.</summary>
    public ShellViewModel Shell { get; set; } = null!;

    /// <summary>The v2 plugins' pages; keys are "plugin:&lt;plugin&gt;/&lt;page&gt;".</summary>
    public IReadOnlyList<NavEntry> PluginEntries { get; set; } = [];

    /// <inheritdoc />
    protected override void Attached()
    {
        Watch(Shell, nameof(ShellViewModel.IsSidebarCollapsed));
        Shell.Navigator.Changed += Refresh;
        OnDetach(() => Shell.Navigator.Changed -= Refresh);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var selected = SelectedKey();
        var list = new Div { Class = "flex min-h-0 flex-1 flex-col overflow-y-auto px-3 pb-2" };
        var first = true;
        foreach (var group in NavTable.Groups)
        {
            if (group.TitleKey is { } title) list.Children.Add(GroupTitle(Loc.T(title), first));
            first = false;
            foreach (var entry in group.Items) list.Children.Add(Row(entry, entry.Key == selected));
        }
        if (PluginEntries.Count > 0)
        {
            list.Children.Add(GroupTitle(Loc.T("nav.group.pluginPages"), false));
            foreach (var entry in PluginEntries) list.Children.Add(Row(entry, entry.Key == selected));
        }
        var header = new Div
        {
            Class = "flex h-[52px] shrink-0 flex-row items-center gap-2.5 px-4",
            Children = WindowChrome.HasTrafficLights(HostWindow) ? [] : [new Image { Source = AppAssets.Logo, Width = 24, Height = 24, Class = "shrink-0" }, Ui.Text("Astra", 14, weight: Weight.SemiBold)],
        };
        WindowChrome.MarkDragRegion(header);
        return new Div
        {
            Class = Cx("shrink-0 overflow-hidden transition-[width,opacity] duration-200 ease-out", ("w-56 opacity-100", !Shell.IsSidebarCollapsed), ("pointer-events-none w-0 opacity-0", Shell.IsSidebarCollapsed)),
            Children = [new Div { Class = "flex h-full w-56 flex-col", Children = [header, list, new ServiceStatusCard { Shell = Shell }] }],
        };
    }

    // A detail page keeps its list selected.
    private string? SelectedKey()
    {
        var current = Shell.Navigator.Current;
        return current.Route == AppRoute.PluginPage && current.Param is { } param
            ? "plugin:" + string.Join('/', param.Split('/').Take(2))
            : NavTable.ForRoute(RouteInfo.Of(current.Route).NavRoute)?.Key;
    }

    private static Node GroupTitle(string text, bool first) => Ui.Text(text, 11, Ink.Muted, Weight.Medium, cls: first ? "mx-2.5 mt-1 mb-1 shrink-0" : "mx-2.5 mt-3 mb-1 shrink-0");

    private Node Row(NavEntry entry, bool selected)
    {
        var row = new Div
        {
            Key = entry.Key,
            Class = Ui.Join(
                "hairline mt-px flex h-8 shrink-0 cursor-pointer flex-row items-center rounded-control border-[0.5px] px-2.5 outline-none focus-visible:ring-2 focus-visible:ring-focus-ring",
                selected ? "border-nav-edge bg-nav-active shadow-nav" : "border-transparent hover:bg-foreground/[0.045]"),
            Role = Role.Link,
            TabIndex = 0,
            OnClick = _ => Shell.Navigator.Navigate(entry.Route, entry.Param),
            OnKeyDown = e =>
            {
                if (e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                Shell.Navigator.Navigate(entry.Route, entry.Param);
            },
            Children =
            [
                new Div { Class = "flex w-[18px] shrink-0 justify-center", Children = [Ui.Icon(entry.Icon, 15, selected ? Ink.Accent : Ink.Secondary)] },
                Ui.Text(entry.Label ?? Loc.T(entry.LabelKey), 13, selected ? Ink.Foreground : Ink.Secondary, selected ? Weight.Medium : Weight.Normal, cls: "ml-2.5"),
            ],
        };
        if (selected) row.Attributes["aria-current"] = "page";
        return row;
    }
}

/// <summary>
/// The sidebar's footer (web <c>ServiceStatus</c>): service status, the gateway address, the remote-access link while the tunnel is on, the community links
/// and "Start service".
/// </summary>
public sealed partial class ServiceStatusCard : View
{
    private const string GitHubUrl = "https://github.com/239573049/Astra-Gate";
    private const string DiscordUrl = "https://discord.gg/Qf6Jv4Rthe";

    // The 24x24 fill paths of the web's GithubIcon / DiscordIcon (web/src/components/layout/AppShell.tsx).
    private static readonly SvgDocument GitHubMark = Mark(
        "M12 .5C5.65.5.5 5.65.5 12c0 5.08 3.29 9.39 7.86 10.91.58.1.79-.25.79-.56v-2c-3.2.7-3.87-1.37-3.87-1.37-.52-1.33-1.28-1.69-1.28-1.69-1.04-.71.08-.7.08-.7 1.15.08 1.76 1.18 1.76 1.18 1.02 1.76 2.69 1.25 3.35.96.1-.74.4-1.25.73-1.54-2.55-.29-5.24-1.28-5.24-5.69 0-1.26.45-2.28 1.18-3.09-.12-.29-.51-1.46.11-3.05 0 0 .97-.31 3.17 1.18a11 11 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.62 1.59.23 2.76.11 3.05.74.81 1.18 1.83 1.18 3.09 0 4.42-2.69 5.39-5.25 5.68.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 23.5 12C23.5 5.65 18.35.5 12 .5Z");
    private static readonly SvgDocument DiscordMark = Mark(
        "M20.32 4.37A19.8 19.8 0 0 0 15.43 2.85a.07.07 0 0 0-.08.04c-.21.38-.44.87-.6 1.26a18.3 18.3 0 0 0-5.5 0 12.6 12.6 0 0 0-.62-1.26.08.08 0 0 0-.08-.04A19.74 19.74 0 0 0 3.67 4.37a.07.07 0 0 0-.03.03C.53 9.05-.32 13.58.1 18.06a.08.08 0 0 0 .03.06 19.9 19.9 0 0 0 5.99 3.03.08.08 0 0 0 .08-.03c.46-.63.87-1.3 1.23-2a.08.08 0 0 0-.04-.1 13.1 13.1 0 0 1-1.87-.9.08.08 0 0 1 0-.13c.13-.09.25-.19.37-.29a.07.07 0 0 1 .08-.01c3.93 1.8 8.18 1.8 12.06 0a.07.07 0 0 1 .08.01c.12.1.24.2.37.29a.08.08 0 0 1 0 .13c-.6.35-1.22.65-1.87.9a.08.08 0 0 0-.04.1c.36.7.77 1.37 1.23 2a.08.08 0 0 0 .08.03 19.84 19.84 0 0 0 6-3.03.08.08 0 0 0 .03-.05c.5-5.18-.84-9.67-3.55-13.66a.06.06 0 0 0-.03-.03ZM8.02 15.33c-1.18 0-2.16-1.09-2.16-2.42s.96-2.42 2.16-2.42c1.21 0 2.18 1.1 2.16 2.42 0 1.33-.96 2.42-2.16 2.42Zm7.97 0c-1.18 0-2.16-1.09-2.16-2.42s.95-2.42 2.16-2.42c1.21 0 2.18 1.1 2.16 2.42 0 1.33-.95 2.42-2.16 2.42Z");

    /// <summary>The shell.</summary>
    public ShellViewModel Shell { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        Watch(Shell.Connection);
        Watch(Shell.Status);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var connection = Shell.Connection;
        return new Div
        {
            Class = "hairline mx-3 mt-1 mb-3 flex shrink-0 flex-col gap-1.5 rounded-[12px] border-[0.5px] border-border bg-surface px-3 py-2 shadow-card",
            Children =
            [
                new Div
                {
                    Class = "flex flex-row items-center",
                    Children =
                    [
                        new Div
                        {
                            Class = "flex min-w-0 flex-1 flex-col gap-0.5",
                            Children =
                            [
                                Ui.Row(6, Ui.Dot(connection.IsConnected ? Tone.Green : connection.IsDown ? Tone.Red : Tone.Neutral), Ui.Text(connection.StatusText, 11, Ink.Secondary)),
                                connection.ShowAddress ? Ui.Selectable(connection.Address, 10.5, Ink.Muted, mono: true, wrap: false) : null,
                                Shell.Status.RemoteOn ? RemoteLink() : null,
                            ],
                        },
                        new Div { Class = "-my-1 -mr-1 flex shrink-0 flex-col", Children = [LinkButton(GitHubMark, "shell.github", GitHubUrl), LinkButton(DiscordMark, "shell.discord", DiscordUrl)] },
                    ],
                },
                connection.IsDown ? Ui.Button(connection.StartServiceText, () => Shell.StartServiceCommand.Execute(null), ButtonVariant.Primary, loading: connection.IsStarting, cls: "w-full") : null,
            ],
        };
    }

    private Node RemoteLink() => Ui.Pressable(
        Ui.Row(4, Ui.Icon(LucideIconKind.Globe, 12, Ink.Accent), Ui.Text(Loc.T("shell.remoteOn"), 11, Ink.Accent, cls: "hover:underline")),
        () => Shell.Navigator.Navigate(AppRoute.Settings, "remote"));

    private Node LinkButton(SvgDocument mark, string nameKey, string url)
        => Ui.Button(null, () => OpenUrl(url), ButtonVariant.Ghost, tip: Loc.T(nameKey), leading: new Icon(mark) { Size = "18px", Class = "text-muted" });

    private static SvgDocument Mark(string path) => SvgDocument.Parse($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"currentColor\"><path d=\"{path}\"/></svg>");
}
