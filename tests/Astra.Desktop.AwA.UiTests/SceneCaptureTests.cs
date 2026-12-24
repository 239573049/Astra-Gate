namespace Astra.Desktop.UiTests;

public class SceneCaptureTests
{
    /// <summary>Output folder: <c>ASTRA_VISUAL_OUT</c>, else <c>&lt;repo&gt;/artifacts/visual/awa</c>.</summary>
    public static string OutDir { get; } = Environment.GetEnvironmentVariable("ASTRA_VISUAL_OUT") ?? Path.Combine(RepoRoot(), "artifacts", "visual", "awa");

    private static double Scale { get; } = double.TryParse(Environment.GetEnvironmentVariable("ASTRA_VISUAL_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 1;

    /// <summary>Every registered scene x light/dark; <c>ASTRA_VISUAL_SCENE</c> (comma separated names or page prefixes) narrows it.</summary>
    public static IEnumerable<object[]> Cases()
    {
        var only = (Environment.GetEnvironmentVariable("ASTRA_VISUAL_SCENE") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var name in Scenes.All.Keys.Order(StringComparer.Ordinal))
        {
            if (only.Length > 0 && !only.Any(o => name == o || name.StartsWith(o + "__", StringComparison.Ordinal))) continue;
            foreach (var theme in new[] { "light", "dark" }) yield return [name, theme];
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Scene_renders(string scene, string theme)
    {
        using var host = new TestHost(scale: Scale, dark: theme == "dark");
        var built = Scenes.All[scene]();
        try
        {
            host.Mount(built.View);
            if (built.Settled is { } settled) host.Await(settled());
            host.Advance(1500);
            if (built.Prepare is { } prepare)
            {
                prepare(host);
                if (built.Settled is { } again) host.Await(again());
                host.Advance(1000);
            }
            var path = Path.Combine(OutDir, $"{scene}__{theme}.png");
            host.SavePng(path);
            Assert.True(new FileInfo(path).Length > 2000, $"{path} is empty");
            Assert.Empty(host.Diagnostics);
        }
        finally
        {
            built.TearDown?.Invoke();
        }
    }

    [Fact]
    public void Scene_names_are_page_and_state() => Assert.All(Scenes.All.Keys, name => Assert.Matches("^[a-z0-9-]+__[a-z0-9-]+$", name));

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Astra.sln"))) return dir.FullName;
        return Directory.GetCurrentDirectory();
    }
}
