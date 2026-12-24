using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Shell;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// The v2 part of the desktop Plugins page (the web's PluginsV2Section): the update reminder for v1 plugins that have a v2 version, and the v2
/// plugins with their status, permissions and settings (design/plugin-v2 01 §6, 07 §3). Nothing until a v2 plugin or an update exists.
/// </summary>
public sealed partial class PluginsV2Section : View
{
    /// <summary>The app context (the API client and toasts).</summary>
    public PageContext Context { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        if (PluginShell.Api is not { } api) return new Fragment();
        var successors = Use(api.Successors).Data ?? [];
        var plugins = Use(api.List).Data?.Plugins ?? [];
        return Ui.Stack(16,
            successors.Count > 0 ? Successors(api, successors) : null,
            plugins.Count > 0 ? new SettingsGroup { Title = Loc.T("pluginUi.v2Title"), Rows = [.. plugins.Select(p => Row(api, p))] } : null,
            // The component gallery (06 §2), for plugin authors: offered while a plugin is loaded from a folder.
            plugins.Any(p => p.Dev)
                ? Ui.Button(Loc.T("pluginUi.gallery.title"), () => PluginShell.Navigate("/plugins/dev/gallery"), ButtonVariant.Ghost, LucideIconKind.LayoutGrid, cls: "self-start")
                : null);
    }

    private SettingsRow Row(PluginV2Api api, PluginV2Dto p)
    {
        var status = p.Running ? Loc.T("pluginUi.running") : p.Problem ?? Loc.T(p.Enabled ? "pluginUi.idle" : "pluginUi.off");
        // The console's row menu: permissions, the plugin's commands, and going back to v1 after an upgrade.
        var more = new List<MenuItem> { new(Loc.T("pluginUi.permissions"), LucideIconKind.ShieldCheck, () => _ = GrantAsync(api, p)) };
        foreach (var command in p.Contributes.Commands.Where(c => c.Plugin == p.Id))
            more.Add(new(command.Title, PluginShell.IconKind(command.Icon), () => _ = TryAsync(async () =>
            {
                var result = await api.RunCommandAsync(p.Id, command.Id, null);
                Context.Feedback.Success(result is JsonValue v && v.TryGetValue<string>(out var text) && text.Length > 0 ? text : Loc.T("pluginUi.commandRan", ("name", command.Title)));
            }), SeparatorBefore: more.Count == 1));
        if (p.Replaces.Count > 0)
            more.Add(new(Loc.T("pluginUi.rollback"), LucideIconKind.Undo2, () => _ = TryAsync(async () =>
            {
                await api.RollbackAsync(p.Id);
                Context.Feedback.Info(Loc.T("pluginUi.rollback"), p.Name);
            }), SeparatorBefore: true));
        return new SettingsRow
        {
            Key = p.Id,
            Label = $"{p.Name}  {p.Version}",
            Detail = (p.Description is { } about ? about + " · " : "") + status + (p.LastError is { } error ? " · " + error : ""),
            Icon = Ui.Icon(PluginShell.IconKind(p.Icon), 16),
            Trailing =
            [
                p.Sensitive.Count > 0 ? Ui.Badge(Loc.T("pluginUi.sensitive"), Tone.Orange, string.Join(", ", p.Sensitive)) : null,
                p.Missing.Count > 0 ? Ui.Button(Loc.T("pluginUi.grant"), () => _ = GrantAsync(api, p), ButtonVariant.Primary, LucideIconKind.ShieldCheck) : null,
                p.Configuration is not null || p.Contributes.Settings.Count > 0 ? Ui.Button(Loc.T("pluginUi.settings"), () => _ = SettingsAsync(api, p), icon: LucideIconKind.Settings2) : null,
                Ui.Menu(Loc.T("common.more"), LucideIconKind.Ellipsis, more),
                Ui.Toggle(p.Enabled, on => _ = TryAsync(async () =>
                {
                    await Context.Api.PatchAsync<JsonObject, PluginsDto>("/api/plugins" + ApiClient.Qs(("spec", p.Spec)), new JsonObject { ["enabled"] = on });
                    await api.List.RefetchAsync();
                }), $"{p.Name}: {Loc.T("plugins.enabled")}"),
            ],
        };
    }

    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Context.Feedback.Error(e.Message);
        }
    }

    private async Task GrantAsync(PluginV2Api api, PluginV2Dto p)
    {
        if (await Overlays.ShowAsync<bool>(() => new PluginGrantSheet { Plugin = p })) await TryAsync(() => api.GrantAsync(p.Id, p.Missing));
    }

    private async Task SettingsAsync(PluginV2Api api, PluginV2Dto p)
    {
        if (await Overlays.ShowAsync<PluginV2SettingsInput>(() => new PluginSettingsSheet { Plugin = p }) is not { } saved || p.Configuration is null) return;
        await TryAsync(async () =>
        {
            await api.SaveSettingsAsync(p.Id, saved.Values ?? [], saved.Secrets ?? []);
            Context.Feedback.Success(Loc.T("pluginUi.saved"));
        });
    }

    private Node Successors(PluginV2Api api, List<PluginSuccessorDto> list) => new Div
    {
        Class = "flex min-w-0 flex-col gap-2 rounded-[12px] border border-accent bg-accent-subtle p-4",
        Children =
        [
            Ui.Text(Loc.T("pluginUi.successors", ("count", list.Count)), weight: Weight.Medium),
            .. list.Select(s =>
            {
                var row = Ui.Split(Ui.Note($"{s.V1Name} → {s.Name} v{s.Version}", Ink.Foreground, 13), Ui.Row(6,
                    Ui.Button(Loc.T("pluginUi.upgrade"), () => _ = UpgradeAsync(api, s), ButtonVariant.Primary),
                    Ui.Button(Loc.T("pluginUi.dismiss"), () => _ = TryAsync(() => api.DismissSuccessorAsync(s.Spec, s.Version)), ButtonVariant.Ghost)));
                row.Key = s.Spec;
                return row;
            }),
        ],
    };

    private async Task UpgradeAsync(PluginV2Api api, PluginSuccessorDto s)
    {
        if (!await Overlays.ShowAsync<bool>(() => new PluginUpgradeSheet { Successor = s })) return;
        await TryAsync(async () =>
        {
            await api.UpgradeAsync(s.Spec, s.Permissions);
            Context.Feedback.Info(Loc.T("pluginUi.upgrade"), s.Name);
        });
    }

    /// <summary>Permissions in words with their names; the sensitive ones marked.</summary>
    internal static Node PermissionList(IEnumerable<string> permissions, IReadOnlyCollection<string> sensitive) => Ui.Stack(6,
    [
        .. permissions.Select(p =>
        {
            var row = Ui.Row(8,
                sensitive.Contains(p) ? Ui.Icon(LucideIconKind.ShieldAlert, 14, Ink.Warning, "shrink-0") : Ui.Icon(LucideIconKind.ShieldCheck, 14, Ink.Success, "shrink-0"),
                Ui.Note(PluginShell.PermissionText(p) + "   " + p, Ink.Foreground, 13));
            row.Key = p;
            return row;
        }),
    ]);
}

