namespace Astra.Desktop.Components.Kit;

/// <summary>A status dot (web <c>Dot</c>: 8px, success / warning / danger / muted) that can pulse for a live state.</summary>
public sealed partial class StatusDot : Component
{
    /// <summary>The color.</summary>
    public Tone Tone { get; set; }

    /// <summary>Pulse while true (live / starting states).</summary>
    public bool IsPulsing { get; set; }

    /// <inheritdoc />
    protected override Node Build() => new Div { Class = Cx(Ui.Join("size-2 shrink-0 rounded-pill", Tone.FillClass()), ("kit-pulse", IsPulsing)) };
}

/// <summary>A key cap for a shortcut ("⌘K"): monospace 11px in the secondary text color inside a 1px border.</summary>
public sealed partial class Kbd : Component
{
    /// <summary>The key or shortcut shown.</summary>
    public string Text { get; set; } = "";

    /// <inheritdoc />
    protected override Node Build() => new Div
    {
        Class = "inline-flex h-5 min-w-5 shrink-0 items-center justify-center rounded-[5px] border border-border px-[5px] font-mono text-[11px] text-secondary",
        Children = [Text],
    };
}
