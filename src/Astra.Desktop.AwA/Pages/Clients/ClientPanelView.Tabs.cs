using Astra.Api.Contracts;
using Astra.Desktop.Components.Clients;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Pages.Clients;

// The other tabs: token and models, options and protocols, version and backups.
public sealed partial class ClientPanelView
{
    // The shortlist being edited per client, with the saved list it was started from (a new saved list resets it).
    private readonly Dictionary<string, (string Saved, List<string> Picked)> _shortlists = new(StringComparer.Ordinal);
    private bool _savingShortlist;

    /// <summary>A select as wide as its current label, 300 px at most.</summary>
    private Node Pick(IEnumerable<Option> options, string? value, Action<string> changed, string name, string? placeholder = null) => new Div
    {
        Class = "min-w-0 max-w-[300px]",
        Children =
        [
            Ui.Choice(options, value, v =>
            {
                changed(v);
                Refresh();
            }, null, name, placeholder),
        ],
    };

    // ---------- token & models ----------

    private IEnumerable<Node?> Models(ClientInfoDto client, ClientDraft draft, Query<List<string>>? models)
    {
        if (!draft.IsDirectProviderMode)
            yield return RowBuilder.HintedGroup(Loc.T("clients.tokenTitle"), Loc.T("clients.tokenFooter"),
                RowBuilder.Row(Loc.T("clients.token"), null, Pick(ClientsLogic.TokenOptions(Use(Page.Tokens).Data, draft.SavedToken, T).Select(o => new Option(o.Value, o.Label, Enabled: !o.Disabled)),
                    draft.TokenId, v => draft.TokenId = v, Loc.T("clients.token"))),
                new SettingsRow { Icon = Ui.Icon(LucideIconKind.KeyRound, 14, Ink.Secondary), Label = Loc.T("clients.manageTokens"), OnPress = Page.OpenTokens });

        if (draft.IsDirectProviderMode ? string.IsNullOrEmpty(draft.DirectProviderId) : client.ProviderId is null)
            yield return Ui.Note(Loc.T(draft.IsDirectProviderMode ? "clients.direct.pickEligibleFirst" : "clients.pickProviderFirst"), cls: "mx-1 mb-4");
        else
        {
            List<Option> options = [new Option("", Loc.T("clients.modelUnset")), .. (models?.Data ?? []).Select(m => new Option(m, m))];
            yield return draft.IsDesktopClient ? RoleMap(draft, options) : DefaultModels(draft, options);
        }
        if (client.ProviderId is not null && !draft.IsDesktopClient) yield return Shortlist(client);
    }

    private Div RoleMap(ClientDraft draft, List<Option> options) => new()
    {
        Ref = _roleMap,
        Children =
        [
            RowBuilder.HintedGroup(Loc.T("clients.roleMapTitle"), Loc.T("clients.roleMapFooter"),
            [
                .. ClientExtras.Roles.Select(role => ModelRow(role, Loc.T("clients.role." + role), options, draft.Roles.GetValueOrDefault(role), v => draft.Roles = With(draft.Roles, role, v))),
                draft.HasRole ? null : new SettingsRow { LabelNode = Ui.Text(Loc.T("clients.roleMapRequired"), 12, Ink.Warning, wrap: true) },
            ]),
        ],
    };

    private SettingsGroup DefaultModels(ClientDraft draft, List<Option> options) => RowBuilder.HintedGroup(
        Loc.T("clients.modelTitle"), Loc.T(draft.IsClaudeCode ? "clients.modelSlotsFooter" : "clients.modelFooter"),
        [
            ModelRow("default", Loc.T("clients.defaultModel"), options, draft.Model, v => draft.Model = v.Length == 0 ? null : v),
            .. draft.TierSlots.Select(slot => ModelRow(slot, Loc.T("clients.modelSlot." + slot), options, draft.Slots.GetValueOrDefault(slot), v => draft.Slots = With(draft.Slots, slot, v))),
        ]);

    private SettingsRow ModelRow(string key, string label, List<Option> options, string? value, Action<string> changed)
        => new() { Key = key, Label = label, Trailing = [Pick(options, value ?? "", changed, label, Loc.T("clients.modelPlaceholder"))] };

    private static Dictionary<string, string> With(IReadOnlyDictionary<string, string> map, string key, string value)
    {
        var next = new Dictionary<string, string>(map, StringComparer.Ordinal);
        if (value.Length == 0) next.Remove(key);
        else next[key] = value;
        return next;
    }

    private Node Shortlist(ClientInfoDto client)
    {
        var all = Use(Page.Api.Models(client.Kind, all: true));
        var saved = ClientExtras.ShortlistOf(client.Extras);
        var savedKey = string.Join("\n", saved);
        if (!_shortlists.TryGetValue(client.Kind, out var draft) || draft.Saved != savedKey) _shortlists[client.Kind] = draft = (savedKey, saved);
        var picked = draft.Picked;
        return ClientShortlistGroup.Create(all.Data ?? [], picked, string.Join("\n", picked) != savedKey, _savingShortlist, client.Enabled, next =>
        {
            _shortlists[client.Kind] = (savedKey, next);
            Refresh();
        }, () => _ = SaveShortlistAsync(client.Kind, picked));
    }

    private async Task SaveShortlistAsync(string kind, List<string> models)
    {
        var feedback = Page.Context!.Feedback;
        _savingShortlist = true;
        Refresh();
        try
        {
            await Page.Api.SetShortlistAsync(kind, models);
            feedback.Success(Loc.T("common.saved"));
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            feedback.Error(e.Message);
        }
        finally
        {
            _savingShortlist = false;
            Refresh();
        }
    }

