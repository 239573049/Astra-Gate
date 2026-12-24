using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Tray;
using Astra.Desktop.Platform;

namespace Astra.Desktop.Components.Tray;

/// <summary>
/// Drives a <see cref="TrayPanelView"/> (web pages/TrayPanelPage.tsx for the popup, the preview half of components/tray/TraySettings.tsx):
/// keeps the tray host's prefs and service state and the <see cref="TrayDataService"/>'s data as its <see cref="Input"/>, announces every change and
/// every 30 s (relative times), and turns the panel's buttons into tray commands. The popup flavor follows the panel's visibility: each opening
/// refreshes the numbers and starts on the overview, and only a visible panel polls everything. Runs on the UI thread.
/// </summary>
public sealed class TrayPanelPresenter : IDisposable
{
    private static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(30);

    private readonly TrayDataService _data;
    private readonly ITrayHost? _tray;
    private readonly IClock _clock;
    private readonly IFeedback? _feedback;
    private readonly Func<string, Task>? _copy;
    private readonly Func<IReadOnlyList<ContextMenuItem>, Task<string?>>? _contextMenu;
    private readonly Func<TrayCommand, bool>? _intercept;
    private IDisposable _tick;
    private TrayPrefs _prefs;
    private TrayPanelState _state;
    private bool _visible;
    private bool _changeQueued;
    private bool _disposed;

    /// <summary>The popup: prefs, state and visibility come from <paramref name="tray"/>; commands go back to it.</summary>
    /// <param name="data">The panel's data.</param>
    /// <param name="tray">The tray.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="feedback">Toasts in the panel.</param>
    /// <param name="copy">Puts text on the clipboard.</param>
    /// <param name="contextMenu">Shows a menu and answers with the picked id.</param>
    /// <param name="intercept">Handles a command itself (true) instead of the tray.</param>
    public static TrayPanelPresenter ForPopup(TrayDataService data, ITrayHost tray, IClock clock, IFeedback feedback, Func<string, Task> copy,
        Func<IReadOnlyList<ContextMenuItem>, Task<string?>> contextMenu, Func<TrayCommand, bool>? intercept = null)
    {
        var p = new TrayPanelPresenter(data, tray, clock, TrayPrefs.Default, new TrayPanelState(false, null, null, false, null), feedback, copy, contextMenu, intercept);
        _ = p.LoadAsync();
        return p;
    }

    /// <summary>The Settings preview: fixed prefs and state (the tab makes a new preview when they change), always "on screen", inert buttons.</summary>
    public static TrayPanelPresenter ForPreview(TrayDataService data, IClock clock, TrayPrefs prefs, TrayPanelState state)
    {
        var p = new TrayPanelPresenter(data, null, clock, prefs, state, null, null, null, null);
        p.Configure();
        return p;
    }

    private TrayPanelPresenter(TrayDataService data, ITrayHost? tray, IClock clock, TrayPrefs prefs, TrayPanelState state, IFeedback? feedback,
        Func<string, Task>? copy, Func<IReadOnlyList<ContextMenuItem>, Task<string?>>? contextMenu, Func<TrayCommand, bool>? intercept)
    {
        _data = data;
        _tray = tray;
        _clock = clock;
        _prefs = prefs;
        _state = state;
        _feedback = feedback;
        _copy = copy;
        _contextMenu = contextMenu;
        _intercept = intercept;
        _data.Changed += QueueChange;
        Loc.LanguageChanged += QueueChange;
        if (_tray is not null)
        {
            _tray.PrefsChanged += OnPrefs;
            _tray.StateChanged += OnState;
            _tray.VisibilityChanged += OnVisibility;
        }
        _tick = UiThread.After(TickEvery, Tick);
    }

    /// <summary>What the panel shows changed.</summary>
    public event Action? Changed;

    /// <summary>What the panel shows now.</summary>
    public TrayPanelInput Input => new(_prefs, _state, _data.Snapshot(), _clock.Now, LocalTime.ZoneOf(_clock));

    /// <summary>The selected tab.</summary>
    public TrayTab Tab { get; private set; }

    /// <summary>The panel wants this height.</summary>
    public Action<double>? HeightChanged { get; set; }

    /// <summary>Whether the panel is the popup (its buttons act) or the preview.</summary>
    public bool IsPopup => _tray is not null;

    /// <summary>Opens <paramref name="tab"/>.</summary>
    public void Select(TrayTab tab)
    {
        Tab = tab;
        Changed?.Invoke();
    }

