using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;
using AwAUI.Graphics;

namespace Astra.Desktop.Components.Overview;

/// <summary>
/// The overview's "daily bill" (web <c>components/bill/DailyBillSheet.tsx</c>): today's spending per provider and model, printed as a receipt
/// (<see cref="ReceiptBillView"/>) or a comic page (<see cref="MangaBillView"/>), copied or saved as a 2x PNG named <see cref="DailyBillShaping.FileName"/>.
/// The style is remembered (<see cref="BillPrefs"/>, web localStorage <c>astra.bill.style</c>); the page invalidates the bill on every opening.
/// </summary>
public sealed partial class DailyBillSheet : View
{
    private readonly AwAUI.UI.Ref<Element> _art = new();
    private bool _busy;

    /// <summary>Today's bill.</summary>
    public Query<DailyBillDto>? Bill { get; set; }

    /// <summary>Toasts (the outcome of copy and save).</summary>
    public IFeedback? Feedback { get; set; }

    /// <summary>Where the picture goes; null = this window's save dialog and clipboard.</summary>
    public IBillImageTarget? Target { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var query = Bill is { } bill ? Use(bill) : null;
        var ready = query?.HasData == true && !_busy;
        return new Sheet
        {
            Title = Loc.T("bill.title"),
            Description = Loc.T("bill.description"),
            Width = 720,
            Body = Ui.Stack(12,
                Ui.Segmented(BillStyles.All.Select(s => (s, Loc.T(BillStyles.LabelKey(s)))), BillStyles.Normalize(BillPrefs.Style), SetStyle, Loc.T("bill.style")),
                new Div
                {
                    Class = "max-h-[max(240px,62vh)] min-w-0 overflow-auto rounded-[12px] bg-[rgb(120_120_128/0.07)] p-5 dark:bg-[rgb(120_120_128/0.14)]",
                    Children = [Preview(query)],
                }),
            Footer =
            [
                Ui.Button(Loc.T("bill.copy"), () => Run("bill.copied", "bill.copyFailed", (target, png, _) => target.CopyAsync(png)), icon: LucideIconKind.Copy, enabled: ready, size: ControlSize.Medium),
                Ui.Button(Loc.T("bill.save"), () => Run("bill.saved", "bill.saveFailed", (target, png, name) => target.SaveAsync(name, png)), ButtonVariant.Primary, LucideIconKind.Download, enabled: ready, size: ControlSize.Medium),
            ],
        };
    }

    private Node Preview(Query<DailyBillDto>? query)
    {
        if (query?.Data is not { } data)
            return query?.IsError == true ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message ?? "") : Ui.Loading(6);
        var view = DailyBillShaping.Shape(data, Loc.Language);
        // As wide as the picture and centred: what is captured is exactly this box.
        return new Div
        {
            Ref = _art,
            Class = "mx-auto w-fit",
            Children = [BillStyles.Normalize(BillPrefs.Style) == BillStyles.Manga ? new MangaBillView { View = view } : new ReceiptBillView { View = view }],
        };
    }

    private void SetStyle(string style)
    {
        BillPrefs.Style = style;
        Refresh();
    }

    private async void Run(string done, string failed, Func<IBillImageTarget, Bitmap, string, Task<bool>> deliver)
    {
        if (_busy || Bill?.Data is not { } bill || _art.Current is not { } art) return;
        _busy = true;
        Refresh();
        try
        {
            // 2x whatever the screen has (web pixelRatio: 2); transparent around the receipt's teeth.
            using var png = art.CaptureSubtreeSnapshot(2, AwAUI.Color.Transparent) ?? throw new InvalidOperationException("no picture");
            if (await deliver(Target ?? new PlatformBillImageTarget(Platform), png, DailyBillShaping.FileName(bill.Date, BillPrefs.Style))) Feedback?.Success(Loc.T(done));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            Feedback?.Error(Loc.T(failed, ("error", e.Message)));
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }
}
