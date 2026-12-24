namespace Astra.Desktop.Components.Providers;

/// <summary>One tile of <see cref="CompactRadioCards"/>.</summary>
/// <param name="DisabledReason">Why it cannot be chosen (a tooltip); null: it can.</param>
internal sealed record CompactCard(string Value, string Label, string? Description, Node Icon, string? DisabledReason = null);

/// <summary>
/// Web <c>RadioCards density="compact"</c> (arc radio-cards.module.css), the add-provider wizard's template tiles: the icon beside a one-line label and
/// description, both cut with an ellipsis; no radio dot — a 1.5 px ring in the control color and a 4 % tint mark the choice. As many columns of at
/// least 168 px as fit, or one column (<c>layout="list"</c>). Arc's RadioCards always carries the radio indicator and the roomy padding.
/// </summary>
internal static class CompactRadioCards
{
    private const string TileClass = "flex w-full min-w-0 flex-row items-center gap-2.5 rounded-[12px] py-[9px] pr-3 pl-2.5 outline-none";

    public static Node Create(IEnumerable<CompactCard> cards, string? value, Action<string> chosen, string name, bool list = false) => new Div
    {
        Role = Role.Group,
        AriaLabel = name,
        Class = list ? "grid grid-cols-1 gap-2" : "grid grid-cols-[repeat(auto-fill,minmax(168px,1fr))] gap-2",
        Children = [.. cards.Select(c => new Div { Key = c.Value, Class = "flex min-w-0 [&>*]:w-full [&>*]:min-w-0", Children = [Ui.Tip(c.DisabledReason, Tile(c, c.Value == value, chosen))] })],
    };

    private static Node Tile(CompactCard card, bool on, Action<string> chosen)
    {
        var enabled = card.DisabledReason is null;
        var picked = on && enabled;
        var tile = new Div
        {
            Role = Role.Radio,
            AriaLabel = card.Label,
            TabIndex = enabled ? 0 : null,
            Class = Ui.Join(TileClass, enabled ? "cursor-pointer focus-visible:ring-2 focus-visible:ring-focus-ring" : "cursor-not-allowed bg-surface-muted",
                picked ? "border border-control-on bg-control-on/[0.04] shadow-[inset_0_0_0_0.5px_var(--arc-control-on)]" : "border border-border",
                enabled && !picked ? "bg-surface hover:border-border-strong" : null),
            OnClick = _ =>
            {
                if (enabled) chosen(card.Value);
            },
            OnKeyDown = e =>
            {
                if (!enabled || e.Key is not ("Enter" or " ")) return;
                e.PreventDefault();
                chosen(card.Value);
            },
            Children =
            [
                new Div { Class = enabled ? "shrink-0" : "shrink-0 opacity-45", Children = [card.Icon] },
                new Div
                {
                    Class = "flex min-w-0 flex-1 flex-col",
                    Children =
                    [
                        Ui.Text(card.Label, 13, enabled ? Ink.Foreground : Ink.Muted, Weight.Medium, cls: "leading-[18px]"),
                        string.IsNullOrEmpty(card.Description) ? null : ProviderUi.Trimmed(enabled ? card.Description : null, Ui.Text(card.Description, 11, Ink.Secondary, cls: "leading-[15px]")),
                    ],
                },
            ],
        };
        tile.Attributes["aria-checked"] = picked ? "true" : "false";
        if (!enabled) tile.Attributes["aria-disabled"] = "true";
        return tile;
    }
}
