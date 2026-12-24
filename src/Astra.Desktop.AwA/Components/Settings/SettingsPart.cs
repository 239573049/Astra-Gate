using System.Text.Json.Nodes;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Settings;

/// <summary>
/// The base of everything on the Settings page: the app context, and the ways its parts talk to the user (web <c>useFeedback()</c> + <c>systemActions</c>).
/// Unlike <see cref="View.GuardAsync"/>, any failure of a write is reported, not only the server's refusals: these also call the desktop host.
/// </summary>
public abstract partial class SettingsPart : View
{
    /// <summary>The app context.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The text of a failure (web <c>errorText</c>).</summary>
    protected static string ErrorText(Exception e) => e.Message;

    /// <summary>A success toast.</summary>
    protected void Success(string text) => Context.Feedback.Success(text);

    /// <summary>An error toast.</summary>
    protected void Error(string text) => Context.Feedback.Error(text);

    /// <summary>Raises a toast for a <see cref="ToastMsg"/>.</summary>
    protected void Toast(ToastMsg toast)
    {
        if (toast.IsError) Error(toast.Message.Text);
        else Success(toast.Message.Text);
    }

    /// <summary>Runs a write: a failure becomes an error toast; true when it succeeded.</summary>
    protected async Task<bool> TryAsync(Func<Task> write)
    {
        try
        {
            await write();
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error(ErrorText(e));
            return false;
        }
    }

    /// <summary>Runs a write that gives a result; null (and an error toast) on failure.</summary>
    protected async Task<T?> TryAsync<T>(Func<Task<T>> write) where T : class
    {
        T? result = null;
        await TryAsync(async () => { result = await write(); });
        return result;
    }

    /// <summary>A confirmation dialog.</summary>
    protected Task<bool> ConfirmAsync(string title, string? detail, string? confirmLabel, bool destructive = false)
        => Context.Feedback.ConfirmAsync(new ConfirmRequest(title, detail, confirmLabel, null, destructive));

    /// <summary>Copies text and says so.</summary>
    protected async void Copy(string text)
    {
        if (await Platform.Clipboard.SetTextAsync(text)) Success(Loc.T("common.copied"));
    }

    /// <summary>The icon button that copies <paramref name="text"/>.</summary>
    protected Node CopyIcon(string text) => Ui.IconButton(LucideIconKind.Copy, Loc.T("common.copy"), () => Copy(text));

    /// <summary>What a group's rows show before their data arrived.</summary>
    protected static Node Waiting() => new Div { Class = "flex justify-center py-8", Children = [Ui.Spinner()] };
}

/// <summary>A category of the Settings page drawn from <c>/api/settings</c> once it arrived.</summary>
public abstract partial class SettingsSectionView : SettingsPart
{
    /// <summary>The page's queries and writes.</summary>
    public SettingsApi Api { get; set; } = null!;

    /// <summary>The category's groups.</summary>
    protected abstract Node Groups(Astra.Api.Contracts.SettingsDto s);

    /// <inheritdoc />
    protected override Node Render()
    {
        var query = Use(Api.Settings);
        return query.Data is { } s ? Groups(s) : query.IsError ? Ui.ErrorText(ErrorText(query.Error!)) : Waiting();
    }

    /// <summary>Saves a settings patch (errors are toasted).</summary>
    protected async void Patch(JsonObject patch) => await TryAsync(() => Api.PatchSettingsAsync(patch));

    /// <summary>A row with a switch over one setting; <paramref name="hint"/> is its ⓘ.</summary>
    protected static SettingsRow SwitchRow(string label, string? hint, bool value, Action<bool> asked) => RowBuilder.Hinted(label, hint, Ui.Toggle(value, asked, label));

    /// <summary>A row with a number that saves once it settled.</summary>
    protected static SettingsRow NumberRow(string label, string? hint, decimal value, Action<decimal> commit, string? unit, decimal step = 1, double width = 144)
        => RowBuilder.Hinted(label, hint, Ui.DeferredNumber(label, value, commit, unit, step, width: width));
}
