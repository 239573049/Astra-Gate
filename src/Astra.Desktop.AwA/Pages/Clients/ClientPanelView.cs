using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core.Clients;
using Astra.Desktop.Components.Clients;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.PluginUi;
using AwAUI.UI;

namespace Astra.Desktop.Pages.Clients;

/// <summary>
/// The selected client's panel in the desktop's compact layout. A card in three parts:
/// <list type="bullet">
/// <item>a fixed header — mark, name, status, "detected v · config path [open folder] · written at", install / enable / disable; then one-line bars for the
/// role-map hint, repairs and warnings (the drift bar offers the enable preview, which shows the diff and rewrites); then the tabs <see cref="ClientTab"/>;</item>
/// <item>the selected tab in its own scroll area, rows dense (<see cref="Density"/>), static explanations as ⓘ hints;</item>
/// <item>a fixed bar while an enabled client has choices not yet written to its config (<see cref="ClientDraft.PendingCount"/>), with discard and one apply
/// (the enable preview) — instead of an apply button per group.</item>
/// </list>
/// It reads of each query only what it shows, so the polls of a running install rebuild nothing here (issue #16).
/// </summary>
public sealed partial class ClientPanelView : View
{
    private readonly Ref<Element> _scroll = new();
    private readonly Ref<Element> _roleMap = new();
    private readonly Ref<Element> _direct = new();
    private readonly Ref<Element> _shadow = new();
    private Ref<Element>? _reveal;
    private string? _shown;
    private bool _disabling;
    private bool _repairing;

    /// <summary>The page whose selected client is shown.</summary>
    public ClientsPageViewModel Page { get; set; } = null!;

    /// <summary>How often a panel was drawn (the polling test counts them).</summary>
    internal static int Drawn { get; private set; }

    private static Translate T => (key, args) => Loc.T(key, args);

    /// <inheritdoc />
    protected override void Attached() => Watch(Page, nameof(ClientsPageViewModel.SelectedKind), nameof(ClientsPageViewModel.Tab));

