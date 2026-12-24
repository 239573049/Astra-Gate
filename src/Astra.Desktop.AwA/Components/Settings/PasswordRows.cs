using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;

namespace Astra.Desktop.Components.Settings;

/// <summary>
/// The admin password row (web <c>PasswordRow</c>): what <c>astra-server set-password</c> sets; remote admin and LAN access need it. The server refuses
/// changing it through a tunnel or from another device, so the button is not offered there. Choosing it opens an inline editor under the row (at least
/// 8 characters).
/// </summary>
public sealed partial class PasswordRows : SettingsPart
{
    private bool _editing;
    private string _text = "";

    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>Whether a password exists.</summary>
    public bool PasswordSet { get; set; }

    /// <summary>Keeps the change button away (another device, or the tunnel).</summary>
    public bool HideChange { get; set; }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (HideChange) _editing = false;
        return Ui.Divided(
        [
            RowBuilder.Row(Loc.T("settings.remote.password"), Loc.T(PasswordSet ? "settings.remote.passwordSet" : "settings.remote.passwordMissing"),
                _editing || HideChange ? null : Ui.Button(Loc.T(PasswordSet ? "settings.remote.passwordChange" : "settings.remote.passwordSetAction"), () => Edit(true))),
            _editing
                ? RowBuilder.ButtonBar(
                    new TextInput
                    {
                        Width = 256, Name = Loc.T("settings.remote.passwordNew"), Placeholder = Loc.T("settings.remote.passwordNew"), Masked = true, AutoFocus = true,
                        Changed = t =>
                        {
                            _text = t;
                            Refresh();
                        },
                    },
                    Ui.Button(Loc.T("common.cancel"), () => Edit(false), ButtonVariant.Ghost),
                    Ui.AsyncButton(Loc.T("common.save"), SaveAsync, ButtonVariant.Primary, enabled: _text.Length >= ListenLogic.MinPasswordLength))
                : null,
        ]);
    }

    private void Edit(bool on)
    {
        _editing = on;
        _text = "";
        Refresh();
    }

    private async Task SaveAsync()
    {
        if (!await TryAsync(() => Api.SetAdminPasswordAsync(_text))) return;
        Success(Loc.T("settings.remote.passwordSaved"));
        Edit(false);
    }
}