    // ---------- options & protocols ----------

    private IEnumerable<Node?> Options(ClientInfoDto client, ClientDraft draft, bool isDirect)
    {
        if (!isDirect && draft.VisibleDescriptors.Count > 0)
            yield return ClientOptionsGroup.Create(draft.VisibleDescriptors, draft.Options, next =>
            {
                draft.Options = next;
                Refresh();
            }, client.Enabled);
        if (draft.ProtocolModels.Count > 0)
            yield return ClientProtocolsGroup.Create(draft.ProtocolModels, draft.SupportedProtocols, draft.Overrides, next =>
            {
                draft.Overrides = next;
                Refresh();
            }, client.Enabled);
    }

    // ---------- version & backups ----------

    private IEnumerable<Node?> Maintenance(ClientInfoDto client, bool isDirect)
    {
        if (client.Install is { } install)
        {
            if (InstallLogic.Shadowing(install) is { } other)
                yield return new Div
                {
                    Ref = _shadow, Class = "mb-3",
                    Children =
                    [
                        Ui.Alert(AlertTone.Warning, Loc.T("clients.shadowed.title", ("version", other.Version)), Loc.T("clients.shadowed.detail",
                            ("path", install.Executable ?? ""), ("version", install.Version ?? ""), ("other", other.Path), ("dir", ClientsLogic.DirnameOf(other.Path)))),
                    ],
                };
            else if (install.NotOnPath && install.Executable is { } exe)
                yield return Ui.Alert(AlertTone.Warning, Loc.T("clients.notOnPath.title"), Loc.T("clients.notOnPath.detail", ("dir", ClientsLogic.DirnameOf(exe))), cls: "mb-3");
            yield return Version(client, install);
        }
        if (isDirect) yield break;
        var path = client.Detection.ConfigPaths.FirstOrDefault();
        yield return RowBuilder.Group(Loc.T("clients.maintenance"), null,
            path is null ? null : new SettingsRow
            {
                Icon = Ui.Icon(LucideIconKind.FolderOpen, 14, Ink.Secondary), Label = Loc.T("clients.openConfigDir"), Detail = path, OnPress = () => _ = Page.OpenConfigDirAsync(path, CopyAsync),
            },
            new SettingsRow { Icon = Ui.Icon(LucideIconKind.Archive, 14, Ink.Secondary), Label = Loc.T("clients.backups"), Hint = Loc.T("clients.backupsDetail"), OnPress = () => Page.BeginBackups(client) });
    }

    private SettingsGroup Version(ClientInfoDto client, ClientInstallDto install)
    {
        static Node Value(string text, bool muted) => Ui.Selectable(text, 12.5, muted ? Ink.Secondary : Ink.Foreground);
        // The log row shows the command and the state: the output a running job adds with every poll rebuilds nothing here (issue #16).
        var job = Use(Page.Api.InstallJob(client.Kind), j => (j?.Command, j?.State));
        return new SettingsGroup
        {
            Title = Loc.T("clients.versionTitle"),
            Footer = InstallLogic.BlockerText(install, T),
            Rows =
            [
                RowBuilder.Row(Loc.T("clients.currentVersion"), install.Installed ? install.Executable : null,
                    install.Installed ? Value(install.Version ?? Loc.T("clients.versionUnknown"), install.Version is null) : Value(Loc.T("clients.notInstalled"), true)),
                .. (install.OtherCopies ?? []).Select(c => new SettingsRow
                {
                    Key = c.Path, Label = Loc.T("clients.otherCopy"), Detail = c.Path, Trailing = [c.Newer ? Ui.Badge(Loc.T("clients.otherCopyNewer"), Tone.Orange) : null, Value(c.Version, !c.Newer)],
                }),
                !InstallLogic.ShowsLatest(install) ? null : RowBuilder.Row(Loc.T("clients.latestVersion"), InstallLogic.LatestDetail(install, Page.Zone, Loc.Language, T),
                    install.UpdateAvailable ? Ui.Badge(Loc.T("clients.updateBadge"), Tone.Orange) : null, Value(install.LatestVersion ?? Loc.T("clients.latestUnknown"), install.LatestVersion is null)),
                RowBuilder.Row(Loc.T("clients.installMethod"), Loc.T("clients.method." + install.Method, ("package", install.Package ?? "")),
                    Ui.Button(Loc.T("clients.homepage"), () => OpenUrl(install.HomepageUrl), ButtonVariant.Ghost, LucideIconKind.ExternalLink)),
                // The command and a destructive button, or why Astra will not remove this client.
                !InstallLogic.ShowsUninstall(install) ? null : RowBuilder.Row(Loc.T("clients.uninstall"), install.UninstallCommand ?? InstallLogic.UninstallUnavailableText(install, T),
                    install.UninstallCommand is null ? null : Ui.Button(Loc.T("clients.uninstall"), () => Page.BeginInstall(client, InstallSheetMode.Uninstall), ButtonVariant.Danger, LucideIconKind.Trash2, enabled: !install.Busy)),
                !job.HasData || job.Data is not { } j ? null : new SettingsRow
                {
                    Icon = Ui.Icon(LucideIconKind.ScrollText, 14, Ink.Secondary), Label = Loc.T("clients.installLog"), Detail = j.Command + " · " + Loc.T("clients.job." + j.State),
                    OnPress = () => Page.BeginInstall(client, InstallSheetMode.Log),
                },
            ],
        };
    }
}
