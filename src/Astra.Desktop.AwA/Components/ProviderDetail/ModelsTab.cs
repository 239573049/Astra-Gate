using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// The models tab (web <c>ModelsTab</c>): search and the add / fetch-remote buttons, the provider's models as rows (link state, price source, enable
/// switch; a press opens the edit sheet), ticking rows to remove several, the provider's alias and its model mapping.
/// </summary>
internal sealed partial class ModelsTabView : View
{
    private readonly HashSet<long> _ticked = [];
    private string _search = "";
    private long? _open;

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>Whether the tab is the one shown.</summary>
    public bool Active { get; set; }

    protected override Node Render()
    {
        var q = Active ? Use(Api.Models) : Api.Models;
        var models = q.Data ?? [];
        var shown = q.HasData ? ProviderDetailLogic.FilterModels(models, _search) : [];
        // Only rows on screen count: a model deleted elsewhere, or filtered out, is never removed unseen.
        var picked = shown.Where(m => _ticked.Contains(m.Id)).Select(m => m.Id).ToList();
        return Ui.Stack(0,
            new Div { Class = "mb-3 min-w-0", Children = [Toolbar(shown, picked)] },
            q.HasData ? Content(models, shown) : q.IsError ? ProviderUi.Failure(q.Error?.Message) : Ui.Loading(4));
    }

    private Node Toolbar(List<ProviderModelDto> shown, List<long> picked) => Ui.Split(
        Ui.Row(8,
            shown.Count == 0 ? null : ProviderUi.Tick(picked.Count == shown.Count, on =>
            {
                _ticked.Clear();
                if (on) _ticked.UnionWith(shown.Select(m => m.Id));
                Refresh();
            }, Loc.T("providers.selectAllModels")),
            Ui.TextBox(_search, v => { _search = v; Refresh(); }, 224, Loc.T("providers.searchModels"), Loc.T("providers.searchModels"), size: ControlSize.Medium, icon: LucideIconKind.Search),
            picked.Count == 0 ? null : Ui.Text(Loc.T("providers.selectedModels", ("n", picked.Count)), 12.5, Ink.Muted, cls: "shrink-0"),
            picked.Count == 0 ? null : Ui.AsyncButton(Loc.T("providers.removeSelected"), () => RemoveAsync(picked), ButtonVariant.Danger, LucideIconKind.Trash2)),
        Ui.Row(8,
            DetailUi.Button(Loc.T("providers.addModels"), () => _ = Overlays.ShowAsync(() => new AddModelsSheet { Context = Context, Api = Api }), icon: LucideIconKind.Plus),
            DetailUi.Button(Loc.T("providers.fetchRemote"), () => _ = RemoteModelsSheet.OpenAsync(Overlays, Context, Api, Provider), ButtonVariant.Primary, LucideIconKind.CloudDownload)));

    private Node Content(List<ProviderModelDto> models, List<ProviderModelDto> shown) => Ui.Stack(0,
        models.Count > 0 ? null : new Div { Class = "mb-5", Children = [Ui.Card(Ui.Empty(Loc.T("providers.noModels"), Loc.T("providers.noModelsDetail")))] },
        shown.Count == 0 ? null : RowBuilder.Group(null, Loc.T("providers.modelsFooter"), [.. shown.Select(Row)]),
        new ProviderAliasGroup { Context = Context, Api = Api, Provider = Provider },
        MapGroup(models));

