using System.ComponentModel;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Platform;

namespace Astra.Desktop.Components.Accounts;

/// <summary>What the account views share beyond the kit (web SubscriptionAccounts.tsx and friends): tones, a small heading, quota bars, key / value rows.</summary>
internal static class AccountsUi
{
    /// <summary>
    /// The ink of web text without a color of its own in the provider page's tab panel, which inherits the tabs' secondary color; inside a sheet the
    /// same text is the foreground.
    /// </summary>
    public const Ink Inline = Ink.Secondary;

    /// <summary>The text color of a tone.</summary>
    public static Ink InkOf(TextTone tone) => tone switch
    {
        TextTone.Warning => Ink.Warning,
        TextTone.Danger => Ink.Danger,
        TextTone.Success => Ink.Success,
        TextTone.Accent => Ink.Accent,
        _ => Ink.Muted,
    };

    /// <summary>The fill of a tone (dots, bars, edges).</summary>
    public static string FillOf(TextTone tone) => tone switch
    {
        TextTone.Warning => "bg-warning",
        TextTone.Danger => "bg-danger",
        TextTone.Success => "bg-success",
        TextTone.Accent => "bg-accent",
        _ => "bg-muted",
    };

    /// <summary>The detail sheet's section heading (web <c>h4 text-[11px] font-medium text-[var(--text-secondary)]</c>).</summary>
    public static Node Heading(string text) => Ui.Text(text, 11, Ink.Secondary, Weight.Medium);

    /// <summary>A muted 11 px note; <paramref name="relaxed"/> is the web's <c>leading-relaxed</c>.</summary>
    public static Node Note(string? text, bool relaxed = false, string? cls = null) => Ui.Note(text, Ink.Muted, 11, Ui.Join(relaxed ? "leading-[18px]" : null, cls));

    /// <summary>A centered line of text in an otherwise empty area.</summary>
    public static Node Centered(string text) => new Div { Class = "px-4 py-5 text-center", Children = [Ui.Text(text, 12, Ink.Secondary, wrap: true)] };

    /// <summary>Rows with a faint line between neighbours (web <c>divide-[var(--border-subtle)]</c>).</summary>
    public static Node Divided(IEnumerable<Node> rows)
    {
        var box = new Div { Class = "flex min-w-0 flex-col" };
        foreach (var row in rows)
        {
            if (box.Children.Count > 0) box.Children.Add(new Div { Class = "h-px w-full shrink-0 bg-border-subtle" });
            box.Children.Add(row);
        }
        return box;
    }

    /// <summary>A failed query's message as a banner.</summary>
    public static Node Failure(string title, string? text) => Ui.Alert(AlertTone.Danger, title, content: string.IsNullOrEmpty(text) ? null : Ui.Text(text, 13, wrap: true));

    /// <summary>A continuous quota bar (web <c>QuotaBar</c>): a 6 px pill track, the used share filled in the bar's tone.</summary>
    public static Node ProgressBar(int percent, TextTone tone, string label) => new Div
    {
        Class = "h-1.5 overflow-hidden rounded-pill bg-surface-muted",
        AriaLabel = label,
        Children = [new Div { Class = Ui.Join("h-full rounded-pill", FillOf(tone)), Style = FormattableString.Invariant($"width:{Math.Clamp(percent, 0, 100)}%") }],
    };

    /// <summary>The card's segmented strip bar: ten 5 px segments with 3 px gaps, the lit ones in the bar's tone.</summary>
    public static Node Segments(QuotaBar bar)
    {
        var row = new Div { Class = "mt-0.5 flex flex-row gap-[3px]", AriaLabel = bar.Label };
        for (var i = 0; i < QuotaViews.Segments; i++)
            row.Children.Add(new Div { Class = Ui.Join("h-[5px] flex-1 rounded-[2px]", i < bar.Lit ? FillOf(bar.Tone) : "bg-surface-muted") });
        return row;
    }

    /// <summary><see cref="Ui.Tip"/> over something that fills its line: the tooltip's own box around a target is only as wide as the content.</summary>
    public static Node WideTip(string? tip, Node target) => string.IsNullOrEmpty(tip)
        ? target
        : new Div { Class = "min-w-0 [&>[data-slot=arc-tooltip-trigger]]:w-full", Children = [Ui.Tip(tip, new Div { Class = "w-full min-w-0", Children = [target] })] };

    /// <summary>A sheet's button that is as wide as the sheet.</summary>
    public static Node WideButton(string text, Action onClick, ButtonVariant variant = ButtonVariant.Secondary, LucideIconKind? icon = null, bool loading = false)
        => Ui.Button(text, onClick, variant, icon, loading, size: ControlSize.Medium, cls: "w-full justify-center");

    /// <summary>A sheet's button at the right edge.</summary>
    public static Node Right(Node button) => new Div { Class = "flex flex-row justify-end", Children = [button] };
}

/// <summary>
/// Keeps one sheet in step with a view model that says whether it is open: <see cref="SyncAsync"/> opens it when wanted, dismissing it tells the model
/// (<paramref name="dismissed"/>), and the sheet closes itself once it is no longer wanted (<see cref="CloseWhen"/>).
/// </summary>
internal sealed class ModelSheet(Func<bool> wanted, Func<Overlays> overlays, Func<Node> content, Action dismissed)
{
    // The result of a sheet the model closed, as opposed to the user.
    private static readonly object ByModel = new();
    private bool _open;

    /// <summary>Opens the sheet when it is wanted and not there yet.</summary>
    public async Task SyncAsync()
    {
        if (_open) return;
        _open = true;
        try
        {
            while (wanted())
                if (!ReferenceEquals(await overlays().ShowAsync(content), ByModel)) dismissed();
        }
        finally
        {
            _open = false;
        }
    }

    /// <summary>For the sheet's view: closes it as soon as <paramref name="gone"/> holds after a change of <paramref name="model"/>. Returns the clean-up.</summary>
    public static Action CloseWhen(INotifyPropertyChanged model, Func<bool> gone, Action<object?> close)
    {
        void Changed(object? sender, PropertyChangedEventArgs e)
        {
            if (gone()) UiThread.Post(() => { if (gone()) close(ByModel); });
        }
        model.PropertyChanged += Changed;
        return () => model.PropertyChanged -= Changed;
    }
}
