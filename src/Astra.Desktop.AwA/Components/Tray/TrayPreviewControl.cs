using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Tray;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Tray;

/// <summary>
/// The live panel preview on Settings › Tray panel (web TraySettings renders <c>TrayPanelView preview</c> with real data, a 360px card with a
/// drop shadow): its own <see cref="TrayDataService"/> over the page's API and cache (keys shared with the popup and the pages). Key it by the
/// prefs and the state: a preview shows the ones it was made with.
/// </summary>
public sealed partial class TrayPreviewControl : View
{
    private TrayPanelPresenter? _presenter;

    /// <summary>The page's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The sections to show.</summary>
    public TrayPrefs Prefs { get; set; } = TrayPrefs.Default;

    /// <summary>The service state to show.</summary>
    public TrayPanelState State { get; set; } = new(false, null, null, false, null);

    /// <inheritdoc />
    protected override void Attached()
    {
        var data = new TrayDataService(Context.Api, Context.Queries, Context.Clock);
        var presenter = _presenter = TrayPanelPresenter.ForPreview(data, Context.Clock, Prefs, State);
        Refresh();
        OnDetach(() =>
        {
            presenter.Dispose();
            data.Dispose();
            _presenter = null;
        });
    }

    /// <inheritdoc />
    protected override Node Render() => new Div
    {
        Class = "w-[360px] max-w-full rounded-[14px] shadow-[0_12px_40px_rgb(0_0_0/0.25)]",
        Children =
        [
            _presenter is { } presenter
                ? new TrayPanel { Presenter = presenter }
                // Before it is on screen: the stopped / loading states need no data.
                : new TrayPanelView { Preview = true, Input = new TrayPanelInput(Prefs, State, TrayData.Empty, Context.Clock.Now, TimeSpan.Zero) },
        ],
    };
}