    private Node Row(ProviderModelDto m) => new SettingsRow
    {
        Key = m.Id,
        LabelNode = Ui.Row(8,
            Ui.Text(m.ModelId, 12.5, m.Enabled ? Ink.Secondary : Ink.Muted, mono: true, cls: "leading-[18px]"),
            m.SystemModelId is null ? Ui.Badge(Loc.T("providers.unlinked"), Tone.Orange) : null),
        Detail = ProviderDetailLogic.ModelDetail(m),
        Selected = m.Id == _open,
        OnPress = () => _ = OpenAsync(m),
        Trailing =
        [
            PricingSourceBadge.Create(m.PricingSource, m.PriceKey),
            ProviderUi.Tick(_ticked.Contains(m.Id), on =>
            {
                if (on) _ticked.Add(m.Id);
                else _ticked.Remove(m.Id);
                Refresh();
            }, Loc.T("providers.selectModel", ("id", m.ModelId))),
            Ui.Toggle(m.Enabled, on => _ = PdRun.TryAsync(Context, () => Api.UpdateModelAsync(m.Id, new JsonObject { ["enabled"] = on })), Loc.T("common.enabled")),
        ],
    };

    private async Task OpenAsync(ProviderModelDto m)
    {
        _open = m.Id;
        Refresh();
        await Overlays.ShowAsync(() => new ProviderModelSheet { Context = Context, Api = Api, Provider = Provider, Model = m });
        _open = null;
        Refresh();
    }

    private async Task RemoveAsync(List<long> ids)
    {
        if (!await Context.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("providers.removeSelectedConfirm", ("n", ids.Count)), null, Loc.T("common.delete"), Destructive: true))) return;
        if (!await PdRun.TryAsync(Context, () => Api.DeleteModelsAsync(ids))) return;
        _ticked.Clear();
        Refresh();
    }

    // settings.model_map: a model id clients ask for -> one of this provider's models. The gateway sends the mapped model upstream, and clients bound to
    // several providers route the requested id here.
    private Node MapGroup(List<ProviderModelDto> models)
    {
        var map = ProviderDetailLogic.ModelMapOf(Provider.Settings);
        var known = models.Select(m => m.ModelId).ToHashSet(StringComparer.Ordinal);
        return RowBuilder.Group(Loc.T("providers.modelMap.title"), Loc.T("providers.modelMap.footer"),
        [
            .. map.Select(entry => new SettingsRow
            {
                Key = entry.Key,
                LabelNode = Ui.Row(8,
                    Ui.Text(entry.Key, 12.5, Ink.Secondary, mono: true),
                    Ui.Icon(LucideIconKind.ArrowRight, 14, Ink.Muted),
                    Ui.Text(entry.Value, 12.5, known.Contains(entry.Value) ? Ink.Secondary : Ink.Muted, mono: true),
                    known.Contains(entry.Value) ? null : Ui.Badge(Loc.T("providers.modelMap.missingTarget"), Tone.Orange)),
                Trailing =
                [
                    Ui.AsyncButton(null, async () =>
                    {
                        if (await PdRun.TryAsync(Context, () => Api.SetModelMapAsync(ProviderDetailLogic.WithoutMapping(map, entry.Key))))
                            Context.Feedback.Success(Loc.T("providers.modelMap.saved"));
                    }, ButtonVariant.Ghost, LucideIconKind.X, tip: Loc.T("providers.modelMap.remove", ("from", entry.Key))),
                ],
            }),
            new SettingsRow
            {
                Key = "+",
                Icon = Ui.Icon(LucideIconKind.Plus, 16, Ink.Secondary),
                LabelNode = DetailUi.Label(Loc.T("providers.modelMap.add")),
                Detail = models.Count == 0 ? Loc.T("providers.modelMap.needModels") : null,
                OnPress = models.Count == 0 ? null : () => _ = Overlays.ShowAsync(() => new ModelMapSheet { Context = Context, Api = Api, Provider = Provider, Models = models }),
            },
        ]);
    }
}

