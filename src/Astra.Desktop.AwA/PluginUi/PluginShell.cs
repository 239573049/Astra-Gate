using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using Astra.Desktop.Shell;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// What the desktop shell does for v2 plugins outside their views (design/plugin-v2 03, 07): runtime permission requests in the host's own dialog,
/// plugin notifications as toasts, the plugins' entries in host menus and views in host slots, Lucide names to icons, and console paths to routes.
/// </summary>
public static class PluginShell
{
    private static PageContext? _context;

    /// <summary>The v2 API the shell shares with plugin pages and slots (null before the shell attached).</summary>
    public static PluginV2Api? Api { get; private set; }

    /// <summary>Starts it for the window of <paramref name="overlays"/>; dispose to stop.</summary>
    public static IDisposable Attach(Func<Overlays?> overlays, PluginV2Api api, PageContext context)
    {
        Api = api;
        _context = context;
        var stop = new CancellationTokenSource();
        var asking = new HashSet<string>();
        void OnList(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(api.List.Data)) return;
            foreach (var request in api.List.Data?.Requests ?? [])
                if (asking.Add(request.Id)) UiThread.Post(() => _ = AskAsync(overlays, api, request));
        }
        api.List.PropertyChanged += OnList;
        _ = PollNotificationsAsync(api, context.Feedback, stop.Token);
        return new Attachment(() =>
        {
            api.List.PropertyChanged -= OnList;
            stop.Cancel();
            if (ReferenceEquals(Api, api)) (Api, _context) = (null, null);
        });
    }

    private static async Task AskAsync(Func<Overlays?> overlays, PluginV2Api api, PluginPermissionRequestDto request)
    {
        if (overlays() is not { } window) return;
        var allow = await window.ShowAsync(() => new PermissionSheet { Request = request }) is true;
        try
        {
            await api.AnswerRequestAsync(request.Id, allow);
        }
        catch (Exception e) when (e is HttpRequestException or ApiException)
        {
            // The server went away or answered it already.
        }
    }

    private static async Task PollNotificationsAsync(PluginV2Api api, IFeedback feedback, CancellationToken ct)
    {
        long? after = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var items = await api.NotificationsAsync(after ?? 0) ?? [];
                if (after is not null)
                    foreach (var n in items)
                        UiThread.Post(() =>
                        {
                            if (n.Tone == "danger") feedback.Error(n.Title, n.Body);
                            else if (n.Tone == "success") feedback.Success(n.Title, n.Body);
                            else feedback.Info(n.Title, n.Body);
                        });
                after = items.Count > 0 ? items[^1].Id : after ?? 0;
            }
            catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException)
            {
                // Asked again below.
            }
            await Task.Delay(TimeSpan.FromSeconds(20), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>A host page's slot: each running plugin's view for <paramref name="name"/>; nothing until a plugin fills it.</summary>
    public static Node Slot(string name, JsonObject? parameters = null) => new PluginSlot { Name = name, Parameters = parameters?.ToJsonString() ?? "{}" };

    /// <summary>The commands v2 plugins contribute to host menu <paramref name="name"/> (ui.menus), the first one starting a separated group; each runs with <paramref name="args"/>.</summary>
    public static IEnumerable<MenuItem> MenuItems(string name, Func<JsonObject> args)
    {
        if (Api is not { } api || _context is not { } context) return [];
        return (api.List.Data?.Contributions.Menus ?? []).Where(m => m.Menu == name)
            .Select((m, i) => new MenuItem(m.Title, IconKind(m.Icon), () => _ = RunAsync(api, context.Feedback, m, args()), SeparatorBefore: i == 0));
    }

    /// <summary>A menu of its own for places with no row menu (request detail, client panel); null when no plugin adds to it.</summary>
    public static Node? Menu(string name, Func<JsonObject> args)
        => MenuItems(name, args).ToList() is { Count: > 0 } items
            ? Ui.Menu(Ui.Button(Loc.T("pluginUi.menu"), null, icon: LucideIconKind.Puzzle), items, PopperAlign.Start)
            : null;

    private static async Task RunAsync(PluginV2Api api, IFeedback feedback, PluginV2MenuDto m, JsonObject args)
    {
        try
        {
            var result = await api.RunCommandAsync(m.Plugin, m.Command, args);
            feedback.Success(result is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : Loc.T("pluginUi.commandRan", ("name", m.Title)));
        }
        catch (Exception e) when (e is HttpRequestException or ApiException)
        {
            feedback.Error(m.Title, e.Message);
        }
    }

    /// <summary>
    /// A v2 provider's sign-in button (ui.flows, design/plugin-v2 08 §4): opens the plugin's flow view in a sheet with { flow, provider };
    /// <paramref name="done"/> runs when it closes. Null when the row isn't v2 or has no flow running.
    /// </summary>
    public static Node? FlowButton(ProviderDto provider, Action done)
    {
        if (Api is not { } api || provider.Settings["plugin"] is not JsonObject s || s["v2"]?.GetValue<bool>() != true) return null;
        var plugin = s["plugin"]?.GetValue<string>();
        var flowId = s["signIn"]?.GetValue<string>();
        var flow = api.List.Data?.Contributions.Flows?.FirstOrDefault(f => f.Plugin == plugin && f.Id == flowId);
        return flow is not null && s["provider"]?.GetValue<string>() is { } id ? new PluginFlowButton { Flow = flow, Provider = id, Done = done } : null;
    }

    /// <summary>A permission in words (the same texts as the console's).</summary>
    public static string PermissionText(string p)
    {
        if (p.StartsWith("net:", StringComparison.Ordinal))
        {
            var target = p[4..];
            return target.StartsWith("{config.", StringComparison.Ordinal)
                ? Loc.T("pluginUi.perm.netConfig", ("setting", target[8..^1]))
                : Loc.T("pluginUi.perm.net", ("origin", target));
        }
        var key = "pluginUi.perm." + p;
        var text = Loc.T(key);
        return text == key ? p : text;
    }

    /// <summary>A Lucide icon name ("shield-check") as its kind; a puzzle piece when unknown.</summary>
    public static LucideIconKind IconKind(string? name) => Lucide.Named(name?.Replace("_", "-", StringComparison.Ordinal), LucideIconKind.Puzzle);

    /// <summary>Opens a console path ("/requests?id=x", "/plugins/v2/acme.x/page/rest") on the desktop's routes.</summary>
    public static void Navigate(string path)
    {
        if (_context?.Navigator is not { } nav) return;
        var clean = path.Split('?', 2)[0].Trim('/');
        var query = path.Contains('?') ? path.Split('?', 2)[1] : null;
        if (clean == "plugins/dev/gallery")
        {
            nav.Navigate(nameof(AppRoute.PluginGallery), query);
            return;
        }
        if (clean.StartsWith("plugins/v2/", StringComparison.Ordinal))
        {
            nav.Navigate(nameof(AppRoute.PluginPage), clean["plugins/v2/".Length..] + (query is null ? "" : "?" + query));
            return;
        }
        var parts = clean.Split('/', 2);
        foreach (var route in RouteInfo.Routes)
        {
            var first = route.WebPath.Trim('/').Split('/', '[')[0];
            if (first.Length == 0 ? parts[0].Length == 0 : string.Equals(first, parts[0], StringComparison.OrdinalIgnoreCase))
            {
                var detail = parts.Length > 1 && route.WebPath.Contains("/:", StringComparison.Ordinal) && !route.WebPath.Contains('[') ? parts[1] : null;
                var target = detail is null ? route.Route : RouteInfo.Routes.FirstOrDefault(r => r.WebPath.StartsWith("/" + first + "/:", StringComparison.Ordinal))?.Route ?? route.Route;
                nav.Navigate(target.ToString(), parts.Length > 1 ? parts[1] : query);
                return;
            }
        }
    }

    private sealed class Attachment(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

/// <summary>A running plugin asks for more permissions: the user allows (true) or denies them.</summary>
internal sealed partial class PermissionSheet : View
{
    public PluginPermissionRequestDto Request { get; set; } = null!;

    protected override Node Render() => new Sheet
    {
        Title = Loc.T("pluginUi.requestTitle", ("name", Request.PluginName)),
        Body = Ui.Stack(12, Ui.Note(Loc.T("pluginUi.requestDetail")), Ui.Stack(6, [.. Request.Permissions.Select(p => Ui.Note($"{PluginShell.PermissionText(p)}  ({p})", Ink.Foreground, 13))])),
        Footer = [Ui.Button(Loc.T("pluginUi.deny"), () => CloseSheet(false)), Ui.Button(Loc.T("pluginUi.allow"), () => CloseSheet(true), ButtonVariant.Primary)],
    };
}

/// <summary>A named slot of a host page (design/plugin-v2 03 §8): each running plugin's view for it, under its title. Empty when none fills it.</summary>
internal sealed partial class PluginSlot : View
{
    public string Name { get; set; } = "";

    /// <summary>The slot's parameters as JSON text (compared by value: the same ones keep the open views).</summary>
    public string Parameters { get; set; } = "{}";

    protected override Node Render()
    {
        if (PluginShell.Api is not { } api) return new Fragment();
        var slots = Use(api.List).Data?.Contributions.Slots.Where(s => s.Slot == Name).ToList() ?? [];
        if (slots.Count == 0) return new Fragment();
        return new Div
        {
            Class = "mt-4 flex min-w-0 flex-col gap-4",
            Children =
            [
                .. slots.Select(s => new Div
                {
                    Key = $"{s.Plugin}/{s.View}#{Parameters}",
                    Class = "flex min-w-0 flex-col gap-2",
                    Children =
                    [
                        Ui.Note($"{s.Title ?? s.Plugin} · {s.Plugin}"),
                        new PluginViewHost { Key = "view", Target = new ViewTarget(s.Plugin, s.View, (JsonObject)JsonNode.Parse(Parameters)!, null, s.Slot), Surface = Name == "tray.panel" ? "tray" : "slot" },
                    ],
                }),
            ],
        };
    }
}

/// <summary>Opens a v2 provider's sign-in view in a sheet.</summary>
internal sealed partial class PluginFlowButton : View
{
    public PluginV2FlowDto Flow { get; set; } = null!;

    public string Provider { get; set; } = "";

    public Action? Done { get; set; }

    protected override Node Render() => Ui.Button(Loc.T("pluginUi.flow.signIn"), async () =>
    {
        var done = Done;
        await Overlays.ShowAsync(() => new PluginFlowSheet { Flow = Flow, Provider = Provider });
        done?.Invoke();
    }, ButtonVariant.Primary, LucideIconKind.LogIn);
}

internal sealed partial class PluginFlowSheet : View
{
    public PluginV2FlowDto Flow { get; set; } = null!;

    public string Provider { get; set; } = "";

    protected override Node Render() => new Sheet
    {
        Title = Flow.Title,
        Body = new PluginViewHost
        {
            Target = new ViewTarget(Flow.Plugin, Flow.View, new JsonObject { ["flow"] = Flow.Id, ["provider"] = Provider }),
            Surface = "sheet",
            Closed = _ => CloseSheet(),
        },
    };
}
