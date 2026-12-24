using Astra.Api.Contracts;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Shell;
using AwAUI.Imaging;
using AwAUI.Platform;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// One run's result (web <c>TestResultPanel</c>): retest, a tooltip on the metrics, the status and HTTP code; the four timings; and the reply card with
/// preview / raw / headers views, a copy button and a scrolling body.
/// </summary>
internal sealed partial class TestResultPanel : View
{
    private const string Preview = "preview", Raw = "raw", Headers = "headers";
    private string _view = Preview;

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>The run; null = nothing tested yet.</summary>
    public TestRun? Run { get; set; }

    /// <summary>Runs the test again; null hides the button (a batch result).</summary>
    public Action? Retest { get; set; }

    /// <summary>The status line: a dot and its text.</summary>
    public static Node Status(TestRun? run) => Ui.Row(6,
        Ui.Dot(run?.Status switch
        {
            RunStatus.Success => Tone.Green,
            RunStatus.Failed => Tone.Red,
            RunStatus.Running => Tone.Orange,
            RunStatus.Queued or RunStatus.Cancelled or null => Tone.Neutral,
            _ => throw new ArgumentOutOfRangeException(nameof(run)),
        }),
        Ui.Text(Loc.T(ProviderTestSession.StatusKey(run)), 12, Ink.Secondary));

    protected override Node Render()
    {
        var run = Run;
        return Ui.Stack(16,
            new Div
            {
                Class = "flex flex-row flex-wrap items-center justify-end gap-2",
                Children =
                [
                    Retest is { } retest && run is not null && run.Status != RunStatus.Running ? Ui.Button(Loc.T("providers.testDialog.retest"), retest, icon: LucideIconKind.FlaskConical) : null,
                    Ui.Tip(Loc.T("providers.testDialog.metricsHelp"), Ui.Icon(LucideIconKind.CircleHelp, 16, Ink.Muted)),
                    Status(run),
                    run?.HttpStatus is { } code and not 0 ? Ui.Badge("HTTP " + code) : null,
                ],
            },
            new Div
            {
                Class = "grid grid-cols-4 gap-px overflow-hidden rounded-lg border border-border bg-border",
                Children =
                [
                    Metric("providers.testDialog.metrics.http", run?.HttpMs), Metric("providers.testDialog.metrics.firstWait", run?.FirstWait),
                    Metric("providers.testDialog.metrics.ttft", run?.TtftMs), Metric("providers.testDialog.metrics.total", run?.TotalMs),
                ],
            },
            Ui.Card(Ui.Stack(0,
                Ui.Pad(Ui.Split(
                    Ui.Text(Loc.T("providers.testDialog.reply"), 12, weight: Weight.Medium),
                    Ui.Row(8,
                        Ui.Segmented([(Preview, Loc.T("providers.testDialog.preview")), (Raw, Loc.T("providers.testDialog.raw")), (Headers, Loc.T("providers.testDialog.headers"))], _view,
                            v => { _view = v; Refresh(); }, Loc.T("providers.testDialog.reply")),
                        Ui.CopyButton(Copied(run), variant: ButtonVariant.Secondary, tip: Loc.T("common.copy")))), 16, 10),
                Ui.Divider(),
                new Div { Class = "h-[360px] min-w-0 overflow-y-auto px-4 py-3", Children = [Content(run)] })));
    }

    // web: the surface at 78 % over the border color that draws the hairlines between the cells
    private static Node Metric(string key, double? value) => new Div
    {
        Class = "min-w-0 bg-surface/[0.78] px-4 py-3",
        Children = [Ui.Stack(4, Ui.Text(Loc.T(key), 11, Ink.Muted), Ui.Text(ProviderTestSession.FormatMs(value), 15, mono: true))],
    };

    private string Copied(TestRun? run) => _view switch
    {
        Raw => run?.Raw ?? "",
        Headers => string.Join("\n", (run?.Headers ?? []).Select(h => $"{h.Key}: {h.Value}")),
        _ => run?.Text ?? "",
    };