    /// <summary>A button of the panel.</summary>
    public void Run(TrayCommand command)
    {
        if (_tray is null || _intercept?.Invoke(command) == true) return;
        _ = _tray.CommandAsync(command);
    }

    /// <summary>Refetches the numbers.</summary>
    public void Refresh() => _data.Refresh();

    /// <summary>The copy-address button.</summary>
    public async Task CopyAsync()
    {
        if (_copy is null || TrayPanelLogic.CopyText(_data.Snapshot().Settings) is not { } text) return;
        await _copy(text);
        _feedback?.Success(Loc.T("common.copied"));
    }

    /// <summary>A client's row: a menu of providers, then the switch.</summary>
    public async Task SwitchAsync(ClientInfoDto client)
    {
        var providers = _data.Snapshot().Providers;
        if (_contextMenu is null || providers.Count == 0) return;
        var picked = await _contextMenu(TrayPanelLogic.SwitchMenu(providers, client, name => Loc.T("tray.disabledProvider", ("name", name))));
        if (picked is null || picked == client.ProviderId) return;
        try
        {
            await _data.SetBindingAsync(client.Kind, picked);
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            _feedback?.Error(e.Message);
        }
    }

    private async Task LoadAsync()
    {
        var prefs = await _tray!.GetPrefsAsync();
        var state = await _tray.GetStateAsync();
        UiThread.Post(() =>
        {
            _prefs = prefs;
            _state = state;
            Configure();
            QueueChange();
        });
    }

    // "Updated 3 minutes ago" and reset times stay current while the panel is open (useTick).
    private void Tick()
    {
        if (_disposed) return;
        QueueChange();
        _tick = UiThread.After(TickEvery, Tick);
    }

    private void OnPrefs(TrayPrefs prefs) => UiThread.Post(() =>
    {
        _prefs = prefs;
        Configure();
        QueueChange();
    });

    private void OnState(TrayPanelState state) => UiThread.Post(() =>
    {
        var cameUp = state.Running && !_state.Running;
        _state = state;
        Configure();
        // The service came (back) up: refetch right away instead of waiting for the next poll.
        if (cameUp) _data.Refresh();
        QueueChange();
    });

    private void OnVisibility(bool visible) => UiThread.Post(() =>
    {
        _visible = visible;
        if (visible)
        {
            // Every opening starts on the overview with fresh numbers.
            Tab = TrayTab.Overview;
            _data.Refresh();
        }
        Configure();
        QueueChange();
    });

    private void Configure()
    {
        if (_disposed) return;
        // The popup service also feeds the menu-bar title, so it keeps the title's queries polling while hidden (background).
        _data.Configure(new TrayDataOptions(_prefs, _state.Running, Background: IsPopup, Live: !IsPopup || _visible));
    }

    private void QueueChange()
    {
        if (_changeQueued || _disposed) return;
        _changeQueued = true;
        UiThread.Post(() =>
        {
            _changeQueued = false;
            if (!_disposed) Changed?.Invoke();
        });
    }

    /// <summary>Stops listening and polling (the data service is the caller's).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tick.Dispose();
        _data.Changed -= QueueChange;
        Loc.LanguageChanged -= QueueChange;
        if (_tray is not null)
        {
            _tray.PrefsChanged -= OnPrefs;
            _tray.StateChanged -= OnState;
            _tray.VisibilityChanged -= OnVisibility;
        }
    }
}

/// <summary>The panel a <see cref="TrayPanelPresenter"/> drives: the popup window's content, and the inside of the Settings preview.</summary>
public sealed partial class TrayPanel : View
{
    /// <summary>What drives the panel.</summary>
    public TrayPanelPresenter Presenter { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        var presenter = Presenter;
        presenter.Changed += Refresh;
        OnDetach(() => presenter.Changed -= Refresh);
    }

    /// <inheritdoc />
    protected override Node Render() => new TrayPanelView
    {
        Input = Presenter.Input,
        Tab = Presenter.Tab,
        TabChanged = Presenter.Select,
        Preview = !Presenter.IsPopup,
        Command = Presenter.Run,
        RefreshRequested = Presenter.Refresh,
        CopyAddress = () => _ = Presenter.CopyAsync(),
        SwitchClient = Presenter.IsPopup ? c => _ = Presenter.SwitchAsync(c) : null,
        HeightChanged = Presenter.HeightChanged,
    };
}
