namespace Astra.Desktop.Platform;

/// <summary>Runs an action on the UI thread every <paramref name="interval"/> while started.</summary>
internal sealed class UiTimer(TimeSpan interval, Action tick) : IDisposable
{
    private IDisposable? _next;

    /// <summary>Starts, or starts counting from now.</summary>
    public void Start()
    {
        Stop();
        Arm();
    }

    public void Stop()
    {
        _next?.Dispose();
        _next = null;
    }

    public void Dispose() => Stop();

    private void Arm() => _next = UiThread.After(interval, () =>
    {
        // Armed first: the tick may stop the timer.
        Arm();
        tick();
    });
}
