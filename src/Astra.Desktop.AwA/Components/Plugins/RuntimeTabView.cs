using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;

namespace Astra.Desktop.Components.Plugins;

/// <summary>
/// The runtime tab (web <c>RuntimeTab</c>): two cards, Bun (where it is, its version, a download button) and the plugin host (running or not, what
/// each plugin provides or why it failed, the messages plugins showed lately), and a link to the community repository.
/// </summary>
internal sealed partial class RuntimeTabView : View
{
    private const string Repository = "https://github.com/astragate-community/astra-gate-plugins";

    /// <summary>The page model.</summary>
    public PluginsPageModel Model { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached() => Watch(Model, nameof(PluginsPageModel.BunPending));

    /// <inheritdoc />
    protected override Node Render() => new Div
    {
        Class = "flex min-w-0 flex-col items-start gap-4",
        Children =
        [
            new Div
            {
                Class = "grid w-full grid-cols-1 gap-4 lg:grid-cols-2",
                Children = [BunCard(Use(Model.Api.Plugins).Data?.Runtime), HostCard(Use(Model.Api.Host).Data)],
            },
            new Div
            {
                Class = "ml-1 flex cursor-pointer flex-row items-center gap-1 rounded-[4px] text-muted outline-none hover:text-accent focus-visible:ring-2 focus-visible:ring-focus-ring",
                Role = Role.Link,
                TabIndex = 0,
                OnClick = _ => Model.OpenExternal(Repository),
                OnKeyDown = e =>
                {
                    if (e.Key is not ("Enter" or " ")) return;
                    e.PreventDefault();
                    Model.OpenExternal(Repository);
                },
                Children = [Ui.Icon(LucideIconKind.ExternalLink, 12), Ui.Text("astragate-community/astra-gate-plugins", 12, Ink.Inherit)],
            },
        ],
    };

    private static Node Head(string title, Node? badge, string detail) => Ui.Stack(12, Ui.Split(Ui.Text(title, 14, weight: Weight.Medium), badge), Ui.Text(detail, 12, Ink.Secondary, wrap: true, cls: "leading-[19.5px]"));

    private Node BunCard(BunStatusDto? bun)
    {
        if (bun is null) return Ui.Card(Head("Bun", null, Loc.T("plugins.bunDetail")), 16);
        var ready = !string.IsNullOrEmpty(bun.Path);
        var busy = bun.Downloading || Model.BunPending;
        return Ui.Card(Ui.Stack(12,
            Head("Bun", Ui.Badge(Loc.T(ready ? "plugins.bunReady" : "plugins.bunMissing"), ready ? Tone.Green : Tone.Neutral), Loc.T("plugins.bunDetail")),
            Ui.Stack(4,
                ready ? Ui.KeyValue(Loc.T("plugins.bunPath"), bun.Path, mono: true) : null,
                string.IsNullOrEmpty(bun.Version) ? null : Ui.KeyValue(Loc.T("plugins.bunVersion"), bun.Version, mono: true),
                Ui.KeyValue(Loc.T("plugins.bunTarget"), bun.Target ?? Loc.T("plugins.bunNoBuild"), mono: true)),
            string.IsNullOrEmpty(bun.Error) ? null : Ui.Alert(AlertTone.Danger, Loc.T("plugins.bunFailed"), bun.Error),
            ready
                ? null
                : Ui.Row(0, Ui.Button(bun.Downloading ? Loc.T("plugins.bunDownloading") : Loc.T("plugins.bunDownload", ("version", bun.Version ?? "")), () => _ = Model.InstallBunAsync(),
                    ButtonVariant.Primary, loading: busy, enabled: !busy && !string.IsNullOrEmpty(bun.Target), size: ControlSize.Medium))), 16);
    }

    private static Node HostCard(PluginHostStatusDto? host)
    {
        if (host is null) return Ui.Card(Head(Loc.T("plugins.host"), null, Loc.T("plugins.hostDetail")), 16);
        return Ui.Card(Ui.Stack(12,
            Head(Loc.T("plugins.host"), Ui.Badge(Loc.T(host.Running ? "plugins.hostRunning" : "plugins.hostStopped"), host.Running ? Tone.Green : Tone.Neutral), Loc.T("plugins.hostDetail")),
            string.IsNullOrEmpty(host.StartError) ? null : Ui.Alert(AlertTone.Danger, Loc.T("plugins.hostStartFailed"), host.StartError),
            string.IsNullOrEmpty(host.GoneReason) ? null : Ui.Alert(AlertTone.Warning, Loc.T("plugins.hostGone"), host.GoneReason),
            host.Plugins.Count == 0
                ? null
                : Ui.Stack(4,
                [
                    .. host.Plugins.Select(p =>
                    {
                        var line = Ui.KeyValue(p.Spec,
                            !string.IsNullOrEmpty(p.Error) ? Loc.T("plugins.hostPluginError", ("error", p.Error)) : p.Provides.Count > 0 ? string.Join(", ", p.Provides) : PluginFormat.Dash, mono: true);
                        line.Key = p.Spec;
                        return line;
                    }),
                ]),
            host.Recent.Count == 0 ? null : Recent(host.Recent)), 16);
    }

    private static Node Recent(IReadOnlyList<PluginHostMessageDto> messages) => new Div
    {
        Class = "flex min-w-0 flex-col gap-1.5 border-t border-border-subtle pt-3",
        Children =
        [
            Ui.Text(Loc.T("plugins.hostRecent"), 12, Ink.Secondary, Weight.Medium),
            .. messages.Select((m, i) => new Div
            {
                Key = i,
                Class = "flex min-w-0 flex-row items-start gap-2",
                Children =
                [
                    new Div
                    {
                        Class = "shrink-0",
                        Children = [Ui.Badge(PluginFormat.DateTime(m.At, Loc.Language), m.Variant switch { "error" => Tone.Red, "warning" => Tone.Orange, "success" => Tone.Green, _ => Tone.Neutral })],
                    },
                    new Div
                    {
                        Class = "min-w-0 flex-1 pt-0.5 text-[12px] break-words",
                        Children = [string.IsNullOrEmpty(m.Title) ? null : new Span { Class = "font-medium", Children = [m.Title + " "] }, m.Message],
                    },
                ],
            }),
        ],
    };
}
