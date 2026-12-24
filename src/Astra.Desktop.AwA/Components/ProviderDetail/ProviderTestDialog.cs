using System.ComponentModel;
using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Shell;
using AwAUI.Platform;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// The provider connection test dialog (web <c>ProviderTestDialog</c>): one model at a time with its configuration on the left and the live result on the
/// right, or a batch (three at a time) with progress, a results table and each result full size. Every test is a real request — it applies the privacy guard,
/// is logged and billed, and is never retried. The state machine is <see cref="ProviderTestSession"/>; closing the dialog clears what ran, and is refused
/// while a test runs.
/// </summary>
public sealed partial class ProviderTestDialog : View
{
    private IReadOnlyList<ProviderModelDto>? _models;

    /// <summary>Opens the dialog for a provider over a window (the Providers list's test button).</summary>
    public static Action<Overlays, PageContext, ProviderDto> Opener => (overlays, context, provider) =>
    {
        var api = new ProviderDetailApi(context.Queries, context.Api, provider.Id);
        var session = new ProviderTestSession(provider, api.TestStream, api.AfterTestRun);
        _ = overlays.ShowAsync(() => new ProviderTestDialog { Context = context, Api = api, Session = session });
    };

    /// <summary>The app context.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The provider's queries and writes.</summary>
    public ProviderDetailApi Api { get; set; } = null!;

    /// <summary>The tests' state; its configuration outlives the dialog.</summary>
    public ProviderTestSession Session { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached()
    {
        // raised per streamed delta and from any thread: a refresh is one rebuild per frame
        Session.Changed += Refresh;
        Api.Models.PropertyChanged += OnModels;
        OnDetach(() =>
        {
            Session.Changed -= Refresh;
            Api.Models.PropertyChanged -= OnModels;
            Session.Reset();
        });
        TakeModels();
    }

    private void OnModels(object? sender, PropertyChangedEventArgs e) => TakeModels();

    private void TakeModels()
    {
        if (Api.Models.Data is not { } models || ReferenceEquals(models, _models)) return;
        _models = models;
        Session.SetModels(models);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        _ = Use(Api.Models);
        var s = Session;
        return new Sheet
        {
            Title = Loc.T("providers.testDialog.title", ("name", s.Provider.Name)),
            Description = Loc.T("providers.testDialog.subtitle"),
            Width = 1040,
            Dismissible = !s.Busy,
            Body = Ui.Stack(16,
                Ui.Split(
                    BrandIcon.Provider(s.Provider.Name, s.Provider.Icon, 32),
                    Ui.Segmented([("single", Loc.T("providers.testDialog.modeSingle")), ("batch", Loc.T("providers.testDialog.modeBatch"))], s.BatchMode ? "batch" : "single",
                        v => { s.SetMode(v == "batch"); Refresh(); }, Loc.T("providers.testDialog.config"))),
                !s.BatchMode ? Single() : s.Detail is { } detail ? Detail(detail) : new BatchList { Key = "batch", Session = s, Opened = Refresh }),
            FooterLeading = Ui.Text(Loc.T("providers.testDialog.realRequest"), 11, Ink.Muted),
            Footer = [DetailUi.Button(Loc.T("common.close"), () => CloseSheet(), icon: LucideIconKind.X, enabled: !s.Busy), Primary()],
        };
    }

    private Node Primary()
    {
        var s = Session;
        if (s.Busy) return DetailUi.Button(Loc.T(s.BatchMode ? "providers.testDialog.stopRest" : "providers.testDialog.stop"), s.BatchMode ? s.StopBatch : s.StopSingle, ButtonVariant.Primary, LucideIconKind.Square);
        return s.BatchMode
            ? DetailUi.Button(Loc.T("providers.testDialog.testN", ("count", s.Selected.Count)), () => _ = s.StartBatchAsync([.. s.Selected]), ButtonVariant.Primary, LucideIconKind.FlaskConical, s.Selected.Count > 0)
            : DetailUi.Button(Loc.T(s.Single is null ? "providers.testDialog.start" : "providers.testDialog.retest"), () => _ = s.StartSingleAsync(), ButtonVariant.Primary, LucideIconKind.FlaskConical, s.Model.Trim().Length > 0);
    }

    private Node Single()
    {
        var s = Session;
        return new Div
        {
            Key = "single",
            Class = "grid grid-cols-[300px_1fr] gap-6 [&>*]:min-w-0",
            Children =
            [
                new Div
                {
                    Class = "flex flex-col justify-between gap-4 border-r border-border pr-6",
                    Children =
                    [
                        Ui.Stack(16,
                            Ui.Text(Loc.T("providers.testDialog.config"), 13, weight: Weight.Medium),
                            ProviderUi.Labeled(Loc.T("providers.testDialog.model"), new ModelPicker { Models = s.Known, Value = s.Model, Changed = id => { s.PickModel(id); Refresh(); } }),
                            new TestConfigFields { Session = s, Protocol = s.Protocol, Changed = Refresh }),
                        ProviderUi.Hint(Loc.T("providers.testDialog.savedCredentials")),
                    ],
                },
                new TestResultPanel { Context = Context, Api = Api, Provider = s.Provider, Run = s.Single, Retest = () => _ = s.StartSingleAsync() },
            ],
        };
    }

    private Node Detail(string id) => new Div
    {
        Key = "detail",
        Children =
        [
            Ui.Stack(16,
                Ui.Row(12, Ui.IconButton(LucideIconKind.ArrowLeft, Loc.T("common.back"), () => { Session.Detail = null; Refresh(); }, size: ControlSize.Medium), Ui.Text(id, 13, mono: true)),
                new TestResultPanel { Key = id, Context = Context, Api = Api, Provider = Session.Provider, Run = Session.Batch.GetValueOrDefault(id) }),
        ],
    };
}

/// <summary>
/// The configuration shared by both modes (web <c>ConfigFields</c>): the protocol and what it takes. In a batch every model picks its own interface, so
/// "OpenAI Images" is not a protocol to choose there; the image settings show when the list holds an image model.
/// </summary>
internal sealed partial class TestConfigFields : View
{
    // What the server sends for an Images API test without a prompt (ProviderProbe.DefaultImageTestPrompt / DefaultImageEditPrompt).
    private const string ImagePrompt = "A small red circle on a white background.";
    private const string ImageEditPrompt = "Change the red circle to blue. Keep everything else the same.";
    private string? _pictureError;

