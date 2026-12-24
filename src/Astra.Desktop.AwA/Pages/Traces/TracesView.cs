using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.Views;
using AwAUI;

namespace Astra.Desktop.Pages.Traces;

/// <summary>
/// The Traces page (pages/TracesPage.tsx): the view of the current location; the header's segmented control switches between the three (opening a session or a request
/// from a view pushes it, so the back button returns to the list).
/// </summary>
public sealed partial class TracesView : PageView<TracesPageViewModel>
{
    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        if (HostWindow is not { } window) return;
        var page = Page;
        // The web closes the live stream while its tab is hidden; the window being hidden or minimized is the desktop's equivalent.
        void SyncVisibility(AwAUI.UI.Window w) => page.Visibility.Set(w.IsVisible && w.WindowState != AwAUI.Platform.WindowState.Minimized);
        window.StateChanged += SyncVisibility;
        window.Opened += SyncVisibility;
        window.Activated += SyncVisibility;
        OnDetach(() =>
        {
            window.StateChanged -= SyncVisibility;
            window.Opened -= SyncVisibility;
            window.Activated -= SyncVisibility;
        });
        SyncVisibility(window);
    }

    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Segmented(
        [("topology", Loc.T("traces.tab.topology")), ("sessions", Loc.T("traces.tab.sessions")), ("requests", Loc.T("traces.tab.requests"))],
        Page.Location.Tab.ToString().ToLowerInvariant(),
        tab => Page.OpenTab(tab switch { "sessions" => TraceRoutes.Tab.Sessions, "requests" => TraceRoutes.Tab.Requests, _ => TraceRoutes.Tab.Topology }),
        Loc.T("traces.tab.label"));

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "-mt-3 flex min-h-0 min-w-0 flex-1 flex-col pb-3",
        Children =
        [
            Page.View switch
            {
                TopologyViewModel t => new TopologyView { Model = t },
                SessionsListViewModel l => new SessionsListView { Model = l },
                SessionViewModel s => new SessionTraceView { Model = s },
                RequestTraceViewModel r => new RequestTraceView { Model = r },
                RecentRequestsViewModel r => new RecentRequestsView { Model = r },
            },
        ],
    };
}

/// <summary>A traces view: drawn again when its view model changes (the bursts of a poll answer and live events are one rebuild).</summary>
/// <typeparam name="T">The view model.</typeparam>
public abstract partial class TraceModelView<T> : View where T : TraceViewModel
{
    /// <summary>The view model.</summary>
    public T Model { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var model = Model;
        model.Changed += Refresh;
        OnDetach(() => model.Changed -= Refresh);
    }

    /// <summary>The parts of a view as a column that fills the page (web <c>flex flex-col gap-3</c>).</summary>
    protected static Div Column(params Node?[] rows) => new() { Class = "flex min-h-0 min-w-0 flex-1 flex-col gap-3", Children = [.. rows] };

    /// <summary>The view as one scrolling column (the lists).</summary>
    protected static Div Scrolling(params Node?[] rows) => new() { Class = "min-h-0 flex-1 overflow-x-hidden overflow-y-auto", Children = [new Div { Class = "flex min-w-0 flex-col gap-3", Children = [.. rows] }] };

    /// <summary>The empty state of a whole view: a sentence and, sometimes, the way on.</summary>
    protected static Div Nothing(string title, Node? action = null) => new() { Class = "pt-24", Children = [Ui.Empty(title, null, LucideIconKind.Folder, action)] };

    /// <summary>A line of chips with controls at its right end.</summary>
    protected static Div TopLine(IEnumerable<Node?> left, params Node?[] right) => new()
    {
        Class = "flex shrink-0 flex-row items-start gap-2",
        Children =
        [
            new Div { Class = "flex min-w-0 flex-1 flex-row flex-wrap content-center items-center gap-2 self-stretch", Children = [.. left] },
            new Div { Class = "flex shrink-0 flex-row items-center gap-2", Children = [.. right] },
        ],
    };

    /// <summary>The headline chip of a client: its icon, then what follows.</summary>
    protected static Node? ClientIcon(TraceViewServices s, string? kind, double size) => string.IsNullOrEmpty(kind) ? null : BrandIcon.Client(kind, size, fallbackName: s.ClientLabel(kind));

    /// <summary>A client's name; a call without one came straight to the gateway.</summary>
    protected static string ClientName(TraceViewServices s, string? kind) => string.IsNullOrEmpty(kind) ? Loc.T("traces.topology.direct") : s.ClientLabel(kind);
}
