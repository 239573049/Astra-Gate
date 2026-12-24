using Astra.Desktop.Core.Api;
using AwAUI.Threading;

namespace Astra.Desktop.Platform;

/// <summary>
/// The UI thread for code that has no component at hand: the query layer's marshalling (<see cref="IUiDispatcher"/>), timers' continuations and
/// platform callbacks. The app (and the test host) sets <see cref="Dispatcher"/> once the window system runs.
/// </summary>
public sealed class UiThread : IUiDispatcher
{
    /// <summary>The shared instance.</summary>
    public static readonly UiThread Instance = new();

    /// <summary>AwAUI's dispatcher of the thread that owns the windows.</summary>
    public static IDispatcher? Dispatcher { get; set; }

    /// <summary>Whether this is the UI thread (true while there is no window system yet: everything runs on the starting thread).</summary>
    public static bool IsCurrent => Dispatcher?.CheckAccess() ?? true;

    /// <summary>Runs <paramref name="action"/> later on the UI thread, in posting order.</summary>
    public static void Post(Action action)
    {
        if (Dispatcher is { } dispatcher) dispatcher.Post(action);
        else action();
    }

    /// <summary>Runs <paramref name="work"/> on the UI thread and completes with its result.</summary>
    public static Task<T> InvokeAsync<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try { done.SetResult(await work()); }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread after <paramref name="delay"/>; dispose to cancel.</summary>
    public static IDisposable After(TimeSpan delay, Action action)
    {
        var cancel = new CancellationTokenSource();
        _ = Task.Delay(delay, cancel.Token).ContinueWith(
            _ => Post(() => { if (!cancel.IsCancellationRequested) action(); }),
            CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        return new Cancellation(cancel);
    }

    /// <inheritdoc />
    void IUiDispatcher.Post(Action action) => Post(action);

    private sealed class Cancellation(CancellationTokenSource source) : IDisposable
    {
        public void Dispose() => source.Cancel();
    }
}

/// <summary>
/// Makes <c>await</c> in event handlers come back to the UI thread: AwAUI installs no synchronization context of its own on the desktop, and the
/// view models (shared with the Avalonia client) rely on one.
/// </summary>
public sealed class UiSynchronizationContext(IDispatcher dispatcher) : SynchronizationContext
{
    /// <inheritdoc />
    public override void Post(SendOrPostCallback d, object? state) => dispatcher.Post(() => d(state));

    /// <inheritdoc />
    public override void Send(SendOrPostCallback d, object? state)
    {
        if (dispatcher.CheckAccess())
        {
            d(state);
            return;
        }
        using var done = new ManualResetEventSlim();
        dispatcher.Post(() =>
        {
            try { d(state); }
            finally { done.Set(); }
        });
        done.Wait();
    }

    /// <inheritdoc />
    public override SynchronizationContext CreateCopy() => new UiSynchronizationContext(dispatcher);
}
