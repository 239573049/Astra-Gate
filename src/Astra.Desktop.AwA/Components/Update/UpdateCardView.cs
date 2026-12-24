using System.Globalization;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Tray;

namespace Astra.Desktop.Components.Update;

/// <summary>
/// The bottom-right update card (<see cref="UpdateCardModel"/>): a tinted status badge, title, optional version transition pill, subtitle,
/// scrollable Markdown release notes, a progress bar with transfer stats, action buttons and a close (×). Hosted by <c>UpdateNotice</c> in the main
/// window's corner or in a corner window of its own.
/// </summary>
public sealed partial class UpdateCardView : View
{
    /// <summary>Width when showing compact states (checking, progress, result, or an offer without notes).</summary>
    public const double CompactWidth = 380;

    /// <summary>Width when showing Markdown release notes and the reminder's three actions.</summary>
    public const double NotesWidth = 456;

    /// <summary>The state to show.</summary>
    public UpdateCardModel Model { get; set; } = null!;

    /// <summary>A button or the close (×) was pressed.</summary>
    public Action<UpdateCardAction>? Acted { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        var notes = string.IsNullOrEmpty(Model.Notes) ? null : Model.Notes;
        return new Div
        {
            Role = Role.Group,
            AriaLabel = Model.Title,
            // The shadow stays within the card's 16px gap, so the corner window never clips it at its transparent edges.
            Class = Ui.Join(
                "flex max-w-full flex-col gap-3 rounded-[14px] border border-border-strong bg-surface-raised px-4 py-3.5 text-[13px] text-foreground shadow-[0_8px_24px_rgb(0_0_0/0.2)]",
                notes is null ? "w-[380px]" : "w-[456px]"),
            Children =
            [
                Header(),
                notes is null ? null : Notes(notes),
                Model.ShowProgress ? Track() : null,
                Model.Buttons.Count > 0 || !string.IsNullOrEmpty(Model.ProgressText) ? Footer() : null,
            ],
        };
    }

    private Node Header()
    {
        var (glyph, tone) = Model.Tone switch
        {
            UpdateCardTone.Success => (LucideIconKind.CircleCheck, "border-success/24 bg-success/12 text-success"),
            UpdateCardTone.Danger => (LucideIconKind.CircleAlert, "border-danger/24 bg-danger/12 text-danger"),
            UpdateCardTone.Busy => (LucideIconKind.RefreshCw, "border-accent/24 bg-accent/12 text-accent"),
            UpdateCardTone.Info => (LucideIconKind.Download, "border-accent/24 bg-accent/12 text-accent"),
            _ => throw new InvalidOperationException($"Unknown tone {Model.Tone}."),
        };
        return new Div
        {
            Class = "flex flex-row items-start gap-3",
            Children =
            [
                new Div { Class = Ui.Join("flex size-9 shrink-0 items-center justify-center rounded-[10px] border", tone), Children = [Ui.Icon(glyph, 18)] },
                new Div
                {
                    Class = "flex min-h-9 min-w-0 flex-1 flex-col justify-center gap-[3px]",
                    Children =
                    [
                        Ui.Text(Model.Title, 14, weight: Weight.SemiBold, wrap: true, cls: "leading-5"),
                        Versions(),
                        string.IsNullOrEmpty(Model.Message) ? null : Ui.Text(Model.Message, 12.5, Ink.Secondary, wrap: true, cls: "leading-[18px]"),
                    ],
                },
                Model.Dismiss is { } dismiss
                    ? new Button
                    {
                        AriaLabel = Loc.T("common.close"),
                        Class = "flex size-[26px] shrink-0 items-center justify-center rounded-[7px] text-secondary hover:bg-surface-muted",
                        OnClick = _ => Acted?.Invoke(dismiss),
                        Children = [Ui.Icon(LucideIconKind.X, 14)],
                    }
                    : null,
            ],
        };
    }

    private Node? Versions() => string.IsNullOrEmpty(Model.CurrentVersion) || string.IsNullOrEmpty(Model.Version)
        ? null
        : new Div
        {
            Class = "mt-px flex flex-row items-center gap-[5px] self-start rounded-[6px] bg-surface-muted px-[7px] py-0.5",
            Children =
            [
                Ui.Text(FormatVersion(Model.CurrentVersion), 11.5, Ink.Secondary, Weight.Medium),
                Ui.Text("→", 11, Ink.Muted),
                Ui.Text(FormatVersion(Model.Version), 11.5, Ink.Accent, Weight.SemiBold),
            ],
        };

    private static string FormatVersion(string version) => version.StartsWith('v') || version.StartsWith('V') ? version : "v" + version;

    private Node Notes(string notes) => new Div
    {
        // New notes start at their top.
        Key = notes,
        Class = "flex flex-col overflow-hidden rounded-[10px] border border-border-subtle bg-surface-muted",
        Children =
        [
            string.IsNullOrEmpty(Model.NotesHeading) ? null : new Div
            {
                Class = "flex shrink-0 flex-row items-center gap-1.5 border-b border-border-subtle px-3 pt-[7px] pb-1.5",
                Children = [Ui.Icon(LucideIconKind.ScrollText, 12, Ink.Muted), Ui.Text(Model.NotesHeading, 11.5, Ink.Secondary, Weight.Medium)],
            },
            new Div
            {
                Class = "max-h-[250px] overflow-x-hidden overflow-y-auto",
                Children = [new Div { Class = "px-3 py-2.5", Children = [new Markdown { Text = notes, FontSize = 12.5, LineHeight = 19, BlockSpacing = 6, OpensLinks = true }] }],
            },
        ],
    };

    private Node Track() => new Div
    {
        Role = Role.ProgressBar,
        AriaLabel = Model.Title,
        Class = "h-1.5 w-full overflow-hidden rounded-[3px] bg-surface-muted",
        Children =
        [
            Model.Fraction is { } share
                ? new Div { Key = "fill", Class = "h-full rounded-[3px] bg-accent", Style = string.Create(CultureInfo.InvariantCulture, $"width:{Math.Clamp(share, 0, 1) * 100:0.##}%") }
                // A third of the track, entering on the left and leaving on the right.
                : new Div { Key = "sweep", Class = "kit-sweep h-full w-[35%] rounded-[3px] bg-accent" },
        ],
    };

    private Node Footer()
    {
        // The dismissive "skip this version" sits apart on the left; the primary action is rightmost.
        var ordered = Model.Buttons.Reverse().ToList();
        return new Div
        {
            Class = "mt-0.5 flex flex-row items-center gap-2",
            Children =
            [
                string.IsNullOrEmpty(Model.ProgressText) ? null : Ui.Text(Model.ProgressText, 11.5, Ink.Secondary),
                .. ordered.Where(b => b.Action == UpdateCardAction.Skip).Select(ActionButton),
                new Div { Class = "ml-auto flex flex-row items-center gap-2", Children = [.. ordered.Where(b => b.Action != UpdateCardAction.Skip).Select(ActionButton)] },
            ],
        };
    }

    private Node ActionButton(UpdateCardButton b) => new Fragment
    {
        Key = b.Action.ToString(),
        Children =
        [
            Ui.Button(b.Label, () => Acted?.Invoke(b.Action),
                b.Primary ? ButtonVariant.Primary : b.Action is UpdateCardAction.Skip or UpdateCardAction.Background ? ButtonVariant.Ghost : ButtonVariant.Secondary),
        ],
    };
}
