using Astra.Desktop.Components.Settings;
using Astra.Desktop.Components.Tray;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// Settings › Tray panel (web <c>TraySettings</c>): what the menu bar shows next to the icon, which blocks the panel shows, and a live preview of the panel
/// itself. Changes go to the desktop host (which stores them in the prefs file) and reach the open panel at once; the host's <c>PrefsChanged</c> keeps this
/// tab and the panel in step.
/// </summary>
public sealed partial class TraySettingsView : SettingsPart
{
    private TrayPrefs _prefs = TrayPrefs.Default;
    private TrayPanelState _state = new(false, null, null, false, null);

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var tray = Context.Host.Tray;
        void OnPrefs(TrayPrefs prefs) => UiThread.Post(() => Show(prefs, _state));
        void OnState(TrayPanelState state) => UiThread.Post(() => Show(_prefs, state));
        tray.PrefsChanged += OnPrefs;
        tray.StateChanged += OnState;
        OnDetach(() =>
        {
            tray.PrefsChanged -= OnPrefs;
            tray.StateChanged -= OnState;
        });
        _ = LoadAsync();
        async Task LoadAsync()
        {
            var prefs = await tray.GetPrefsAsync();
            Show(prefs, await tray.GetStateAsync());
        }
    }

    private void Show(TrayPrefs prefs, TrayPanelState state)
    {
        (_prefs, _state) = (prefs, state);
        Refresh();
    }

    /// <inheritdoc />
    protected override Node Render() => new Div
    {
        Class = "@container min-w-0",
        Children =
        [
            new Div
            {
                Class = "flex min-w-0 flex-col gap-4 @min-[760px]:flex-row @min-[760px]:items-start",
                Children =
                [
                    new Div
                    {
                        Class = "flex min-w-0 flex-col items-stretch gap-4 @min-[760px]:flex-1",
                        Children =
                        [
                            Card(Loc.T("settings.tray.titleHeading"), Loc.T("settings.tray.titleHint"), Ui.Pad(Titles(), 16, 16)),
                            Card(Loc.T("settings.tray.usageHeading"), null, Ui.Divided(TrayLogic.UsageSections.Select(Section))),
                            Card(Loc.T("settings.tray.clientsHeading"), null, Section(TraySection.Clients)),
                            new Div { Class = "flex", Children = [Ui.Button(Loc.T("settings.tray.reset"), () => Save(TrayPrefs.Default), ButtonVariant.Ghost, LucideIconKind.RotateCcw)] },
                        ],
                    },
                    new Div
                    {
                        Class = "min-w-0 @min-[760px]:w-[392px] @min-[760px]:shrink-0",
                        Children =
                        [
                            Card(Loc.T("settings.tray.previewHeading"), Loc.T("settings.tray.previewHint"), new Fragment
                            {
                                Children =
                                [
                                    new Div
                                    {
                                        Class = "flex justify-center bg-surface-muted px-4 py-5",
                                        Children = [new Div { Class = "w-[360px] max-w-full", Children = [new TrayPreviewControl { Key = $"{_prefs.Title}|{string.Join(',', _prefs.Sections.Where(s => s.Value).Select(s => s.Key))}|{_state}", Context = Context, Prefs = _prefs, State = _state }] }],
                                    },
                                    Ui.Divider(),
                                    RowBuilder.NoteLine(Loc.T("settings.tray.previewFooter"), size: 11),
                                ],
                            }),
                        ],
                    },
                ],
            },
        ],
    };

    private Node Titles() => new RadioCards
    {
        Columns = 3,
        Options = [.. TrayLogic.TitleModes.Select(m => new RadioCardOption(TrayLogic.Name(m), TrayLogic.TitleLabel(m).Text, TrayLogic.TitleHint(m).Text))],
        Value = TrayLogic.Name(_prefs.Title),
        ValueChanged = name => Save(TrayLogic.WithTitle(_prefs, TrayLogic.TitleModes.First(m => TrayLogic.Name(m) == name))),
        Rest = new AttributeDictionary { ["aria-label"] = Loc.T("settings.tray.titleHeading") },
    };

    private Node Section(TraySection section)
    {
        var label = TrayLogic.SectionLabel(section).Text;
        return RowBuilder.Row(label, TrayLogic.SectionHint(section).Text, Ui.Toggle(TrayLogic.IsOn(_prefs, section), on => Save(TrayLogic.WithSection(_prefs, section, on)), label));
    }

    // The tab's name as a small kicker, a title and an optional hint over the body (web Card of TraySettings).
    private static Node Card(string title, string? hint, Node body) => Ui.Card(new Fragment
    {
        Children =
        [
            Ui.Pad(Ui.Stack(0,
                Ui.Text(Loc.T("settings.tab.tray"), 11, Ink.Muted),
                Ui.Text(title, 14, weight: Weight.SemiBold),
                hint is null ? null : Ui.Note(hint, Ink.Secondary, cls: "mt-0.5"))),
            Ui.Divider(),
            body,
        ],
    });

    private async void Save(TrayPrefs next)
    {
        Show(next, _state);
        Show(await Context.Host.Tray.SetPrefsAsync(next), _state);
    }
}