    public ProviderTestSession Session { get; set; } = null!;

    /// <summary>The session's protocol: another one (a picked image model) shows other fields.</summary>
    public string? Protocol { get; set; }

    /// <summary>The configuration of a batch.</summary>
    public bool Batch { get; set; }

    /// <summary>Told after a change that others may show.</summary>
    public Action? Changed { get; set; }

    protected override Node Render()
    {
        var s = Session;
        var images = !Batch && s.IsImages;
        return Ui.Stack(16,
            ProviderUi.Labeled(Loc.T("providers.testDialog.protocol"), DetailUi.Choice(
                    s.Protocols.Where(p => !Batch || p != ProviderTestSession.ImagesProtocol).Select(p => (p, ProviderProtocols.Name(p))),
                    Batch && s.IsImages ? ProviderTestSession.PreferredProtocol(s.Provider) : s.Protocol, v => Set(() => s.Protocol = v), Loc.T("providers.testDialog.protocol")),
                Batch && s.HasImageModels ? Loc.T("providers.testDialog.batchAutoHint") : null),
            images ? null : Chat(),
            Batch && s.HasImageModels ? Ui.Text(Loc.T("providers.testDialog.imageSection"), 12, weight: Weight.Medium) : null,
            images || (Batch && s.HasImageModels) ? Images() : null,
            ProviderUi.Labeled(Loc.T("providers.testDialog.prompt"),
                Ui.Area(s.Prompt, v => s.Prompt = v, 4, Loc.T("providers.testDialog.prompt"), !images ? "Reply with OK." : s.ImageOperation == ProviderTestSession.Edit ? ImageEditPrompt : ImagePrompt, height: 110),
                Loc.T("providers.testDialog.promptHint")));
    }

