using System.Text.Json.Nodes;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;

namespace Astra.Desktop.Pages.Traces;

/// <summary>
/// The Traces route (web <c>/traces</c>, <c>/traces/sessions[/:key]</c>, <c>/traces/requests[/:id]</c>: one page, three views). The route parameter is that web path
/// (<see cref="TracesLocation"/>); other pages open a request's trace with <c>Navigator.Push("Traces", TraceRoutes.Request(id).Path)</c> and a session with
/// <c>TraceRoutes.Session(key, turn).Path</c>.
/// </summary>
public sealed class TracesModule : IPageModule
{
    private static ITracePrefsStore? _store;

    /// <summary>
    /// Keeps the canvases' remembered state (dragged topology positions, the details switch, the activity feed) in the app's <c>desktop-prefs.json</c> (web:
    /// localStorage). Called once when the app starts; without it that state lasts as long as the app runs.
    /// </summary>
    public static void UsePrefs(DesktopPrefs prefs) => TracePrefs.Use(_store = new DesktopTracePrefs(prefs));

    /// <inheritdoc />
    public void Register(IPageRegistrar pages) => pages.Add(AppRoute.Traces, (ctx, param) =>
    {
        if (_store is not null) TracePrefs.Use(_store);
        return new TracesPageViewModel(ctx, param);
    }, page => new TracesView { Page = page });

    /// <summary>The <see cref="TracePrefs.Key"/> entry of the shell's prefs file (a top-level key <see cref="DesktopPrefs"/> keeps verbatim).</summary>
    private sealed class DesktopTracePrefs(DesktopPrefs prefs) : ITracePrefsStore
    {
        public JsonNode? Get(string key) => prefs.GetExtra(key);

        public void Set(string key, JsonNode? value) => prefs.SetExtra(key, value);
    }
}