/// <summary>
/// The provider's alias (settings.alias, issue #21): what follows the separator in this provider's model ids while provider-qualified model ids are on.
/// Empty = the provider's name.
/// </summary>
internal sealed partial class ProviderAliasGroup : View
{
    // What the server's id rules allow (ProviderEndpoints.Validate).
    private const int MaxLength = 64;
    private string? _stored;
    private string _text = "";

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    protected override Node Render()
    {
        var stored = ProviderDetailLogic.AliasOf(Provider.Settings);
        if (stored != _stored) _text = _stored = stored;
        return RowBuilder.Group(Loc.T("providers.alias.title"), Loc.T("providers.alias.footer"), DetailUi.Row(Loc.T("providers.alias.label"), Loc.T("providers.alias.hint"),
            DetailUi.Box(_text, v => { _text = v.Length > MaxLength ? v[..MaxLength] : v; Refresh(); }, Loc.T("providers.alias.label"), 224, Provider.Name, mono: true),
            Ui.AsyncButton(Loc.T("common.save"), async () =>
            {
                if (await PdRun.TryAsync(Context, () => Api.UpdateAsync(ProviderDetailLogic.AliasPatch(Provider.Settings, _text)))) Context.Feedback.Success(Loc.T("providers.alias.saved"));
            }, enabled: _text.Trim() != stored)));
    }
}

/// <summary>Adds a model mapping (web <c>ModelMapSheet</c>): the requested id typed, the target picked from the provider's models.</summary>
internal sealed partial class ModelMapSheet : View
{
    private string _from = "";
    private string _to = "";

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    public IReadOnlyList<ProviderModelDto> Models { get; set; } = [];

    protected override Node Render() => new Sheet
    {
        Title = Loc.T("providers.modelMap.add"),
        Description = Loc.T("providers.modelMap.addDetail"),
        Body = Ui.Stack(12,
            ProviderUi.Labeled(Loc.T("providers.modelMap.from"), DetailUi.Box(_from, v => { _from = v; Refresh(); }, Loc.T("providers.modelMap.from"), placeholder: "deepseek-v4.1", mono: true, autoFocus: true)),
            ProviderUi.Labeled(Loc.T("providers.modelMap.to"), DetailUi.Choice(Models.Select(m => (m.ModelId, m.ModelId)), _to, v => { _to = v; Refresh(); }, Loc.T("providers.modelMap.to"), placeholder: Loc.T("providers.modelMap.toPlaceholder")))),
        Footer = [Ui.CancelButton(), DetailUi.Run(Loc.T("common.save"), SaveAsync, enabled: _from.Trim().Length > 0 && _to.Length > 0 && _from.Trim() != _to)],
    };

    private async Task SaveAsync()
    {
        var map = ProviderDetailLogic.ModelMapOf((Api.Provider.Data ?? Provider).Settings);
        if (!await PdRun.TryAsync(Context, () => Api.SetModelMapAsync(ProviderDetailLogic.WithMapping(map, _from.Trim(), _to)))) return;
        CloseSheet();
        Context.Feedback.Success(Loc.T("providers.modelMap.saved"));
    }
}

/// <summary>Adds model ids by hand (web <c>AddModelsSheet</c>): one per line or comma separated; the server links them to system models.</summary>
internal sealed partial class AddModelsSheet : View
{
    private string _text = "";

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    protected override Node Render()
    {
        var ids = ProviderDetailLogic.ParseModelIds(_text);
        return new Sheet
        {
            Title = Loc.T("providers.addModels"),
            Description = Loc.T("providers.addModelsDetail"),
            Body = ProviderUi.Labeled(Loc.T("providers.modelIds"), new TextInput
            {
                Value = _text, Changed = v => { _text = v; Refresh(); }, Rows = 6, Height = 136, Name = Loc.T("providers.modelIds"), Placeholder = "deepseek-v4-pro\nclaude-sonnet-4-6", Mono = true, AutoFocus = true,
            }),
            Footer = [Ui.CancelButton(), DetailUi.Run(Loc.T("providers.addSelected", ("count", ids.Count)), () => AddAsync(ids), enabled: ids.Count > 0)],
        };
    }

