using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Theme;
using CoreThemeSource = Astra.Desktop.Core.Shell.ThemeSource;

namespace Astra.Desktop.Pages.Settings;

/// <summary>Settings › General: appearance (theme, accent, language), start at login, the window warm-up and what plugins add to the page.</summary>
public sealed partial class GeneralSettingsView : SettingsPart
{
    /// <summary>The Settings page.</summary>
    public SettingsPageViewModel Page { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render() => new Fragment
    {
        Children =
        [
            Appearance(),
            new StartupGroupView { Context = Context, Api = Page.Api },
            new WarmupGroupView { Context = Context },
            PluginShell.Slot("settings.sections"),
        ],
    };

    private Node Appearance()
    {
        var a = Page.Appearance;
        var theme = a.Theme switch { CoreThemeSource.Light => "light", CoreThemeSource.Dark => "dark", CoreThemeSource.System => "system", _ => throw new InvalidOperationException() };
        // Which color "system" resolved to is a hint, not a line: the row stays one line high.
        var accentHint = a.AccentChoice == MemoryAppearance.SystemAccentChoice
            ? Loc.T(a.SystemAccent is not null ? "settings.accent.followingSystem" : "settings.accent.systemUnavailable")
            : null;
        return RowBuilder.Group(Loc.T("settings.appearance"), null,
            RowBuilder.Row(Loc.T("settings.theme"), null, Ui.Segmented(
                [("system", Loc.T("settings.theme.system")), ("light", Loc.T("settings.theme.light")), ("dark", Loc.T("settings.theme.dark"))], theme, ChangeTheme, Loc.T("settings.theme"))),
            RowBuilder.Hinted(Loc.T("settings.accent"), accentHint, Ui.Choice(
                [("system", Loc.T("settings.accent.system")), .. ThemeService.Presets.Select(p => (p.Hex, Loc.T("settings.accent." + p.Id)))], a.AccentChoice, ChangeAccent, 160, Loc.T("settings.accent"))),
            RowBuilder.Hinted(Loc.T("settings.language"), Loc.T("settings.languageHint"),
                Ui.Segmented([("zh", "中文"), ("en", "English")], a.Language, ChangeLanguage, Loc.T("settings.language"))));
    }

    private async void ChangeTheme(string name)
    {
        await TryAsync(() => Page.Appearance.SetThemeAsync(name switch { "light" => CoreThemeSource.Light, "dark" => CoreThemeSource.Dark, _ => CoreThemeSource.System }));
        Refresh();
    }

    private async void ChangeAccent(string choice)
    {
        await TryAsync(() => Page.Appearance.SetAccentAsync(choice));
        Refresh();
    }

    private async void ChangeLanguage(string language)
    {
        Page.Appearance.SetLanguage(language);
        // The language of stored billing descriptions follows too.
        await TryAsync(() => Page.Api.PatchSettingsAsync(JsonPatch.Of(("locale", language))));
    }
}
