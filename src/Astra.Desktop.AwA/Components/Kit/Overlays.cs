using System.Runtime.CompilerServices;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using AwAUI.UI;

namespace Astra.Desktop.Components.Kit;

/// <summary>One open sheet: what a view inside it closes (<see cref="View.CloseSheet"/>).</summary>
public sealed class SheetEntry
{
    private readonly TaskCompletionSource<object?> _done = new();

    internal SheetEntry(int id, Func<Node> content)
    {
        Id = id;
        Content = content;
    }

    internal int Id { get; }

    internal Func<Node> Content { get; }

    internal State<bool> Open { get; } = new(true);

    internal Action<SheetEntry>? Closed { get; set; }

    internal Task<object?> Result => _done.Task;

    /// <summary>Closes the sheet with a result (null = dismissed). The panel leaves with its animation.</summary>
    public void Close(object? result = null)
    {
        if (!_done.TrySetResult(result)) return;
        Open.Value = false;
        Closed?.Invoke(this);
    }
}

/// <summary>An error shown at the bottom of the window.</summary>
internal sealed record ErrorEntry(int Id, string Message, string? Description);

/// <summary>
/// What floats over one window: sheets (each over the last), toasts and error alerts. A window's root holds an <see cref="OverlayHost"/> that draws them;
/// code reaches them through <see cref="Of"/> (a view: its <c>Overlays</c>).
/// </summary>
public sealed class Overlays
{
    /// <summary>How long an error stays (web: 8 s).</summary>
    public static readonly TimeSpan ErrorLifetime = TimeSpan.FromSeconds(8);

    // Long enough for the panel's closing animation.
    private static readonly TimeSpan ExitTime = TimeSpan.FromMilliseconds(260);
    private const int MaxErrors = 3;
    private static readonly ConditionalWeakTable<UIRoot, Overlays> Roots = [];
    private int _ids;

    /// <summary>The overlays of the window <paramref name="root"/> draws.</summary>
    public static Overlays Of(UIRoot root) => Roots.GetValue(root, _ => new Overlays());

    internal State<IReadOnlyList<SheetEntry>> Sheets { get; } = new([]);

    internal State<IReadOnlyList<ErrorEntry>> Errors { get; } = new([]);

    internal ToastStore Toasts { get; } = new();

    /// <summary>Whether a sheet is open.</summary>
    public bool HasSheet => Sheets.Peek().Any(s => s.Open.Peek());

    /// <summary>
    /// Opens a sheet and completes when it is closed, with the result it was closed with (null when dismissed). <paramref name="content"/> makes the
    /// view, usually one whose <c>Render</c> returns a <see cref="Sheet"/>.
    /// </summary>
    public Task<object?> ShowAsync(Func<Node> content)
    {
        var entry = new SheetEntry(++_ids, content);
        entry.Closed = e => UiThread.After(ArcThemeManager.MotionLevel == ArcMotionLevel.Off ? TimeSpan.Zero : ExitTime, () => Sheets.Value = [.. Sheets.Peek().Where(s => s != e)]);
        Sheets.Value = [.. Sheets.Peek(), entry];
        return entry.Result;
    }

    /// <summary>Opens a sheet whose result is a <typeparamref name="T"/>; default when dismissed.</summary>
    public async Task<T?> ShowAsync<T>(Func<Node> content) => await ShowAsync(content) is T value ? value : default;

    /// <summary>Closes every open sheet as dismissed.</summary>
    public void CloseAll()
    {
        foreach (var sheet in Sheets.Peek().ToList()) sheet.Close();
    }

    /// <summary>The web's 420 px confirm sheet; true only when the confirm button was pressed.</summary>
    public async Task<bool> ConfirmAsync(string title, string? detail = null, string? confirmLabel = null, string? cancelLabel = null, bool destructive = false, CancellationToken ct = default)
    {
        var answer = ShowAsync(() => new ConfirmView { Title = title, Detail = detail, ConfirmLabel = confirmLabel, CancelLabel = cancelLabel, Destructive = destructive });
        var entry = Sheets.Peek()[^1];
        using var registration = ct.Register(() => UiThread.Post(() => entry.Close()));
        return await answer is true;
    }

    /// <summary>A toast at the bottom center.</summary>
    public void Toast(ToastTone tone, string title, string? description = null) => Toasts.Show(title, description, tone);

    /// <summary>The web's error alert at the bottom center: selectable, gone after 8 s, at most three at a time.</summary>
    public void Error(string message, string? description = null)
    {
        var entry = new ErrorEntry(++_ids, message, description);
        Errors.Value = [.. Errors.Peek().TakeLast(MaxErrors - 1), entry];
        UiThread.After(ErrorLifetime, () => Dismiss(entry));
    }