    private Node Content(TestRun? run) => _view switch
    {
        Headers => run?.Headers is { Count: > 0 } headers
            ? Ui.Divided(headers.Select((h, i) => new Div
            {
                Key = i,
                Class = "grid grid-cols-[220px_1fr] gap-4 py-1.5 [&>*]:min-w-0",
                Children = [Ui.Text(h.Key, 11, Ink.Secondary, mono: true), Ui.Selectable(h.Value, 11, mono: true, cls: "break-all")],
            }))
            : Ui.Text(Loc.T("providers.testDialog.headersEmpty"), 12, Ink.Muted),
        Raw => run?.Raw is { Length: > 0 } raw
            ? Ui.Stack(8,
                ProviderUi.Hint(Loc.T("providers.testDialog.rawNote") + (run.ContentType is { } type ? " · " + type : "")),
                Words(raw, 11),
                run.RawTruncated ? ProviderUi.Hint(Loc.T("providers.testDialog.rawTruncated"), Ink.Warning) : null)
            : Placeholder(run),
        _ => Reply(run),
    };

    private Node Reply(TestRun? run)
    {
        if (run?.Error is { Length: > 0 } error)
            return Ui.Stack(12, Ui.Alert(AlertTone.Danger, Loc.T("providers.testDialog.status.failed"), error), new KeyAlternativeHint { Context = Context, Api = Api, Provider = Provider, HttpStatus = run.HttpStatus });
        if (run is not null && (run.Text.Length > 0 || run.Reasoning.Length > 0 || run.Images is { Count: > 0 }))
            return Ui.Stack(12,
            [
                // the upstream's own words: never restored through the privacy guard's placeholder map
                run.Reasoning.Length == 0 ? null : new Div
                {
                    Class = "rounded-md border border-border bg-surface-muted p-3",
                    Children = [Ui.Stack(4, Ui.Text(Loc.T("providers.testDialog.reasoning"), 11, Ink.Muted), Words(run.Reasoning, 11))],
                },
                run.Text.Length == 0 ? null : Words(run.Text, 12),
                .. (run.Images ?? []).Select((picture, i) => new TestPictureView { Key = i, Picture = picture, Number = i + 1 }),
            ]);
        return run?.Status == RunStatus.Success ? Ui.Text(Loc.T("providers.testDialog.noText"), 12, Ink.Muted) : Placeholder(run);
    }

    private static Node Words(string text, double size) => Ui.Selectable(text, size, mono: true, cls: "leading-[1.65] whitespace-pre-wrap break-words");

    private static Node Placeholder(TestRun? run) => new Div
    {
        Class = "flex h-full flex-col items-center justify-center gap-2 text-center",
        Children = run?.Status is RunStatus.Running or RunStatus.Queued
            ? [Ui.Text(Loc.T(ProviderTestSession.StatusKey(run)), 12, Ink.Muted)]
            : [Ui.Icon(LucideIconKind.Activity, 24, Ink.Muted), Ui.Text(Loc.T("providers.testDialog.emptyTitle"), 13), Ui.Text(Loc.T("providers.testDialog.emptyDetail"), 11, Ink.Muted, wrap: true, cls: "max-w-80")],
    };
}

/// <summary>One picture of an image test, with a link to save it (one that cannot be decoded here is only offered for saving).</summary>
internal sealed partial class TestPictureView : View
{
    private TestPicture? _decoded;
    private ImageSource? _source;

    public TestPicture Picture { get; set; } = null!;

    /// <summary>Its place among the run's pictures, from 1.</summary>
    public int Number { get; set; }

    protected override Node Render()
    {
        if (!ReferenceEquals(_decoded, Picture)) (_decoded, _source) = (Picture, Decode(Picture.Bytes));
        var alt = Loc.T("providers.testDialog.imageAlt", ("n", Number));
        return Ui.Stack(6,
            _source is null
                ? Ui.Text(alt, 11, Ink.Muted)
                : new Div { Class = "w-fit max-w-full overflow-hidden rounded-md border border-border", Children = [new Image { Source = _source, Alt = alt, Class = "block max-h-[420px] max-w-full object-contain" }] },
            Ui.Row(0, Ui.Link(Loc.T("providers.testDialog.imageSave"), () => _ = SaveAsync(), 11)));
    }

    private static ImageSource? Decode(byte[] bytes)
    {
        try { return ImageSource.FromBitmap(ImageDecoder.Decode(bytes)); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException) { return null; }
    }

    private async Task SaveAsync()
    {
        var extension = Picture.Mime switch { "image/jpeg" => "jpg", "image/webp" => "webp", _ => "png" };
        var bytes = Picture.Bytes;
        if (await Platform.Files.SaveFileAsync(new FilePickerOptions { SuggestedFileName = $"astra-test-{Number}.{extension}", DefaultExtension = extension }) is not { } file) return;
        await using var output = await file.OpenWriteAsync();
        await output.WriteAsync(bytes);
    }
}