    private void Set(Action change)
    {
        change();
        Refresh();
        Changed?.Invoke();
    }

    private Node Chat() => Ui.Stack(16,
        Ui.Split(Ui.Text(Loc.T("providers.testDialog.stream"), 12, Ink.Secondary), Ui.Toggle(Session.Stream, on => Set(() => Session.Stream = on), Loc.T("providers.testDialog.stream"))),
        ProviderUi.Labeled(Loc.T("providers.testDialog.maxTokens"), Ui.Number(Session.MaxTokens, v => Session.SetMaxTokens(v), null, Loc.T("providers.testDialog.maxTokens"), integer: true, min: 1, max: ProviderTestSession.MaxTokensLimit,
            placeholder: ProviderTestSession.DefaultMaxTokens.ToString(CultureInfo.InvariantCulture), size: ControlSize.Medium)));

    private Node Images()
    {
        var s = Session;
        var edit = s.ImageOperation == ProviderTestSession.Edit;
        IEnumerable<(string, string)> Values(string[] values) => values.Select(x => (x, x)).Prepend((ProviderTestSession.DefaultChoice, Loc.T("providers.testDialog.imageDefault")));
        return Ui.Stack(16,
            ProviderUi.Labeled(Loc.T("providers.testDialog.imageOperation"),
                Ui.Row(0, Ui.Segmented([(ProviderTestSession.Generate, Loc.T("providers.testDialog.imageGenerate")), (ProviderTestSession.Edit, Loc.T("providers.testDialog.imageEdit"))], s.ImageOperation,
                    v => Set(() => s.ImageOperation = v), Loc.T("providers.testDialog.imageOperation"))),
                edit ? Loc.T("providers.testDialog.imageEditHint") : null),
            edit ? Picture() : null,
            ProviderUi.Labeled(Loc.T("providers.testDialog.imageSize"), DetailUi.Choice(Values(ProviderTestSession.ImageSizes), s.ImageSize, v => Set(() => s.ImageSize = v), Loc.T("providers.testDialog.imageSize"))),
            ProviderUi.Labeled(Loc.T("providers.testDialog.imageQuality"), DetailUi.Choice(Values(ProviderTestSession.ImageQualities), s.ImageQuality, v => Set(() => s.ImageQuality = v), Loc.T("providers.testDialog.imageQuality"))),
            ProviderUi.Labeled(Loc.T("providers.testDialog.imageCount"), Ui.Number(s.ImageCount, v => s.SetImageCount(v), null, Loc.T("providers.testDialog.imageCount"), integer: true, min: 1, max: ProviderTestSession.MaxImages, placeholder: "1", size: ControlSize.Medium)));
    }

    // The picture an edit test uploads: the built-in red circle until one is picked from disk (PNG / JPEG / WebP, up to 4 MB).
    private Node Picture()
    {
        var picked = Session.ImageInput;
        return ProviderUi.Labeled(Loc.T("providers.testDialog.imageInput"), Ui.Stack(6,
            Ui.Row(12,
                Ui.Stack(2,
                    Ui.Text(picked?.Name ?? Loc.T("providers.testDialog.imageInputDefault"), 12),
                    Ui.Text(picked is { } p ? $"{(p.Bytes.Length / 1024.0).ToString(p.Bytes.Length < 10 * 1024 ? "0.0" : "0", CultureInfo.InvariantCulture)} KB" : Loc.T("providers.testDialog.imageInputLimits"), 11, Ink.Muted)),
                Ui.AsyncButton(Loc.T("providers.testDialog.imageInputPick"), PickAsync, icon: LucideIconKind.Upload),
                picked is null ? null : Ui.Button(Loc.T("providers.testDialog.imageInputReset"), () => Set(() => { Session.ClearImageInput(); _pictureError = null; }), ButtonVariant.Ghost)),
            _pictureError is null ? null : ProviderUi.Hint(_pictureError, Ink.Danger)));
    }