    /// <inheritdoc />
    protected override Node Render()
    {
        Drawn++;
        Use(Page.Clients);
        if (Page.Selected is not { } client) return new Fragment();
        var draft = Page.DraftOf(client);
        var providers = Use(Page.Providers);
        var soon = client.Availability == "coming_soon";
        var name = ClientCatalog.Name(client.Kind, client.Name);
        var enabledProviders = (providers.Data ?? []).Where(p => p.Enabled).ToList();
        var viaProvider = draft.IsDirectProviderMode;
        var target = enabledProviders.FirstOrDefault(p => p.Id == draft.DirectProviderId);
        var eligible = target is not null && ClientsLogic.CheckDirectSupport(client, target) is DirectResolution.Supported;
        var models = viaProvider
            ? string.IsNullOrEmpty(draft.DirectProviderId) ? null : Use(Page.Api.Models(client.Kind, mode: ClientConnectionModes.Direct, providerId: draft.DirectProviderId))
            : client.ProviderId is null ? null : Use(Page.Api.Models(client.Kind));
        // Only the mode matters here: the direct panel reads the rest itself.
        var isDirect = draft.IsClaudeCode && Use(Page.Api.ClaudeDirect(), d => d?.Mode).Data?.Mode == "direct";
        // Claude Desktop without a role map: the role rows show a suggestion from the providers' models.
        draft.SuggestRoles(models?.Data);
        SyncOrder(client);

        List<(ClientTab Tab, string Label, int? Count)> tabs =
            [(ClientTab.Routing, Loc.T("clients.tab.routing"), isDirect || viaProvider ? null : ClientsLogic.Split(_order, providers.Data ?? []).Bound.Count)];
        if (!soon && !isDirect) tabs.Add((ClientTab.Models, Loc.T("clients.tab.models"), null));
        if (!soon && ((!isDirect && draft.VisibleDescriptors.Count > 0) || draft.ProtocolModels.Count > 0)) tabs.Add((ClientTab.Options, Loc.T("clients.tab.options"), null));
        if (!soon && (client.Install is not null || !isDirect)) tabs.Add((ClientTab.Maintenance, Loc.T("clients.tab.maintenance"), null));
        var tab = tabs.Any(t => t.Tab == Page.Tab) ? Page.Tab : ClientTab.Routing;

        IEnumerable<Node?> body = tab switch
        {
            ClientTab.Routing => Routing(client, draft, providers, enabledProviders, target, soon, isDirect),
            ClientTab.Models => Models(client, draft, models),
            ClientTab.Options => Options(client, draft, isDirect),
            ClientTab.Maintenance => Maintenance(client, isDirect),
            _ => throw new InvalidOperationException(),
        };
        var place = client.Kind + "/" + tab;
        var kind = client.Kind;
        Place(place);
        return Provide(new Density(true), new Div
        {
            Class = Ui.CardClass + " flex min-h-0 flex-1 flex-col",
            Children =
            [
                new Div { Class = "flex shrink-0 flex-col", Children = [Header(client, draft, name, soon, isDirect, eligible), .. Bars(client, draft, name, soon, isDirect), Tabs(tabs, tab)] },
                new Div
                {
                    Ref = _scroll,
                    Class = "min-h-0 flex-1 overflow-y-auto overflow-x-hidden",
                    Children =
                    [
                        // Capped, not content-wide: the rows fill the panel (issue #31) but stay readable in a very wide window.
                        new Div { Key = place, Class = "mx-auto flex max-w-[1040px] min-w-0 flex-col px-4 pb-5 pt-3.5", Children = [.. body] },
                        // Outside the tab, so what a plugin opened there stays when another tab is picked.
                        new Div
                        {
                            Key = "plugins/" + kind, Class = "mx-auto flex max-w-[1040px] min-w-0 flex-col gap-2 px-4 pb-5",
                            Children = [PluginShell.Menu("client.row", () => new JsonObject { ["clientKind"] = kind }), PluginShell.Slot("client.detail.sections", new JsonObject { ["clientKind"] = kind })],
                        },
                    ],
                },
                Pending(client, draft, soon, isDirect, eligible),
            ],
        });
    }

    // Another client or tab starts at its top; a revealed part is then scrolled to, once it is laid out.
    private void Place(string place)
    {
        var moved = _shown != place;
        var reveal = _reveal;
        (_shown, _reveal) = (place, null);
        if (!moved && reveal is null) return;
        Root?.RequestAfterLayout(() =>
        {
            if (_scroll.Current?.ScrollController is not { } scroll) return;
            if (moved) scroll.JumpTo(0, 0);
            if (reveal?.Current is { } element) _ = scroll.ScrollIntoView(element);
        });
    }

    private void Reveal(ClientTab tab, Ref<Element> part)
    {
        _reveal = part;
        Page.Tab = tab;
        Refresh();
    }

    private async Task<bool> CopyAsync(string text) => await Platform.Clipboard.SetTextAsync(text);

    // ---------- header ----------

    private Div Header(ClientInfoDto client, ClientDraft draft, string name, bool soon, bool isDirect, bool eligible) => new()
    {
        Class = "flex min-w-0 flex-row items-center gap-2.5 pl-4 pr-3.5 pt-3",
        Children =
        [
            BrandIcon.Client(client.Kind, 32, fallbackName: client.Name),
            new Div
            {
                Class = "flex min-w-0 flex-1 flex-col",
                Children =
                [
                    Ui.Row(6, Ui.Text(name, 14, weight: Weight.SemiBold), isDirect ? Ui.Badge(Loc.T("clients.claudeDirect.direct")) : Status(client),
                        !isDirect && client.Enabled && draft.SavedConnectionMode == ClientConnectionModes.Direct ? Ui.Badge(Loc.T("clients.direct.badge"), Tone.Accent) : null),
                    new Div { Class = "mt-0.5 flex min-w-0 flex-row flex-wrap items-center gap-x-[5px] gap-y-0.5", Children = [.. Meta(client, soon, isDirect)] },
                ],
            },
            new Div { Class = "flex shrink-0 flex-row items-center gap-1.5", Children = [soon ? null : InstallAction(client), MainAction(client, draft, soon, isDirect, eligible)] },
        ],
    };

