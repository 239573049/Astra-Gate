using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Tools;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Tools;

/// <summary>
/// The tools page's body (web <c>ToolsSettings</c>): search on behalf of models, the search APIs with their keys (switch, order by arrows,
/// pick policy, test), web fetch limits, the image model and the tool list. What is typed (a key, an address, the image model) is kept until it is
/// saved. Reordering is by the arrows only: the web page also drags rows.
/// </summary>
public sealed partial class ToolsView : PageView<ToolsPage>
{
    private readonly Dictionary<string, string> _keyDrafts = [];
    private readonly Dictionary<string, string> _urlDrafts = [];
    private string? _newAddress;
    private string? _addingVendor;
    private string? _imageModel;
    private string? _imageSize;

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "mx-auto flex w-full max-w-[1100px] min-w-0 flex-col gap-5",
        Children = [Settings(Use(Page.Api.Settings)), Tools(Use(Page.Api.Tools))],
    };

    private void Save(JsonObject body) => Guard(async () =>
    {
        await Page.Api.UpdateAsync(body);
        Page.Feedback.Success(Loc.T("common.saved"));
    });

    // ---- settings

    private Node Settings(Query<ToolsSettingsDto> query)
    {
        if (query.Data is not { } s)
            return query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading(3);
        _imageModel ??= s.Image.Model;
        _imageSize ??= s.Image.Size;
        return Ui.Stack(20, OnBehalf(s.Search), SearchApis(s.Search), Fetch(s.Fetch), Image());
    }

    private Node OnBehalf(WebSearchSettingsDto s) => RowBuilder.Group(Loc.T("tools.onBehalf.title"), Loc.T("tools.onBehalf.footer"),
        RowBuilder.Hinted(Loc.T("tools.onBehalf.enable"), Loc.T("tools.onBehalf.enableHint"),
            Ui.Toggle(s.OnBehalf, on => Save(new JsonObject { ["search"] = JsonPatch.Of(("onBehalf", on)) }), Loc.T("tools.onBehalf.enable"))),
        RowBuilder.Hinted(Loc.T("tools.onBehalf.mode"), Loc.T("tools.onBehalf.modeHint"),
            Ui.Choice([("auto", Loc.T("tools.onBehalf.mode.auto")), ("always", Loc.T("tools.onBehalf.mode.always"))], s.Mode,
                v => Save(new JsonObject { ["search"] = JsonPatch.Of(("mode", v)) }), 140, Loc.T("tools.onBehalf.mode"))),
        RowBuilder.Hinted(Loc.T("tools.onBehalf.count"), Loc.T("tools.onBehalf.countHint"),
            Ui.DeferredNumber(Loc.T("tools.onBehalf.count"), s.ResultCount, n => Save(new JsonObject { ["search"] = JsonPatch.Of(("resultCount", (int)n)) }), min: 1)));

    // ---- search APIs

    private Node SearchApis(WebSearchSettingsDto s)
    {
        var add = Ui.Menu(Loc.T("tools.search.add"), LucideIconKind.Plus, s.Available.Select(v =>
            new MenuItem(v.Plugin ? $"{v.Name} ({Loc.T("tools.search.fromPlugin")})" : v.Name, null, () =>
            {
                if (v.NeedsUrl)
                {
                    _addingVendor = v.Vendor;
                    Refresh();
                }
                else Guard(() => Page.Api.AddApiAsync(v.Vendor, null));
            })));
        var ids = s.Apis.Select(a => a.Vendor).ToList();
        return Ui.Stack(8,
            Ui.Split(Ui.Text(Loc.T("tools.search.title"), 12, Ink.Secondary, Weight.Medium, cls: "ml-1"), add),
            _addingVendor is { } adding && s.Available.Any(v => v.Vendor == adding) ? AddressCard(adding) : null,
            Ui.Note(Loc.T("tools.search.hint")),
            s.Apis.Count == 0 ? Ui.Card(Ui.Pad(Ui.Note(Loc.T("tools.search.empty")))) : Ui.Card(Ui.Divided(s.Apis.Select(a => ApiBlock(a, ids)))));
    }

    private Node AddressCard(string vendor) => Ui.Card(Ui.Pad(Ui.Wrap(8, 8,
        Ui.TextBox(_newAddress, v => _newAddress = v, 320, mono: true, name: Loc.T("tools.search.url"), placeholder: "https://searx.example.com"),
        Ui.Button(Loc.T("tools.search.add"), () => Guard(async () =>
        {
            await Page.Api.AddApiAsync(vendor, _newAddress);
            _addingVendor = null;
            _newAddress = null;
            Refresh();
        }), ButtonVariant.Primary),
        Ui.Button(Loc.T("common.cancel"), () =>
        {
            _addingVendor = null;
            Refresh();
        }, ButtonVariant.Ghost))));

    private Node ApiBlock(SearchApiDto api, List<string> ids)
    {
        var head = Ui.Split(
            Ui.Stack(2,
                Ui.Row(8, Ui.Text(api.Name, 13, weight: Weight.SemiBold),
                    api.Plugin ? Ui.Badge(Loc.T("tools.search.fromPlugin")) : null,
                    api.Available ? null : Ui.Badge(Loc.T("tools.search.pluginOff"), Tone.Orange)),
                Ui.Text(api.KeyOptional ? Loc.T("tools.search.keyOptional") : Loc.T("tools.search.keysCount", ("count", api.Keys.Count)), 11.5, Ink.Muted)),
            Ui.Row(4,
                Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("tools.search.moveUp"), () => Reorder(ids, api.Vendor, -1), enabled: api.Vendor != ids[0]),
                Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("tools.search.moveDown"), () => Reorder(ids, api.Vendor, 1), enabled: api.Vendor != ids[^1]),
                Ui.AsyncButton(Loc.T("tools.search.test"), () => GuardAsync(() => TestAsync(api)), icon: LucideIconKind.Zap),
                Ui.Toggle(api.Enabled, on => Guard(() => Page.Api.UpdateApiAsync(api.Vendor, JsonPatch.Of(("enabled", on)))), $"{api.Name}: {Loc.T("tools.search.enabled")}"),
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Guard(() => RemoveApiAsync(api)))));
        var keyIds = api.Keys.Select(k => k.Id).ToList();
        var block = Ui.Pad(Ui.Stack(8,
        [
            head,
            api.NeedsUrl || api.Vendor is "firecrawl" or "you" ? Address(api) : null,
            api.Keys.Count > 1
                ? RowBuilder.Hinted(Loc.T("tools.search.pick"), Loc.T("tools.search.pickHint"),
                    Ui.Choice([("turns", Loc.T("tools.search.pick.turns")), ("order", Loc.T("tools.search.pick.order"))], api.Pick,
                        v => Guard(() => Page.Api.UpdateApiAsync(api.Vendor, JsonPatch.Of(("pick", v)))), 140, Loc.T("tools.search.pick")))
                : null,
            .. api.Keys.Select(k => KeyRow(api, k, keyIds)),
            Ui.Wrap(8, 8,
                Ui.Secret(_keyDrafts.GetValueOrDefault(api.Vendor, ""), v => _keyDrafts[api.Vendor] = v, 320, Loc.T("tools.search.key"), Loc.T("tools.search.keyPlaceholder")),
                Ui.Button(Loc.T("tools.search.addKey"), () => Guard(() => AddKeyAsync(api)), ButtonVariant.Primary, LucideIconKind.Plus)),
        ]));
        block.Key = api.Vendor;
        return block;
    }

    private Node Address(SearchApiDto api) => Ui.Wrap(8, 8,
        Ui.TextBox(_urlDrafts.GetValueOrDefault(api.Vendor, api.Url ?? ""), v => _urlDrafts[api.Vendor] = v, 320, mono: true, name: Loc.T("tools.search.url"),
            placeholder: api.NeedsUrl ? "https://searx.example.com" : Loc.T("tools.search.urlDefault")),
        Ui.Button(Loc.T("common.save"), () => Guard(async () =>
        {
            await Page.Api.UpdateApiAsync(api.Vendor, JsonPatch.Of(("url", _urlDrafts.GetValueOrDefault(api.Vendor, api.Url ?? "").Trim())));
            _urlDrafts.Remove(api.Vendor);
        })));

    private async Task TestAsync(SearchApiDto api)
    {
        var r = await Page.Api.TestAsync(api.Vendor);
        if (r.Ok) Page.Feedback.Success(Loc.T("tools.search.testOk", ("source", r.Source ?? api.Name), ("pages", r.Pages), ("ms", r.ElapsedMs)));
        else Page.Feedback.Error(Loc.T("tools.search.testFailed", ("message", r.Error ?? "")));
    }

    private async Task AddKeyAsync(SearchApiDto api)
    {
        var key = _keyDrafts.GetValueOrDefault(api.Vendor, "").Trim();
        if (key.Length == 0) return;
        await Page.Api.AddKeyAsync(api.Vendor, key);
        _keyDrafts.Remove(api.Vendor);
        Refresh();
    }

    private Node KeyRow(SearchApiDto api, SearchKeyDto k, List<string> keyIds) => new Div
    {
        Key = k.Id,
        Class = "pl-3",
        Children =
        [
            Ui.Split(
                Ui.Row(8, Ui.Text(k.Masked, 12, Ink.Secondary, mono: true),
                    k.Resting is { Length: > 0 } why
                        ? Ui.Badge(Loc.T("tools.search.rest." + why.Replace(' ', '_')), Tone.Orange, k.RestUntil is { } until ? SettingsFormat.DateTime(until, Loc.Language) : null)
                        : null),
                Ui.Row(4,
                    Ui.IconButton(LucideIconKind.ArrowUp, Loc.T("tools.search.moveUp"), () => ReorderKeys(api, keyIds, k.Id, -1), enabled: k.Id != keyIds[0]),
                    Ui.IconButton(LucideIconKind.ArrowDown, Loc.T("tools.search.moveDown"), () => ReorderKeys(api, keyIds, k.Id, 1), enabled: k.Id != keyIds[^1]),
                    Ui.Toggle(k.Enabled, on => Guard(() => Page.Api.SetKeyEnabledAsync(api.Vendor, k.Id, on)), $"{k.Masked}: {Loc.T("tools.search.enabled")}"),
                    Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Guard(() => Page.Api.DeleteKeyAsync(api.Vendor, k.Id))))),
        ],
    };

    private void Reorder(IReadOnlyList<string> ids, string vendor, int by)
    {
        if (ToolsApi.Moved(ids, vendor, by) is { } order) Guard(() => Page.Api.ReorderApisAsync(order));
    }

    private void ReorderKeys(SearchApiDto api, IReadOnlyList<string> ids, string id, int by)
    {
        if (ToolsApi.Moved(ids, id, by) is { } order) Guard(() => Page.Api.ReorderKeysAsync(api.Vendor, order));
    }

    private async Task RemoveApiAsync(SearchApiDto api)
    {
        if (!await Page.Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("tools.search.removeConfirm", ("name", api.Name)), Loc.T("tools.search.removeDetail"), Loc.T("common.delete"), Destructive: true))) return;
        await Page.Api.DeleteApiAsync(api.Vendor);
    }

    // ---- fetch and images

    private Node Fetch(WebFetchSettingsDto f)
    {
        void Set(string key, object value) => Save(new JsonObject { ["fetch"] = JsonPatch.Of((key, value)) });
        return RowBuilder.Group(Loc.T("tools.fetch.title"), Loc.T("tools.fetch.footer"),
            RowBuilder.Hinted(Loc.T("tools.fetch.chars"), Loc.T("tools.fetch.charsHint"), Ui.DeferredNumber(Loc.T("tools.fetch.chars"), f.MaxChars, n => Set("maxChars", (int)n), step: 1000, min: 1000)),
            RowBuilder.Hinted(Loc.T("tools.fetch.timeout"), Loc.T("tools.fetch.timeoutHint"), Ui.DeferredNumber(Loc.T("tools.fetch.timeout"), f.TimeoutSeconds, n => Set("timeoutSeconds", (int)n), min: 3)),
            RowBuilder.Hinted(Loc.T("tools.fetch.bytes"), Loc.T("tools.fetch.bytesHint"), Ui.DeferredNumber(Loc.T("tools.fetch.bytes"), f.MaxBytes / 1024 / 1024, n => Set("maxBytes", (int)n * 1024 * 1024), min: 1)),
            RowBuilder.Hinted(Loc.T("tools.fetch.private"), Loc.T("tools.fetch.privateHint"), Ui.Toggle(f.AllowPrivate, on => Set("allowPrivate", on), Loc.T("tools.fetch.private"))));
    }

    private Node Image() => RowBuilder.Group(Loc.T("tools.image.title"), Loc.T("tools.image.footer"),
        RowBuilder.Hinted(Loc.T("tools.image.model"), Loc.T("tools.image.modelHint"),
            Ui.TextBox(_imageModel, v => _imageModel = v, 224, mono: true, name: Loc.T("tools.image.model"), placeholder: "gpt-image-1")),
        RowBuilder.Hinted(Loc.T("tools.image.size"), Loc.T("tools.image.sizeHint"),
            Ui.TextBox(_imageSize, v => _imageSize = v, 160, mono: true, name: Loc.T("tools.image.size"), placeholder: "1024x1024")),
        RowBuilder.Line(Ui.Button(Loc.T("common.save"), () => Save(new JsonObject { ["image"] = JsonPatch.Of(("model", _imageModel ?? ""), ("size", _imageSize ?? "")) })), 12));

    // ---- the tool list

    private Node? Tools(Query<List<ToolInfoDto>> query)
    {
        if (query.Data is not { } tools) return query.IsError ? null : Ui.Loading();
        return RowBuilder.Group(Loc.T("tools.list.title"), Loc.T("tools.list.footer"),
        [
            Page.Api.Settings.Data is { } s
                ? RowBuilder.Hinted(Loc.T("tools.list.endpoint"), Loc.T("tools.list.endpointHint"), Ui.Selectable(s.McpEndpoint, 12, Ink.Secondary, mono: true))
                : null,
            .. tools.Select(Node? (tool) => new SettingsRow
            {
                Key = tool.Name,
                LabelNode = Ui.Row(8, Ui.Text(tool.Name, mono: true), Ui.Badge(Loc.T(tool.Source == "plugin" ? "tools.list.plugin" : "tools.list.builtin")),
                    tool.Available ? null : Ui.Badge(Loc.T("tools.list.unavailable"), Tone.Orange)),
                Detail = tool.Available ? tool.Description : tool.Name switch
                {
                    "web_search" => Loc.T("tools.reason.web_search"),
                    "generate_image" => Loc.T("tools.reason.generate_image"),
                    _ => tool.Reason,
                },
            }),
        ]);
    }
}
