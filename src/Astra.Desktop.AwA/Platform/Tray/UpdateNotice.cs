using Astra.Desktop.Components.Update;
using Astra.Desktop.Core.Tray;

namespace Astra.Desktop.Platform.Tray;

/// <summary>
/// Where the update card (<see cref="UpdateCardView"/>) is shown: in the bottom-right corner of the main window while that window is on screen
/// (<see cref="UpdateNoticeLayer"/>, above open sheets), otherwise in a small always-on-top window of its own in the bottom-right corner of the primary
/// screen (<see cref="CardWindow"/>), which never takes focus. One card at a time: a newer state replaces the one shown. <see cref="Rehost"/> moves it when
/// the main window is shown or hidden, so a download that started in the window keeps its card when the window goes to the tray. A result closes itself
/// (<see cref="UpdateCardModel.AutoClose"/>); an offer shown in the corner window closes itself after <see cref="CornerOfferLifetime"/> (it is the
/// reminder's "later"); everything else stays until answered.
/// </summary>
public sealed class UpdateNotice
{
    /// <summary>The card's distance from the window's or the screen's edges (DIP).</summary>
    public const double Gap = 16;

    /// <summary>How long an offer stays in the corner window when nobody answers it.</summary>
    public static readonly TimeSpan CornerOfferLifetime = TimeSpan.FromSeconds(60);

    /// <summary>Grace period after the pointer leaves a card whose auto-close fired while it was hovered.</summary>
    public static readonly TimeSpan HoverGraceLifetime = TimeSpan.FromSeconds(10);

    private readonly Func<Window?> _visibleMain;
    private UpdateCardModel? _model;
    private Window? _window;
    private IDisposable? _autoClose;
    private UpdateCardModel? _deferredClose;
    private bool _hovered;

    /// <param name="visibleMain">The main window when it is on screen, else null.</param>
    public UpdateNotice(Func<Window?> visibleMain) => _visibleMain = visibleMain;

    /// <summary>A button of the card was pressed (or its ×).</summary>
    public event Action<UpdateCardAction>? Acted;

    /// <summary>The card, its state or its place changed.</summary>
    public event Action? Changed;

    /// <summary>A card is on screen.</summary>
    public bool IsShown => _model is not null;

    /// <summary>The state on screen, or null when no card is.</summary>
    public UpdateCardModel? Model => _model;

    /// <summary>Whether the card is in the main window (true) or the corner window (false); null when hidden.</summary>
    public bool? InWindow { get; private set; }

    /// <summary>The corner window while the card is in it (tests).</summary>
    internal Window? CornerWindow => _window;

    /// <summary>Shows <paramref name="model"/>, replacing what the card showed.</summary>
    public void Show(UpdateCardModel model)
    {
        var previous = _model?.Kind;
        _model = model;
        Place();
        Changed?.Invoke();
        // Download ticks redraw the same kind of card and keep its timer (it has none); a new kind (or a new offer) starts its own.
        if (previous != model.Kind || model.Kind == UpdateCardKind.Available) ScheduleAutoClose(model);
    }

    /// <summary>Takes the card off the screen.</summary>
    public void Hide()
    {
        _model = null;
        InWindow = null;
        _hovered = false;
        _autoClose?.Dispose();
        _autoClose = null;
        _deferredClose = null;
        CloseWindow();
        Changed?.Invoke();
    }

    /// <summary>The main window was shown or hidden: the card follows (into it, or out to the corner window).</summary>
    public void Rehost()
    {
        if (!IsShown) return;
        Place();
        Changed?.Invoke();
    }

    internal void Act(UpdateCardAction action) => Acted?.Invoke(action);

    /// <summary>The pointer entered or left the card.</summary>
    internal void Hover(bool over)
    {
        _hovered = over;
        if (over || _deferredClose is not { } model || _model?.Kind != model.Kind) return;
        ScheduleAutoClose(model, model.AutoClose is { } auto && auto < HoverGraceLifetime ? auto : HoverGraceLifetime);
    }

    private void ScheduleAutoClose(UpdateCardModel model, TimeSpan? grace = null)
    {
        _autoClose?.Dispose();
        _autoClose = null;
        _deferredClose = null;
        var after = grace ?? model.AutoClose ?? (model.Kind == UpdateCardKind.Available ? CornerOfferLifetime : null);
        if (after is not { } delay) return;
        _autoClose = UiThread.After(delay, () =>
        {
            _autoClose = null;
            if (_model?.Kind != model.Kind) return;
            // An unanswered offer closes only from the corner window; in the main window it waits for the user.
            if (model.AutoClose is null && InWindow == true) return;
            // Do not snatch the card away while the user is hovering / scrolling the release notes.
            if (_hovered)
            {
                _deferredClose = model;
                return;
            }
            Hide();
        });
    }

    private void Place()
    {
        var inWindow = _visibleMain() is not null;
        if (InWindow != inWindow) _hovered = false;
        InWindow = inWindow;
        if (inWindow) CloseWindow();
        // The card's own margin (Gap) is the distance from the screen's edges.
        else _window ??= CardWindow.Show(new UpdateNoticeCard { Notice = this, Corner = true }, null, activate: false, (area, size) => CardWindow.BottomRight(area, size));
    }

    private void CloseWindow()
    {
        var window = _window;
        _window = null;
        window?.Close();
    }
}

/// <summary>The card in the main window's bottom-right corner while the notice is there; one per main window, after its overlays.</summary>
public sealed partial class UpdateNoticeLayer : View
{
    /// <summary>The notice.</summary>
    public UpdateNotice Notice { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        var notice = Notice;
        notice.Changed += Refresh;
        OnDetach(() => notice.Changed -= Refresh);
    }

    /// <inheritdoc />
    protected override Node Render() => Notice.InWindow != true ? new Fragment() : new Portal
    {
        ZOrder = OverlayZOrder.Toast,
        // Above sheets and dialogs (issue #41); only the card takes clicks.
        Children = [new Div { Class = "pointer-events-none fixed bottom-4 right-4 z-[96] max-w-[calc(100vw-2rem)]", Children = [new Div { Class = "pointer-events-auto", Children = [new UpdateNoticeCard { Notice = Notice }] }] }],
    };
}

/// <summary>The notice's card, in either place.</summary>
public sealed partial class UpdateNoticeCard : View
{
    /// <summary>The notice.</summary>
    public UpdateNotice Notice { get; set; } = null!;

    /// <summary>Alone in the corner window: the gap to the screen's edges is part of it.</summary>
    public bool Corner { get; set; }

    /// <inheritdoc />
    protected override void Attached()
    {
        var notice = Notice;
        notice.Changed += Refresh;
        OnDetach(() => notice.Changed -= Refresh);
    }

    /// <inheritdoc />
    protected override Node Render() => Notice.Model is not { } model ? new Fragment() : new Div
    {
        Class = Corner ? "w-max p-4" : null,
        OnPointerEnter = _ => Notice.Hover(true),
        OnPointerLeave = _ => Notice.Hover(false),
        Children = [new UpdateCardView { Model = model, Acted = Notice.Act }],
    };
}