    internal void Dismiss(ErrorEntry entry) => Errors.Value = [.. Errors.Peek().Where(e => e != entry)];
}

/// <summary>Draws a window's <see cref="Overlays"/>; one per window, last in its root.</summary>
public sealed partial class OverlayHost : Component
{
    /// <inheritdoc />
    protected override Node Build()
    {
        if (Root is null) return new Fragment();
        var overlays = Overlays.Of(Root);
        var host = new Fragment();
        foreach (var sheet in overlays.Sheets.Value) host.Children.Add(new SheetSlot { Key = sheet.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), Entry = sheet });
        // Toasts and errors stay above every sheet (issue #41).
        host.Children.Add(new ToastStack { Key = "toasts", Store = overlays.Toasts, Position = ToastPosition.BottomCenter });
        host.Children.Add(new ErrorStack { Key = "errors", Overlays = overlays });
        return host;
    }
}

/// <summary>One sheet's place: builds its content once and hands it the entry to close.</summary>
internal sealed partial class SheetSlot : Component
{
    private Node? _content;

    public SheetEntry? Entry { get; set; }

    protected override Node Build() => Entry is { } entry ? Provide(entry, _content ??= entry.Content()) : new Fragment();
}

/// <summary>The error alerts at the bottom center.</summary>
internal sealed partial class ErrorStack : Component
{
    public Overlays? Overlays { get; set; }

    protected override Node Build()
    {
        if (Overlays is not { } overlays || overlays.Errors.Value is not { Count: > 0 } errors) return new Fragment();
        var column = new Div { Class = "pointer-events-auto flex w-full max-w-[416px] flex-col gap-2" };
        foreach (var error in errors)
        {
            var alert = Ui.Alert(AlertTone.Danger, Loc.T("common.error"), dismissed: () => overlays.Dismiss(error), cls: "shadow-floating", content: Ui.Stack(2,
                Ui.Selectable(error.Message, 13), string.IsNullOrEmpty(error.Description) ? null : Ui.Selectable(error.Description, 13)));
            alert.Key = error.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            column.Children.Add(alert);
        }
        return new Portal
        {
            ZOrder = OverlayZOrder.Toast,
            Children = [new Div { Class = "pointer-events-none fixed inset-x-0 bottom-5 z-[95] flex justify-center px-4", Children = [column] }],
        };
    }
}

/// <summary>
/// Web <c>Sheet</c> (overlays.tsx): a centered modal panel with a title, a description, a scrolling body and a right-aligned footer of buttons. Shown with
/// <see cref="Overlays.ShowAsync(Func{Node})"/>; any view inside closes it with <see cref="View.CloseSheet"/>.
/// </summary>
public sealed partial class Sheet : Component
{
    /// <summary>The heading.</summary>
    public string? Title { get; set; }

    /// <summary>One or two sentences under the heading.</summary>
    public string? Description { get; set; }

    /// <summary>The panel's width in px (narrower only when the window is).</summary>
    public double Width { get; set; } = 460;

    /// <summary>The body; scrolls when it does not fit. Null for a sheet of only a heading and a footer.</summary>
    public Node? Body { get; set; }

    /// <summary>The footer buttons, right-aligned; nulls are left out.</summary>
    public IReadOnlyList<Node?> Footer { get; set; } = [];

    /// <summary>Something at the left end of the footer.</summary>
    public Node? FooterLeading { get; set; }

    /// <summary>Whether Escape, the ✕ and a press outside close it (off while something must finish).</summary>
    public bool Dismissible { get; set; } = true;

    /// <summary>Escape belongs to something inside for now (a drag it gives up): dialogs hear the key before their content does, so the sheet has to let it pass.</summary>
    public bool KeepsOnEscape { get; set; }

    /// <summary>Opens as a drawer at the right edge, beside the page, instead of in the middle.</summary>
    public bool Side { get; set; }

    /// <summary>Drawn beside the heading (an avatar).</summary>
    public Node? Leading { get; set; }