/// <summary>The permissions a plugin still misses: true when the user allows them.</summary>
internal sealed partial class PluginGrantSheet : View
{
    public PluginV2Dto Plugin { get; set; } = null!;

    protected override Node Render() => new Sheet
    {
        Title = Loc.T("pluginUi.grantTitle", ("name", Plugin.Name)),
        Body = Ui.Stack(12, Ui.Note(Loc.T("pluginUi.grantDetail")), PluginsV2Section.PermissionList(Plugin.Missing, Plugin.Sensitive)),
        Footer = [Ui.CancelButton(), Ui.Button(Loc.T("pluginUi.allow"), () => CloseSheet(true), ButtonVariant.Primary, size: ControlSize.Medium)],
    };
}

/// <summary>What an upgrade from v1 to v2 brings and asks for: true to go on.</summary>
internal sealed partial class PluginUpgradeSheet : View
{
    public PluginSuccessorDto Successor { get; set; } = null!;

    protected override Node Render() => new Sheet
    {
        Title = Loc.T("pluginUi.upgradeTitle", ("name", Successor.V1Name)),
        Body = Ui.Stack(12,
            Ui.Note(Loc.T("pluginUi.upgradeDetail")),
            Successor.Notes is { } notes ? Ui.Note(notes, Ink.Foreground, 13) : null,
            Ui.Text(Loc.T("pluginUi.upgradePermissions"), 11, Ink.Secondary),
            PluginsV2Section.PermissionList(Successor.Permissions, Successor.Sensitive),
            Ui.Note(Loc.T("pluginUi.upgradeSafety"))),
        Footer = [Ui.CancelButton(), Ui.Button(Loc.T("pluginUi.upgradeConfirm"), () => CloseSheet(true), ButtonVariant.Primary, size: ControlSize.Medium)],
    };
}