    private async Task PickAsync()
    {
        var types = new FilePickerFileType("PNG, JPEG, WebP");
        foreach (var pattern in (string[])["*.png", "*.jpg", "*.jpeg", "*.webp"]) types.Patterns.Add(pattern);
        foreach (var id in (string[])["public.png", "public.jpeg", "org.webmproject.webp"]) types.AppleUniformTypeIdentifiers.Add(id);
        var options = new FilePickerOptions { Title = Loc.T("providers.testDialog.imageInput") };
        options.FileTypes.Add(types);
        if (await Platform.Files.OpenFileAsync(options) is not { } file) return;
        string? problem;
        try
        {
            await using var stream = await file.OpenReadAsync();
            // One byte past the limit is enough to tell it is too large without reading the whole file.
            var buffer = new byte[ProviderTestSession.MaxInputBytes + 1];
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
            problem = Session.SetImageInput(file.Name, buffer[..read]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = "providers.testDialog.imageInputUnreadable";
        }
        Set(() => _pictureError = problem is null ? null : Loc.T(problem));
    }
}

/// <summary>The batch mode's configuration in its own small sheet.</summary>
internal sealed partial class BatchConfigSheet : View
{
    public ProviderTestSession Session { get; set; } = null!;

    protected override Node Render() => new Sheet
    {
        Title = Loc.T("providers.testDialog.config"),
        Description = Loc.T("providers.testDialog.savedCredentials"),
        Width = 480,
        Body = new TestConfigFields { Session = Session, Batch = true },
    };
}

/// <summary>The batch (web <c>BatchList</c>): which models to test, then the progress and the results.</summary>
internal sealed partial class BatchList : View
{
    public ProviderTestSession Session { get; set; } = null!;

    /// <summary>One result was asked for (<see cref="ProviderTestSession.Detail"/>).</summary>
    public Action? Opened { get; set; }

    protected override void Attached()
    {
        Session.Changed += Refresh;
        OnDetach(() => Session.Changed -= Refresh);
    }

    protected override Node Render()
    {
        var s = Session;
        return Ui.Stack(12,
            Ui.Row(8,
                Ui.Text(Loc.T("providers.testDialog.selected", ("n", s.Selected.Count), ("total", s.Known.Count)), 12, Ink.Secondary, cls: "shrink-0"),
                Ui.Grow(Ui.TextBox(s.Search, v => { s.Search = v; Refresh(); }, name: Loc.T("providers.testDialog.searchModels"), placeholder: Loc.T("providers.testDialog.searchModels"), size: ControlSize.Medium, icon: LucideIconKind.Search)),
                DetailUi.Button(Loc.T("providers.testDialog.clearSelection"), () => s.SelectAll(false), ButtonVariant.Ghost),
                DetailUi.Button(Loc.T("providers.testDialog.config"), () => _ = Overlays.ShowAsync(() => new BatchConfigSheet { Session = s }), icon: LucideIconKind.FlaskConical)),
            Ui.Card(Models()),
            s.Order.Count == 0 ? null : new Div { Class = "mt-1", Children = [Ui.Stack(16, Progress(), Ui.Card(Results()))] });
    }