    private async Task AddAsync(List<string> ids)
    {
        List<ProviderModelDto> added = [];
        if (!await PdRun.TryAsync(Context, async () => added = await Api.AddModelsAsync(ids))) return;
        CloseSheet();
        Context.Feedback.Success(Loc.T("providers.modelsAdded", ("count", added.Count)));
    }
}

/// <summary>
/// The upstream's model list (web <c>RemoteModelsSheet</c>): search, tick the ones to add (added ones are marked), select all, and on an upstream 401 / 403
/// the key-alternative hint.
/// </summary>
internal sealed partial class RemoteModelsSheet : View
{
    private readonly HashSet<string> _ticked = [];
    private string _search = "";

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>Opens the sheet; the upstream is only asked while it is open.</summary>
    public static async Task OpenAsync(Overlays overlays, PageContext context, ProviderDetailApi api, ProviderDto provider)
    {
        api.RemoteModels.Enabled = true;
        await overlays.ShowAsync(() => new RemoteModelsSheet { Context = context, Api = api, Provider = provider });
        api.RemoteModels.Enabled = false;
    }

    protected override Node Render()
    {
        var q = Use(Api.RemoteModels);
        var list = ProviderDetailLogic.FilterRemote(q.Data, _search);
        return new Sheet
        {
            Title = Loc.T("providers.fetchRemote"),
            Description = Loc.T("providers.fetchRemoteDetail"),
            Width = 560,
            Body = Ui.Stack(12,
                Ui.TextBox(_search, v => { _search = v; Refresh(); }, name: Loc.T("providers.searchModels"), placeholder: Loc.T("providers.searchModels"), size: ControlSize.Medium, icon: LucideIconKind.Search),
                q.IsLoading || (!q.HasData && !q.IsError) ? Ui.Loading(4) : null,
                q.IsError ? ProviderUi.Failure(q.Error?.Message) : null,
                q.IsError && q.Error is Core.Api.ApiException refusal
                    ? new KeyAlternativeHint { Context = Context, Api = Api, Provider = Api.Provider.Data ?? Provider, HttpStatus = refusal.Details?["httpStatus"] is JsonValue v && v.TryGetValue<int>(out var status) ? status : null }
                    : null,
                list.Count > 0 ? Ui.Card(Ui.Divided(list.Select(Row))) : null),
            FooterLeading = Ui.Button(Loc.T("common.selectAll"), () =>
            {
                _ticked.UnionWith(list.Where(m => !m.AlreadyAdded).Select(m => m.Id));
                Refresh();
            }, ButtonVariant.Ghost, enabled: list.Count > 0, size: ControlSize.Medium),
            Footer = [Ui.CancelButton(), DetailUi.Run(Loc.T("providers.addSelected", ("count", _ticked.Count)), AddAsync, enabled: _ticked.Count > 0)],
        };
    }

    private Node Row(RemoteModelDto m)
    {
        void Tick(bool on)
        {
            if (on) _ticked.Add(m.Id);
            else _ticked.Remove(m.Id);
            Refresh();
        }
        return new SettingsRow
        {
            Key = m.Id,
            LabelNode = Ui.Text(m.Id, 12, mono: true),
            Detail = m.LinkedSystemModelId is { } linked ? Loc.T("providers.linksTo", ("id", linked)) : Loc.T("providers.noLink"),
            OnPress = m.AlreadyAdded ? null : () => Tick(!_ticked.Contains(m.Id)),
            Trailing = [m.AlreadyAdded ? Ui.Badge(Loc.T("providers.added")) : ProviderUi.Tick(_ticked.Contains(m.Id), Tick, m.Id)],
        };
    }

    private async Task AddAsync()
    {
        List<ProviderModelDto> added = [];
        if (!await PdRun.TryAsync(Context, async () => added = await Api.AddModelsAsync([.. _ticked]))) return;
        CloseSheet();
        Context.Feedback.Success(Loc.T("providers.modelsAdded", ("count", added.Count)));
    }
}