    private IEnumerable<Node> Meta(ClientInfoDto client, bool soon, bool isDirect)
    {
        static Node Muted(string text) => Ui.Text(text, 11.5, Ink.Muted);
        if (soon)
        {
            yield return Muted(client.AvailabilityReason ?? Loc.T("clients.comingSoonDetail"));
            yield break;
        }
        yield return Muted(ClientsLogic.GroupOf(client) == ClientGroup.Installed
            ? Loc.T("clients.detected", ("version", ClientsLogic.VersionOf(client) ?? "")).TrimEnd()
            : Loc.T("clients.notDetected"));
        if (isDirect) yield break;
        if (client.Detection.ConfigPaths.FirstOrDefault() is { Length: > 0 } path)
        {
            yield return Muted("·");
            yield return Ui.Tip(path, Ui.Text(Tail(path), 11, Ink.Muted, mono: true));
            // Copying is the fallback when the folder is gone.
            yield return Ui.IconButton(LucideIconKind.FolderOpen, Loc.T("clients.openConfigDir"), () => _ = Page.OpenConfigDirAsync(path, CopyAsync), cls: "!h-5 !min-h-5 w-5 text-secondary");
        }
        if (client.AppliedAt is { } applied)
        {
            yield return Muted("·");
            yield return Muted(Loc.T("clients.appliedAt", ("time", StatsFormat.DateTime(applied, Page.Zone, Loc.Language))));
        }
    }

    // The end of a long path tells the files apart, so the start is what goes.
    private static string Tail(string path) => path.Length <= 51 ? path : "…" + path[^50..];

    private Node MainAction(ClientInfoDto client, ClientDraft draft, bool soon, bool isDirect, bool eligible)
    {
        if (isDirect) return Ui.Button(Loc.T("clients.claudeDirect.configure"), () => Reveal(ClientTab.Routing, _direct), ButtonVariant.Primary, size: ControlSize.Medium);
        if (client.Enabled)
            return Ui.Button(Loc.T("clients.disableRestore"), async () =>
            {
                _disabling = true;
                Refresh();
                try { await Page.DisableAsync(client); }
                finally
                {
                    _disabling = false;
                    Refresh();
                }
            }, loading: _disabling, size: ControlSize.Medium);
        var tip = draft.IsDirectProviderMode && !eligible ? "clients.direct.pickEligibleFirst"
            : client.ProviderId is null && !draft.IsDirectProviderMode ? "clients.pickProviderFirst"
            : draft.IsDesktopClient && !draft.HasRole ? "clients.roleMapRequired"
            : null;
        return Ui.Button(Loc.T("clients.enable"), () => Page.BeginEnable(client), ButtonVariant.Primary, enabled: !soon && tip is null, tip: tip is null ? null : Loc.T(tip), size: ControlSize.Medium);
    }

    private static Node Status(ClientInfoDto client) => ClientsLogic.StatusOf(client) switch
    {
        ClientStatusBadge.ComingSoon => Ui.Badge(Loc.T("clients.comingSoon")),
        ClientStatusBadge.Drifted => Ui.Badge(Loc.T("clients.drifted"), Tone.Orange),
        ClientStatusBadge.Enabled => Ui.Badge(Loc.T("clients.enabled"), Tone.Green),
        _ => Ui.Badge(Loc.T("clients.disabled")),
    };

