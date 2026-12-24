using System.Text.Json.Nodes;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;

namespace Astra.Desktop.PluginUi;

/// <summary>The component gallery page (route <see cref="AppRoute.PluginGallery"/>, web /plugins/dev/gallery).</summary>
public sealed class PluginGalleryModule : IPageModule
{
    /// <inheritdoc />
    public void Register(IPageRegistrar pages)
        => pages.Add(AppRoute.PluginGallery, (ctx, param) => new PluginGalleryPage(ctx, param), page => new PluginGalleryView { Page = page });
}

/// <summary>Which component (or, with "scene:&lt;id&gt;", which single scene) the gallery shows.</summary>
public sealed class PluginGalleryPage(PageContext context, string? param) : PageViewModel(AppRoute.PluginGallery, param, context)
{
    /// <inheritdoc />
    public override string? Subtitle => Loc.T("pluginUi.gallery.subtitle");

    /// <summary>One scene shown alone (what the visual comparison captures), or null.</summary>
    public string? OnlyScene => Param is { } p && p.StartsWith("scene:", StringComparison.Ordinal) ? p[6..] : null;

    /// <summary>The component chosen by the route, or null for the first.</summary>
    public string? Component => Param is { Length: > 0 } && OnlyScene is null ? Param : null;
}

/// <summary>
/// Every scene of the UI scene set (06 §2, §5) drawn by the app's own renderer, at a chosen width class, theme and surface: the scenes the web gallery
/// shows and the visual comparison captures.
/// </summary>
public sealed partial class PluginGalleryView : PageView<PluginGalleryPage>
{
    private readonly AwAUI.UI.Ref<Element> _preview = new();
    private List<JsonObject>? _all;
    private string? _error;
    private string? _component;
    private string _width = "regular";
    private string _surface = "page";
    private string? _theme;
    private string? _log;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        _component = Page.Component;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (PluginShell.Api is not { } api) return;
        try
        {
            _all = [.. UiJson.Objects(await api.ScenesAsync())];
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException)
        {
            _error = e.Message;
        }
        if (IsMounted) Refresh();
    }

    /// <inheritdoc />
    protected override Node Body()
    {
        if (_error is { } why) return Ui.Note(why);
        if (_all is not { } all) return Ui.Spinner();
        if (Page.OnlyScene is { } only)
            return all.Find(s => s.S("id") == only) is { } scene ? new Div { Class = "min-w-0 p-4", Children = [Scene(scene)] } : Ui.Note(only);

        var groups = all.GroupBy(s => s.S("component") ?? Loc.T("pluginUi.gallery.patterns")).ToList();
        var shown = groups.Find(g => g.Key == _component) ?? groups.FirstOrDefault();
        return new Div
        {
            Class = "flex min-w-0 flex-row items-start gap-4",
            Children =
            [
                new Div
                {
                    Class = "flex max-h-[720px] w-[180px] shrink-0 flex-col gap-0.5 overflow-y-auto",
                    Children =
                    [
                        .. groups.Select(g =>
                        {
                            var row = Ui.Button($"{g.Key}  ({g.Count()})", () => Set(() => _component = g.Key), g == shown ? ButtonVariant.Secondary : ButtonVariant.Ghost, cls: "w-full shrink-0 justify-start");
                            row.Key = g.Key;
                            return row;
                        }),
                    ],
                },
                new Div
                {
                    Class = "flex min-w-0 flex-1 flex-col gap-3",
                    Children =
                    [
                        new Div
                        {
                            Class = "flex flex-row flex-wrap items-center gap-x-4 gap-y-2",
                            Children =
                            [
                                Choice("pluginUi.gallery.width", _width, ["compact", "regular", "wide"], v => _width = v),
                                Choice("pluginUi.gallery.theme", _theme ?? (Dark ? "dark" : "light"), ["light", "dark"], v => _theme = v),
                                Choice("pluginUi.gallery.surface", _surface, ["page", "sheet", "tray"], v => _surface = v),
                            ],
                        },
                        new Div
                        {
                            Ref = _preview, Class = Ui.Join("flex min-w-0 flex-col gap-3 text-foreground", _theme is null ? null : "rounded-[10px] bg-background p-3"),
                            Children = [.. (shown ?? Enumerable.Empty<JsonObject>()).Select(Card)],
                        },
                        _log is { } log ? Ui.Text(log, 11, Ink.Muted, wrap: true) : null,
                    ],
                },
            ],
        };
    }

    private static bool Dark => ArcThemeManager.Peek().Appearance == ArcAppearance.Dark;

    private void Set(Action change)
    {
        change();
        Refresh();
        // The theme preview changes only the scenes: Arc's theme on their container, not the app's.
        if (_theme is not null) Root?.RequestAfterLayout(Preview);
    }

    private void Preview()
    {
        if (_preview.Current is not { } element || _theme is null) return;
        var current = ArcThemeManager.Peek();
        var theme = new ArcThemeBuilder(current);
        ThemeTokens.Describe(theme, _theme == "dark", current.CssOverrides["--kit-accent"]);
        ArcThemeManager.ApplyToElement(element, theme.Build());
    }

    private Node Choice(string label, string value, string[] values, Action<string> set)
        => Ui.Row(6, Ui.Text(Loc.T(label), 11, Ink.Muted), Ui.Segmented([.. values.Select(v => (v, v))], value, v => Set(() => set(v)), Loc.T(label)));

    private Node Card(JsonObject scene) => new Div
    {
        Key = scene.S("id") ?? "", Class = "flex min-w-0 flex-col gap-2.5 rounded-[10px] border border-border p-3",
        Children = [Ui.Split(Ui.Text(scene.S("state") ?? "", 13), Ui.Text(scene.S("id") ?? "", 11, Ink.Muted)), Scene(scene)],
    };

    private Node Scene(JsonObject scene)
    {
        var id = scene.S("id") ?? "";
        return new Div
        {
            Key = $"{id}|{_width}|{_surface}|{_theme}", Class = "min-w-0 w-full", Style = _surface switch { "tray" => "max-width:340px", "sheet" => "max-width:520px", _ => null },
            Children =
            [
                new PluginViewHost
                {
                    Target = new Core.Plugins.V2.ViewTarget("gallery", id), Tree = (JsonObject)scene["tree"]!.DeepClone(), FixedWidth = _width, Surface = _surface,
                    DarkPreview = _theme is null ? null : _theme == "dark",
                    Sent = (action, args) =>
                    {
                        _log = $"{id}: {action} {args?.ToJsonString() ?? "null"}";
                        Refresh();
                    },
                },
            ],
        };
    }
}
