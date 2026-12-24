namespace Astra.Desktop.Components.Providers;

/// <summary>Small builders shared by the providers page, the add wizard, the import and backup sheets and the provider's detail page.</summary>
public static class ProviderUi
{
    /// <summary>12px secondary medium heading over a group (web <c>h3 text-[12px] font-medium text-secondary</c>).</summary>
    public static Node Heading(string text) => Ui.Text(text, 12, Ink.Secondary, Weight.Medium, cls: "mb-2");

    /// <summary>11px muted hint text, wrapped.</summary>
    public static Node Hint(string text, Ink ink = Ink.Muted, string? cls = null) => Ui.Note(text, ink, 11, cls);

    /// <summary>12px secondary body text, wrapped.</summary>
    public static Node Secondary(string text, string? cls = null) => Ui.Note(text, Ink.Secondary, 12, cls);

    /// <summary>A visible label over a control or a group of them (web <c>Labeled</c>: 13px medium, 8px gap, optional hint below).</summary>
    public static Node Labeled(string label, Node content, string? hint = null)
        => Ui.Stack(8, Ui.Text(label, 13, weight: Weight.Medium, cls: "shrink-0"), content, string.IsNullOrEmpty(hint) ? null : Hint(hint));

    /// <summary>
    /// <paramref name="target"/> with a tooltip, still trimming when there is little room (the tooltip's own wrapper would keep the text's full width).
    /// </summary>
    public static Node Trimmed(string? tip, Node target, string? cls = null)
        => new Div { Class = Ui.Join("flex min-w-0 [&>*]:min-w-0", cls), Children = [Ui.Tip(tip, target)] };

    /// <summary>A checkbox known by its name only (the thing it selects is beside it).</summary>
    public static Node Tick(bool on, Action<bool> asked, string name, bool enabled = true)
        => new Checkbox { Checked = on, CheckedChanged = asked, Disabled = !enabled, Rest = Ui.Named(name) };

    /// <summary>A message of a failed query or action.</summary>
    public static Node Failure(string? message) => Ui.Alert(AlertTone.Danger, Astra.Desktop.Core.I18n.Loc.T("common.error"), message ?? "");
}