    /// <inheritdoc />
    protected override Node Build()
    {
        var entry = Use<SheetEntry>();
        var footer = Footer.Where(f => f is not null).ToList();
        void Keep(AwAUI.Controls.Primitives.DismissableLayerEvent<Element> e)
        {
            if (!Dismissible) e.PreventDefault();
        }
        void OnEscape(AwAUI.Controls.Primitives.DismissableLayerEvent<Element> e)
        {
            if (KeepsOnEscape) e.PreventDefault();
            else Keep(e);
        }
        NodeList panel =
        [
            Title is null && Description is null ? null : Heading(),
            Body is null ? null : new Div { Class = "-m-1 min-h-0 flex-1 overflow-y-auto p-1 text-[13px]", Children = [Body] },
            footer.Count == 0 && FooterLeading is null ? null : new Div
            {
                Class = Body is null ? "flex shrink-0 flex-row flex-wrap items-center justify-end gap-2" : "flex shrink-0 flex-row flex-wrap items-center justify-end gap-2 pt-2",
                Children = [FooterLeading is null ? null : new Div { Class = "mr-auto min-w-0", Children = [FooterLeading] }, .. footer],
            },
        ];
        var width = $"width:min(calc(100vw - 2rem), {KitStyle.Px(Width)});max-width:none";
        void OnOpen(bool open)
        {
            if (!open && Dismissible) entry.Close();
        }
        if (Side)
            return new Drawer
            {
                Open = entry.Open.Value,
                OpenChanged = OnOpen,
                Children = [new DrawerContent { CloseLabel = Loc.T("common.close"), ShowCloseButton = Dismissible, Rest = new AttributeDictionary { ["style"] = width }, OnEscapeKeyDown = OnEscape, OnInteractOutside = Keep, Children = panel }],
            };
        return new Dialog
        {
            Open = entry.Open.Value,
            OpenChanged = OnOpen,
            Children =
            [
                new DialogContent
                {
                    CloseLabel = Loc.T("common.close"), ShowCloseButton = Dismissible, Class = "max-h-[calc(100vh-3rem)]", Rest = new AttributeDictionary { ["style"] = width },
                    OnEscapeKeyDown = OnEscape, OnInteractOutside = Keep, Children = panel,
                },
            ],
        };
    }

    private Node Heading()
    {
        NodeList lines =
        [
            Title is null ? null : new DialogTitle { Class = "text-[15px] font-semibold", Children = [Title] },
            string.IsNullOrEmpty(Description) ? null : new DialogDescription { Class = "whitespace-pre-wrap text-[13px]", Children = [Description] },
        ];
        var text = new DialogHeader { Class = "shrink-0", Children = lines };
        return Leading is null ? text : new Div { Class = "flex shrink-0 flex-row items-center gap-3", Children = [Leading, text] };
    }
}

/// <summary>The confirm sheet's content.</summary>
internal sealed partial class ConfirmView : View
{
    public string Title { get; set; } = "";

    public string? Detail { get; set; }

    public string? ConfirmLabel { get; set; }

    public string? CancelLabel { get; set; }

    public bool Destructive { get; set; }

    protected override Node Render() => new Sheet
    {
        Title = Title,
        Description = Detail,
        Width = 420,
        Footer =
        [
            Ui.Button(CancelLabel ?? Loc.T("common.cancel"), () => CloseSheet(false), size: ControlSize.Medium),
            Ui.Button(ConfirmLabel ?? Loc.T("common.confirm"), () => CloseSheet(true), Destructive ? ButtonVariant.Danger : ButtonVariant.Primary, size: ControlSize.Medium),
        ],
    };
}

/// <summary>A sheet's Cancel button (see <see cref="Ui.CancelButton"/>).</summary>
public sealed partial class SheetCloseButton : View
{
    /// <summary>The label; null = "Cancel".</summary>
    public string? Text { get; set; }

    /// <inheritdoc />
    protected override Node Render() => Ui.Button(Text ?? Loc.T("common.cancel"), () => CloseSheet(), size: ControlSize.Medium);
}

/// <summary><see cref="IFeedback"/> in the main window. From any thread; with no window yet toasts are dropped and a confirmation answers false.</summary>
public sealed class WindowFeedback(Func<UIRoot?> root) : IFeedback
{
    /// <inheritdoc />
    public void Success(string title, string? description = null) => With(o => o.Toast(ToastTone.Success, title, description));

    /// <inheritdoc />
    public void Info(string title, string? description = null) => With(o => o.Toast(ToastTone.Info, title, description));

    /// <inheritdoc />
    public void Error(string title, string? description = null) => With(o => o.Error(title, description));

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(ConfirmRequest request, CancellationToken ct = default)
        => UiThread.InvokeAsync(async () => root() is { } r
            && await Overlays.Of(r).ConfirmAsync(request.Title, request.Message, request.ConfirmText, request.CancelText, request.Destructive, ct));

    private void With(Action<Overlays> show) => UiThread.Post(() =>
    {
        if (root() is { } r) show(Overlays.Of(r));
    });
}
