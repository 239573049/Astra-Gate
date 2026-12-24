namespace Astra.Desktop.UiTests;

/// <summary>The hook <see cref="FixtureSet"/> reports itself to; this harness records nothing.</summary>
internal static class VisualRecorder
{
    internal static void Track(FixtureSet set) => _ = set;
}
