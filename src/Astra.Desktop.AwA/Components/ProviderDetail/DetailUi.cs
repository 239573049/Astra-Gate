using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>What the tabs and sheets of the provider detail page share on top of the kit.</summary>
internal static class DetailUi
{
    /// <summary>A row of a group in a tab panel: its label has the panel's secondary color (web: it inherits it), not the kit row's foreground.</summary>
    public static SettingsRow Row(string label, string? detail, params Node?[] trailing) => new() { LabelNode = Label(label), Detail = detail, Trailing = trailing };

    /// <summary>The 13px secondary label of a <see cref="Row"/>.</summary>
    public static Node Label(string text) => Ui.Text(text, 13, Ink.Secondary, cls: "leading-[18px]");

    /// <summary>A text box of a form (32px high).</summary>
    public static Node Box(string? value, Action<string> changed, string name, double? width = null, string? placeholder = null, bool mono = false, bool invalid = false, bool autoFocus = false)
        => Ui.TextBox(value, changed, width, name, placeholder, mono, invalid: invalid, size: ControlSize.Medium, autoFocus: autoFocus);

    /// <summary>A masked box of a form.</summary>
    public static Node Secret(string? value, Action<string> changed, string name, double? width = null, string? placeholder = null)
        => Ui.Secret(value, changed, width, name, placeholder, mono: true, size: ControlSize.Medium);

    /// <summary>A number box of a form; null = empty.</summary>
    public static Node Number(decimal? value, Action<decimal?> changed, string name, double? width = 112, bool integer = false, decimal? min = null, string? placeholder = null)
        => Ui.Number(value, changed, width, name, integer, min, placeholder: placeholder, size: ControlSize.Medium);

    /// <summary>A select of a form; no width fills the line.</summary>
    public static Node Choice(IEnumerable<(string Value, string Label)> options, string? value, Action<string> changed, string name, double? width = null, string? placeholder = null)
        => Ui.Choice(options, value, changed, width, name, placeholder, size: ControlSize.Medium);

    /// <summary>A select whose options have a second line.</summary>
    public static Node Choice(IEnumerable<(string Value, string Label, string? Detail)> options, string? value, Action<string> changed, string name, double? width = null, string? placeholder = null)
        => Ui.Choice(options.Select(o => new Option(o.Value, o.Label, o.Detail)), value, changed, width, name, placeholder, size: ControlSize.Medium);

    /// <summary>A 32px button.</summary>
    public static Node Button(string text, Action click, ButtonVariant variant = ButtonVariant.Secondary, LucideIconKind? icon = null, bool enabled = true)
        => Ui.Button(text, click, variant, icon, enabled: enabled, size: ControlSize.Medium);

    /// <summary>A 32px button that is busy while its work runs.</summary>
    public static Node Run(string text, Func<Task> work, ButtonVariant variant = ButtonVariant.Primary, LucideIconKind? icon = null, bool enabled = true)
        => Ui.AsyncButton(text, work, variant, icon, enabled, size: ControlSize.Medium);

    /// <summary>JSON the user reads and copies: a header with the copy button over the text, which scrolls after <paramref name="lines"/> lines.</summary>
    public static Node Json(string code, int lines) => Ui.Card(Ui.Stack(0,
        new Div { Class = "bg-surface-muted px-3 py-1", Children = [Ui.Split(Ui.Text("json", 11, Ink.Muted, mono: true), Ui.CopyButton(code, Loc.T("common.copy")))] },
        Ui.Divider(),
        Ui.CodeBox(code, 12, (lines * 18) + 16, wrap: false, cls: "rounded-none bg-transparent")));
}