    private Node Models()
    {
        var s = Session;
        var visible = s.Visible;
        if (visible.Count == 0 && !s.CanAdd) return Ui.Text(Loc.T("providers.testDialog.noModels"), 12, Ink.Muted, cls: "px-4 py-6 text-center");
        var typed = s.Search.Trim();
        return new Div
        {
            Class = "max-h-[420px] overflow-y-auto",
            Children =
            [
                Ui.Divided(
                [
                    Line("px-4 py-[15px]",
                        new Checkbox
                        {
                            Checked = s.AllSelected == true, Indeterminate = s.AllSelected is null, CheckedChanged = _ => s.SelectAll(s.AllSelected != true),
                            Rest = Ui.Named(Loc.T("providers.testDialog.clearSelection")),
                        },
                        Ui.Text(Loc.T("providers.testDialog.ownFilter"), 11, Ink.Muted)),
                    s.CanAdd ? Line("px-4 py-[17px]", Ui.Icon(LucideIconKind.Plus, 14, Ink.Accent), Ui.Link(Loc.T("providers.testDialog.addModel", ("id", typed)), () => s.AddTyped(typed), cls: "font-mono")) : null,
                    .. visible.Select(id => Line("px-4 py-[17px]", ProviderUi.Tick(s.Selected.Contains(id), on => s.Toggle(id, on), id), ProviderUi.Trimmed(id, Ui.Text(id, 12, mono: true)))),
                ]),
            ],
        };
    }

    private static Node Line(string padding, params Node?[] children) => new Div { Class = Ui.Join("flex min-w-0 flex-row items-center gap-3", padding), Children = [.. children] };

    private Node Progress()
    {
        var s = Session;
        return Ui.Stack(8,
            Ui.Text(s.Busy
                ? Loc.T("providers.testDialog.progress", ("done", s.Done), ("total", s.Order.Count), ("ok", s.Succeeded), ("failed", s.Failed))
                : Loc.T("providers.testDialog.progressDone", ("total", s.Order.Count), ("ok", s.Succeeded), ("failed", s.Failed)), 12, Ink.Secondary),
            new Div
            {
                Class = "h-1 w-full overflow-hidden rounded-full bg-surface-muted",
                Children = [new Div { Class = "h-full rounded-full bg-accent", Style = $"width:{(100.0 * s.Done / s.Order.Count).ToString("0.##", CultureInfo.InvariantCulture)}%" }],
            });
    }

    private Node Results()
    {
        var s = Session;
        string[] titles = ["providers.testDialog.model", "providers.testDialog.statusColumn", "providers.testDialog.metrics.ttft", "providers.testDialog.metrics.total", "providers.testDialog.reply"];
        return Ui.Divided(
        [
            Cells("#header", [.. titles.Select(t => Ui.Text(Loc.T(t), 11, Ink.Muted))]),
            .. s.Order.Select(id =>
            {
                var run = s.Batch.GetValueOrDefault(id);
                return Cells(id,
                    Ui.Row(8, Ui.Text(id, 12, mono: true), run?.ImageOperation is { } op ? Ui.Text(Loc.T(op == ProviderTestSession.Edit ? "providers.testDialog.imageEdit" : "providers.testDialog.imageGenerate"), 11, Ink.Muted, cls: "shrink-0") : null),
                    TestResultPanel.Status(run),
                    Ui.Text(ProviderTestSession.FormatMs(run?.TtftMs), 12, mono: true),
                    Ui.Text(ProviderTestSession.FormatMs(run?.TotalMs), 12, mono: true),
                    run is null ? Ui.Text(Loc.T("providers.testDialog.view"), 12, Ink.Muted) : Ui.Row(0, Ui.Link(Loc.T("providers.testDialog.view"), () => Open(id))));
            }),
        ]);
    }

    private void Open(string id)
    {
        Session.Detail = id;
        Opened?.Invoke();
    }

    // The web's table splits its columns by content; this is that split for the dialog's model ids.
    private static Node Cells(string key, params Node?[] cells) => new Div
    {
        Key = key,
        Class = "grid grid-cols-[243fr_192fr_178fr_155fr_221fr] items-center [&>*]:min-w-0",
        Children = [.. cells.Select((c, i) => new Div { Key = i, Class = "px-4 py-2", Children = [c] })],
    };
}