    // The install button (web InstallActions): what can be done now, with the administrator mark when it needs one.
    private Node? InstallAction(ClientInfoDto client)
    {
        if (client.Install is not { } install) return null;
        Node Admin(string text, LucideIconKind icon, InstallSheetMode mode)
        {
            var button = new ArcButton
            {
                Variant = ButtonVariant.Secondary,
                Size = ControlSize.Medium,
                OnClick = _ => Page.BeginInstall(client, mode),
                Children =
                [
                    Ui.Icon(icon), text,
                    install.NeedsAdmin ? Ui.Row(4, Ui.Icon(LucideIconKind.ShieldAlert, 12, Ink.Warning), Ui.Text(Loc.T("clients.admin.badge"), 11, Ink.Warning)) : null,
                ],
            };
            return Ui.Tip(InstallLogic.AdminTipKey(install) is { } tip ? Loc.T(tip) : null, button);
        }
        return InstallLogic.ButtonFor(install) switch
        {
            InstallButton.Running => Ui.Button(Loc.T("clients.installRunning"), () => Page.BeginInstall(client, InstallSheetMode.Log), leading: Ui.Spinner(), size: ControlSize.Medium),
            InstallButton.Update => Admin(Loc.T("clients.updateTo", ("version", install.LatestVersion)), LucideIconKind.CircleArrowUp, InstallSheetMode.Update),
            InstallButton.Shadowed => Ui.Button(Loc.T("clients.shadowedBadge"), () => Reveal(ClientTab.Maintenance, _shadow), icon: LucideIconKind.ShieldAlert, size: ControlSize.Medium),
            InstallButton.Install => Admin(Loc.T("clients.install"), LucideIconKind.Download, InstallSheetMode.Install),
            InstallButton.Download => Ui.Button(Loc.T("clients.download"), () => OpenUrl(install.HomepageUrl), icon: LucideIconKind.ExternalLink, size: ControlSize.Medium),
            _ => null,
        };
    }

    // ---------- bars under the header ----------

    private IEnumerable<Node> Bars(ClientInfoDto client, ClientDraft draft, string name, bool soon, bool isDirect)
    {
        if (!soon && !client.Enabled && draft.IsDesktopClient && client.ProviderId is not null && !draft.HasRole)
            yield return Bar("role-map", false, Loc.T("clients.roleMapHint"), Ui.Button(Loc.T("clients.roleMapGoto"), () => Reveal(ClientTab.Models, _roleMap)));
        if (client.Repairs is { Count: > 0 } repairs) yield return Repairs(client, name, repairs);
        if (isDirect) yield break;
        var warnings = client.Warnings.Select(w => ClientsLogic.WarningText(w, T)).ToList();
        var drift = Loc.T("clients.warning.drifted");
        if (client.Status == "drifted" && !warnings.Contains(drift)) warnings.Insert(0, drift);
        for (var i = 0; i < warnings.Count; i++)
            // The enable preview shows what changed and writes the config again; "disable & restore" stays in the header.
            yield return Bar("warning-" + i, true, warnings[i],
                warnings[i] == drift && client.Enabled && client.ProviderId is not null ? Ui.Button(Loc.T("clients.drift.review"), () => Page.BeginEnable(client)) : null);
    }

    /// <summary>A one-line tinted bar (the compact layout's alert): a glyph, the text, an optional action.</summary>
    private static Div Bar(string key, bool warning, string text, Node? action) => new()
    {
        Key = key,
        Class = Ui.Join("ml-4 mr-3.5 mt-2 flex min-h-8 flex-row items-center gap-2 rounded-control py-[3px] pl-2.5 pr-1.5", warning ? "bg-warning/12" : "bg-accent/12"),
        Children = [Ui.Icon(warning ? LucideIconKind.TriangleAlert : LucideIconKind.Info, 14, warning ? Ink.Warning : Ink.Accent), Ui.Grow(Ui.Text(text, 12, wrap: true)), action],
    };