/// <summary>
/// The settings form from the configuration schema (02 §9), and the plugin's own settings view when it has one. Closes with the values and the
/// secrets that were typed, or nothing.
/// </summary>
internal sealed partial class PluginSettingsSheet : View
{
    private readonly JsonObject _secrets = [];
    private readonly Dictionary<string, string> _json = [];
    private JsonObject? _values;

    public PluginV2Dto Plugin { get; set; } = null!;

    protected override Node Render()
    {
        var values = _values ??= (JsonObject)Plugin.Settings.DeepClone();
        return new Sheet
        {
            Title = Loc.T("pluginUi.settingsTitle", ("name", Plugin.Name)),
            Width = 560,
            Body = Ui.Stack(14,
            [
                .. (Plugin.Configuration?["properties"] as JsonArray ?? []).OfType<JsonObject>().Select(f =>
                {
                    var name = f["name"]?.ToString() ?? "";
                    var title = f["title"]?.ToString() ?? name;
                    var field = Ui.Field(title, Editor(f, name, title, values), f["description"]?.ToString());
                    field.Key = name;
                    return field;
                }),
                Plugin.Contributes.Settings.FirstOrDefault() is { } view ? new PluginViewHost { Key = "$view", Target = new ViewTarget(Plugin.Id, view.View), Surface = "sheet" } : null,
            ]),
            Footer =
            [
                Ui.CancelButton(),
                Ui.Button(Loc.T("pluginUi.save"), () => CloseSheet(new PluginV2SettingsInput(values, _secrets)), ButtonVariant.Primary, size: ControlSize.Medium),
            ],
        };
    }

    private Node Editor(JsonObject f, string name, string title, JsonObject values)
    {
        void Set(JsonNode? value)
        {
            values[name] = value;
            Refresh();
        }
        var type = f["type"]?.ToString() ?? "string";
        if (f["secret"] is JsonValue s && s.GetValueKind() == JsonValueKind.True)
            return Ui.Secret("", v => _secrets[name] = v.Length == 0 ? null : v, 320, title, Plugin.SecretsSet.Contains(name) ? Loc.T("pluginUi.secretSet") : null);
        if (f["enum"] is JsonArray options)
        {
            var titles = f["enumTitles"] as JsonArray;
            return Ui.Choice(options.Select((o, i) => (o?.ToString() ?? "", (titles?.Count > i ? titles[i]?.ToString() : null) ?? o?.ToString() ?? "")), values[name]?.ToString(),
                v => Set(options.FirstOrDefault(o => o?.ToString() == v)?.DeepClone() ?? v), 240, title);
        }
        switch (type)
        {
            case "boolean":
                return new Div { Class = "flex flex-row", Children = [Ui.Toggle(values[name] is JsonValue b && b.GetValueKind() == JsonValueKind.True, on => Set(on), title)] };
            case "number" or "integer":
                decimal? Bound(string key) => f[key] is { } n && double.IsFinite(PluginUiProtocol.ToDouble(n)) ? (decimal)PluginUiProtocol.ToDouble(n) : null;
                return Ui.Number(Number(values[name]), v => values[name] = v is not { } n ? null : type == "integer" ? JsonValue.Create((long)n) : JsonValue.Create((double)n), 160, title, type == "integer", Bound("minimum"), Bound("maximum"));
            case "array" when f["itemsType"]?.ToString() == "string":
                return new TagInput
                {
                    Tags = [.. (values[name] as JsonArray ?? []).Select(x => x?.ToString() ?? "")],
                    TagsChanged = tags => Set(new JsonArray([.. tags.Select(x => (JsonNode?)JsonValue.Create(x))])),
                    Placeholder = "",
                };
            case "array" or "object":
                if (!_json.TryGetValue(name, out var written)) _json[name] = written = values[name] is { } json ? JsonText.Indented(json) : type == "array" ? "[]" : "{}";
                return Ui.Area(written, text =>
                {
                    _json[name] = text;
                    try
                    {
                        values[name] = JsonNode.Parse(text);
                    }
                    catch (JsonException)
                    {
                        // Kept as typed; the last text that was JSON is what is saved.
                    }
                }, 5, title, mono: true);
            default:
                return Ui.TextBox(values[name]?.ToString(), v => values[name] = v, 320, title);
        }
    }

    private static decimal? Number(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && double.IsFinite(PluginUiProtocol.ToDouble(v)) ? (decimal)PluginUiProtocol.ToDouble(v) : null;
}
