using AwAUI;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;

namespace Astra.Desktop.Platform;

/// <summary>Lays out and paints a view without a window (the smoke run), reporting what AwAUI complains about.</summary>
internal sealed class SmokeRoot : IDisposable
{
    private static DefaultTextEngine? _text;
    private readonly RenderPipeline _pipeline;

    /// <param name="content">The view.</param>
    /// <param name="problem">Takes each error.</param>
    public SmokeRoot(Node content, Action<string> problem)
    {
        _text ??= CreateText();
        _pipeline = new RenderPipeline(_text) { IncludeAppStyleSheets = true };
        _pipeline.SetViewport(new Size(1280, 820), 1);
        Root = new UIRoot { Pipeline = _pipeline };
        Root.Diagnostic += d =>
        {
            if (d.Severity == DiagnosticSeverity.Error) problem($"{d.Code}: {d.Message}");
        };
        ArcTheme.Attach(Root);
        Root.Mount(content);
        for (var i = 0; i < 5; i++) Root.RunFrame();
    }

    /// <summary>The root.</summary>
    public UIRoot Root { get; }

    /// <summary>Whether anything was painted.</summary>
    public bool HasContent => !_pipeline.Frame.IsEmpty;

    public void Dispose() => Root.Unmount();

    private static DefaultTextEngine CreateText()
    {
        var fonts = SystemFonts.CreateCollection();
        Theme.AppFonts.Register(fonts);
        return new DefaultTextEngine(fonts);
    }
}