    private Div Repairs(ClientInfoDto client, string name, IReadOnlyList<ConfigRepairDto> repairs) => new()
    {
        Key = "repairs",
        Class = "ml-4 mr-3.5 mt-2",
        Children =
        [
            Ui.Alert(AlertTone.Danger, Loc.T("clients.repair.title", ("name", name)), content: Ui.Stack(2,
            [
                .. repairs.Select((r, i) => new Div
                {
                    Key = i.ToString(CultureInfo.InvariantCulture), Class = "min-w-0 break-words text-[12px] text-secondary",
                    Children = [new Span { Class = "font-mono", Children = [r.File] }, " — " + Loc.T("clients.repair.problem." + r.Problem, ("line", r.Line))],
                }),
                Ui.Text(Loc.T("clients.repair.hint"), 12, Ink.Secondary, wrap: true),
                new Div
                {
                    Class = "mt-1 flex",
                    Children =
                    [
                        Ui.Button(Loc.T("clients.repair.action"), async () =>
                        {
                            _repairing = true;
                            Refresh();
                            try { await Page.RepairAsync(client); }
                            finally
                            {
                                _repairing = false;
                                Refresh();
                            }
                        }, ButtonVariant.Primary, loading: _repairing),
                    ],
                },
            ])),
        ],
    };

    // ---------- tabs ----------

    private Div Tabs(IReadOnlyList<(ClientTab Tab, string Label, int? Count)> tabs, ClientTab selected) => new()
    {
        Class = "mt-1.5 flex shrink-0 flex-row gap-0.5 border-b border-border-subtle pl-2.5 pr-3.5",
        Role = Role.TabList,
        Children =
        [
            .. tabs.Select(t =>
            {
                var on = t.Tab == selected;
                return new Div
                {
                    Key = t.Tab.ToString(),
                    Class = "relative flex h-[34px] cursor-pointer flex-row items-center gap-[5px] rounded-[4px] px-2 outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-focus-ring",
                    Role = Role.Tab,
                    TabIndex = 0,
                    AriaLabel = t.Label,
                    OnClick = _ => Page.Tab = t.Tab,
                    OnKeyDown = e =>
                    {
                        if (e.Key is not ("Enter" or " ")) return;
                        e.PreventDefault();
                        Page.Tab = t.Tab;
                    },
                    Children =
                    [
                        Ui.Text(t.Label, 12.5, on ? Ink.Foreground : Ink.Secondary, on ? Weight.Medium : Weight.Normal),
                        t.Count is { } n ? new Div { Class = "rounded-pill bg-surface-muted px-[5px]", Children = [Ui.Text(n.ToString(CultureInfo.InvariantCulture), 10.5, Ink.Muted)] } : null,
                        on ? new Div { Class = "absolute inset-x-0 bottom-0 h-0.5 rounded-pill bg-accent" } : null,
                    ],
                };
            }),
        ],
    };

    // ---------- bottom bar: choices not yet written ----------

    private Div? Pending(ClientInfoDto client, ClientDraft draft, bool soon, bool isDirect, bool eligible)
    {
        var count = draft.PendingCount;
        if (!client.Enabled || isDirect || soon || count == 0) return null;
        var blocked = draft.IsDirectProviderMode && !eligible ? "clients.direct.pickEligibleFirst" : draft.IsDesktopClient && !draft.HasRole ? "clients.roleMapRequired" : null;
        return new Div
        {
            Class = "flex shrink-0 flex-row items-center gap-2 border-t border-border bg-surface-muted py-2 pl-4 pr-3",
            Children =
            [
                Ui.Dot(Tone.Accent),
                Ui.Grow(Ui.Text(Loc.T("clients.pending", ("count", count)), 12)),
                Ui.Button(Loc.T("clients.pending.discard"), () =>
                {
                    draft.Revert();
                    Refresh();
                }, ButtonVariant.Ghost),
                Ui.Button(Loc.T("clients.pending.apply"), () => Page.BeginEnable(client), ButtonVariant.Primary, enabled: blocked is null, tip: blocked is null ? null : Loc.T(blocked)),
            ],
        };
    }
}
