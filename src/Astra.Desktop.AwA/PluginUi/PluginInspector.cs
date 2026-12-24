using System.Text.Json.Nodes;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// The dev inspector of a view (design/plugin-v2 06 §2), for a dev plugin's view only: the session's tree, state, timeline of round trips, the
/// plugin's host calls and log, and the warnings. Read again every second while it is open.
/// </summary>
internal sealed partial class PluginInspectorSheet : View
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);
    private static readonly string[] Tabs = ["tree", "state", "timeline", "calls", "warnings"];
    private readonly CancellationTokenSource _stop = new();
    private string _tab = "tree";
    private JsonObject? _data;
    private JsonObject? _detail;

    /// <summary>The server's API.</summary>
    public ApiClient Api { get; set; } = null!;

    /// <summary>The view's session.</summary>
    public string SessionId { get; set; } = "";

    /// <summary>Whether the session can be inspected (GET …/inspect answers only for a dev plugin).</summary>
    public static async Task<bool> AvailableAsync(ApiClient api, string sessionId)
    {
        try
        {
            return await api.GetAsync<JsonObject>(Address(sessionId)) is not null;
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException)
        {
            return false;
        }
    }

    private static string Address(string sessionId) => $"/api/plugins/v2/ui/sessions/{ApiClient.Enc(sessionId)}/inspect";

    /// <inheritdoc />
    protected override void Attached()
    {
        OnDetach(_stop.Cancel);
        _ = PullAsync();
    }

    private async Task PullAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var data = await Api.GetAsync<JsonObject>(Address(SessionId), _stop.Token);
                Show(data, _detail);
                if (data?.S("plugin") is { } plugin) Show(data, await Api.GetAsync<JsonObject>($"/api/plugins/v2/{ApiClient.Enc(plugin)}", _stop.Token));
                await Task.Delay(Every, _stop.Token);
            }
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or OperationCanceledException)
        {
            // The session ended: the last reading stays on screen.
        }
    }

    private void Show(JsonObject? data, JsonObject? detail)
    {
        if (_stop.IsCancellationRequested) return;
        (_data, _detail) = (data, detail);
        Refresh();
    }

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("pluginUi.inspector.title"),
        Width = 640,
        Body = Ui.Stack(10,
            _data is { } d ? Ui.Text($"{d["plugin"]} · {d["view"]} · rev {d["rev"]}", 11, Ink.Muted) : null,
            Ui.Segmented([.. Tabs.Select(t => (t, Loc.T("pluginUi.inspector." + t)))], _tab, t =>
            {
                _tab = t;
                Refresh();
            }, Loc.T("pluginUi.inspector.title")),
            new Div
            {
                Class = "max-h-[560px] min-w-0 select-text overflow-auto whitespace-pre-wrap break-words font-mono text-[11px] text-foreground",
                Children = [_data is null ? "" : Text(_data)],
            }),
    };

    private string Text(JsonObject data) => _tab switch
    {
        "tree" => Json(data["tree"]),
        "state" => Json(new JsonObject { ["state"] = data["state"]?.DeepClone(), ["local"] = data["local"]?.DeepClone(), ["actions"] = data["actions"]?.DeepClone() }),
        "timeline" => string.Join('\n', UiJson.Objects(data["timeline"]).Reverse().Select(e =>
            $"{e["action"],-18} queue {e["queueMs"]}ms  handler {e["handlerMs"]}ms  render {e["renderMs"]}ms  diff {e["diffMs"]}ms  ops {e["ops"]}")),
        "calls" => Json(new JsonObject { ["activity"] = _detail?["activity"]?.DeepClone(), ["log"] = _detail?["lines"]?.DeepClone() }),
        _ => string.Join('\n', (data["warnings"] as JsonArray ?? []).Select(w => w?.ToString())),
    };

    private static string Json(JsonNode? node) => node is null ? "null" : JsonText.Indented(node);
}
