using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Components.ProviderDetail;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Platform;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.Components.Providers;

/// <summary>Where the backup sheet reads and writes its file: the OS file dialogs in the app, a stand-in in tests.</summary>
internal interface IBackupFiles
{
    /// <summary>The text of the file the user picked, or null when they cancelled.</summary>
    Task<string?> ReadAsync();

    /// <summary>Saves <paramref name="text"/> under a name the user confirms; false when they cancelled.</summary>
    Task<bool> SaveAsync(string suggestedName, string text);
}

/// <summary>The OS open / save dialogs.</summary>
internal sealed class StorageBackupFiles(StorageProvider files) : IBackupFiles
{
    /// <inheritdoc />
    public async Task<string?> ReadAsync()
    {
        var options = new FilePickerOptions();
        options.FileTypes.Add(JsonFiles.Type());
        if (await files.OpenFileAsync(options) is not { } file) return null;
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    /// <inheritdoc />
    public async Task<bool> SaveAsync(string suggestedName, string text)
    {
        var options = new FilePickerOptions { SuggestedFileName = suggestedName, DefaultExtension = "json" };
        options.FileTypes.Add(JsonFiles.Type());
        if (await files.SaveFileAsync(options) is not { } file) return false;
        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek) stream.SetLength(0);
        await stream.WriteAsync(new UTF8Encoding(false).GetBytes(text));
        return true;
    }
}

/// <summary>
/// "Backup and restore" (web <c>ProviderBackupSheet</c>, issue #33, <c>.plan/provider-backup.md</c>): export providers and their models to one JSON
/// file, restore from such a file, or keep a copy on a WebDAV server (issue #41). A file with keys is only made on this machine (the server refuses it
/// elsewhere); previews show masks, never keys. Rules in <see cref="ProviderBackupLogic"/>.
/// </summary>
internal sealed partial class ProviderBackupSheet : View
{
    private readonly Ref<Element> _import = new();

    private string _mode = ProviderBackupLogic.None;
    private string _exportPass = "";
    private string? _exportError;

    private HashSet<int> _ticked = [];
    private JsonObject? _file;
    private string _importPass = "";
    private BackupPreview? _preview;
    private string? _importError;
    private bool _busy;

    private WebDavStatus _dav = new(false, "", "", false, ProviderBackupLogic.DefaultWebDavFolder);
    private string _davUrl = "";
    private string _davUser = "";
    private string _davPass = "";
    private string _davFolder = ProviderBackupLogic.DefaultWebDavFolder;
    private string _davMode = ProviderBackupLogic.None;
    private string _davPassphrase = "";
    private string? _davError;
    private bool _davBusy;

    /// <summary>The page.</summary>
    public IProviderSheetHost Host { get; set; } = null!;

    /// <summary>The file dialogs; null uses the OS's.</summary>
    public IBackupFiles? Files { get; set; }

    private IBackupFiles Dialogs => Files ?? new StorageBackupFiles(Platform.Files);

    protected override void Attached() => _ = LoadDavAsync();

    protected override Node Render() => new Sheet
    {
        Title = Loc.T("backup.title"),
        Description = Loc.T("backup.detail"),
        Width = 640,
        Body = Ui.Stack(24, Export(), Import(), Dav()),
    };

    private void Set(Action change)
    {
        change();
        Refresh();
    }

    private static Node Policy(IEnumerable<string> modes, string mode, Action<string> changed) => Ui.Row(8,
        Ui.Text(Loc.T("backup.export.secrets"), 12.5, Ink.Muted, cls: "shrink-0"),
        Ui.Choice(modes.Select(m => (m, ProviderBackupLogic.ModeLabel(m))), mode, changed, 260, Loc.T("backup.export.secrets")));

    // ---- export

    private Node Export() => Ui.Stack(12,
        Ui.Text(Loc.T("backup.export.title"), 13, weight: Weight.Medium),
        Policy(ProviderBackupLogic.Modes, _mode, m => Set(() =>
        {
            _mode = m;
            _exportError = null;
        })),
        _mode == ProviderBackupLogic.None ? null : ProviderUi.Hint(Loc.T("backup.secrets.hint")),
        _mode == ProviderBackupLogic.Passphrase ? Ui.Secret(_exportPass, v => Set(() => _exportPass = v), 320, Loc.T("backup.passphrase"), Loc.T("backup.passphrase")) : null,
        _mode == ProviderBackupLogic.Passphrase ? ProviderUi.Hint(Loc.T("backup.passphrase.hint")) : null,
        _mode == ProviderBackupLogic.Plaintext ? Ui.Alert(AlertTone.Warning, Loc.T("backup.plaintext.warn")) : null,
        _exportError is null ? null : ProviderUi.Failure(_exportError),
        Ui.Row(0, Ui.Button(Loc.T("backup.export.run"), () => _ = ExportAsync(), ButtonVariant.Primary, LucideIconKind.Download, enabled: !_busy && ProviderBackupLogic.CanExport(_mode, _exportPass), size: ControlSize.Medium)));

    private async Task ExportAsync()
    {
        Set(() => (_exportError, _busy) = (null, true));
        try
        {
            var file = await Host.Queries.ExportBackupAsync(_mode, _mode == ProviderBackupLogic.Passphrase ? _exportPass : null);
            var text = file.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            if (!await Dialogs.SaveAsync(ProviderBackupLogic.FileName(Host.Now), text)) return;
            Host.Feedback.Success(Loc.T("backup.export.done", ("count", ProviderBackupLogic.Count(file))));
            _exportPass = "";
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e) || e is IOException)
        {
            _exportError = e.Message;
        }
        finally
        {
            Set(() => _busy = false);
        }
    }

    // ---- import

    private Node Import()
    {
        var needsPassphrase = _file is not null && _preview is null && ProviderBackupLogic.NeedsPassphrase(_file);
        var chosen = _preview is null ? 0 : ProviderBackupLogic.Chosen(_preview, _ticked).Count;
        return new Div
        {
            Ref = _import,
            Class = "flex min-w-0 flex-col gap-3",
            Children =
            [
                Ui.Text(Loc.T("backup.import.title"), 13, weight: Weight.Medium),
                Ui.Row(0, Ui.Button(Loc.T("backup.import.choose"), () => _ = ChooseAsync(), icon: LucideIconKind.Upload, size: ControlSize.Medium)),
                needsPassphrase ? ProviderUi.Secondary(Loc.T("backup.import.encrypted")) : null,
                needsPassphrase
                    ? Ui.Row(8,
                        Ui.Secret(_importPass, v => _importPass = v, 320, Loc.T("backup.passphrase"), Loc.T("backup.passphrase"), submit: () => _ = PreviewAsync()),
                        Ui.Button(Loc.T("backup.import.preview"), () => _ = PreviewAsync(), enabled: !_busy))
                    : null,
                _importError is null ? null : ProviderUi.Failure(_importError),
                _preview?.Secrets == ProviderBackupLogic.None ? ProviderUi.Hint(Loc.T("backup.import.noKeys")) : null,
                _preview is null ? null : Ui.Card(new Div { Class = "max-h-80 overflow-y-auto", Children = [Ui.Divided(_preview.Items.Select(Row))] }),
                _preview is null
                    ? null
                    : Ui.Row(0, Ui.Button(Loc.T("backup.import.run", ("count", chosen)), () => _ = ImportAsync(), ButtonVariant.Primary, enabled: !_busy && chosen > 0, size: ControlSize.Medium)),
            ],
        };
    }

    private async Task ChooseAsync()
    {
        try
        {
            if (await Dialogs.ReadAsync() is not { } text) return;
            await AdoptAsync(ProviderBackupLogic.ParseFile(text));
        }
        catch (IOException e)
        {
            Set(() => (_file, _preview, _importError) = (null, null, e.Message));
        }
    }

    // Previews a chosen file (null: not a backup) straight away unless its keys need a passphrase first.
    private async Task AdoptAsync(JsonObject? file)
    {
        Set(() =>
        {
            _preview = null;
            _file = file;
            _importError = file is null ? Loc.T("backup.import.badFile") : null;
            _ticked = [];
        });
        if (file is not null && !ProviderBackupLogic.NeedsPassphrase(file)) await PreviewAsync();
    }

    private async Task PreviewAsync()
    {
        if (_file is null) return;
        Set(() => (_importError, _busy) = (null, true));
        try
        {
            _preview = await Host.Queries.PreviewBackupAsync(_file, _importPass);
            _ticked = ProviderBackupLogic.DefaultSelection(_preview);
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            _preview = null;
            _importError = e.Message;
        }
        finally
        {
            Set(() => _busy = false);
        }
    }

    private async Task ImportAsync()
    {
        if (_file is null || _preview is null) return;
        var chosen = ProviderBackupLogic.Chosen(_preview, _ticked);
        if (chosen.Count == 0) return;
        Set(() => (_importError, _busy) = (null, true));
        try
        {
            var result = await Host.Queries.ImportBackupAsync(_file, _importPass, chosen);
            Host.Feedback.Success(ProviderBackupLogic.DoneText(result));
            CloseSheet();
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            _importError = e.Message;
        }
        finally
        {
            Set(() => _busy = false);
        }
    }

    private Node Row(BackupItem item) => ImportRow.Create(item.Index.ToString(CultureInfo.InvariantCulture), item.Name, ProviderBackupLogic.Selectable(item), _ticked.Contains(item.Index),
        on => Set(() =>
        {
            if (on) _ticked.Add(item.Index);
            else _ticked.Remove(item.Index);
        }),
        Ui.Badge(Loc.T("backup.status." + item.Status), ImportRow.Tone(ProviderBackupLogic.ToneOf(item.Status))), null,
        item.Addresses.Count > 0 ? Ui.Text(string.Join(" / ", item.Addresses), 11, Ink.Muted, mono: true) : null,
        Ui.Row(12,
            item.HasKey ? Ui.Text(item.KeyMasked ?? "••••", 11, Ink.Muted, mono: true) : null,
            Ui.Text(Loc.T("backup.models", ("count", item.ModelCount)), 11, Ink.Muted)),
        item.ExistingName is not null && item.Status != "new" ? ProviderUi.Hint(item.ExistingName) : null,
        item.Error is null ? null : ProviderUi.Hint(item.Error, Ink.Danger),
        item.Ignored.Count > 0 ? ProviderUi.Hint(Loc.T("import.ignored", ("fields", string.Join(", ", item.Ignored))), Ink.Warning) : null);

    // ---- WebDAV

    private Node Dav() => Ui.Stack(12,
        Ui.Text(Loc.T("backup.webdav.title"), 13, weight: Weight.Medium),
        ProviderUi.Hint(Loc.T("backup.webdav.hint")),
        Ui.TextBox(_davUrl, v => Set(() => _davUrl = v), name: Loc.T("backup.webdav.url"), placeholder: "https://dav.example.com/remote.php/dav/files/me", mono: true),
        new Div
        {
            Class = "grid grid-cols-2 gap-2",
            Children =
            [
                Ui.TextBox(_davUser, v => _davUser = v, name: Loc.T("backup.webdav.username"), placeholder: Loc.T("backup.webdav.username")),
                Ui.Secret(_davPass, v => _davPass = v, name: Loc.T("backup.webdav.password"), placeholder: Loc.T(_dav.HasPassword ? "backup.webdav.passwordKept" : "backup.webdav.password")),
            ],
        },
        Ui.TextBox(_davFolder, v => _davFolder = v, name: Loc.T("backup.webdav.folder"), placeholder: Loc.T("backup.webdav.folder"), mono: true),
        Ui.Row(8,
            Ui.Button(Loc.T("backup.webdav.save"), () => _ = RunDavAsync(async () =>
            {
                Apply(await Host.Queries.SaveWebDavAsync(_davUrl, _davUser, _davFolder, _davPass));
                Host.Feedback.Success(Loc.T("backup.webdav.saved"));
            }), ButtonVariant.Primary, enabled: !_davBusy && _davUrl.Trim().Length > 0, size: ControlSize.Medium),
            Ui.Button(Loc.T("backup.webdav.test"), () => _ = RunDavAsync(async () =>
            {
                await Host.Queries.TestWebDavAsync();
                Host.Feedback.Success(Loc.T("backup.webdav.testOk"));
            }), enabled: !_davBusy && _dav.Configured, size: ControlSize.Medium),
            _dav.Configured
                ? Ui.Button(Loc.T("backup.webdav.forget"), () => _ = RunDavAsync(async () => Apply(await Host.Queries.ForgetWebDavAsync())), enabled: !_davBusy, size: ControlSize.Medium)
                : null),
        // What exists once the settings are saved: the key policy, "back up now" and "restore from the cloud".
        !_dav.Configured ? null : Policy(ProviderBackupLogic.WebDavModes, _davMode, m => Set(() =>
        {
            _davMode = m;
            _davError = null;
        })),
        _dav.Configured && _davMode == ProviderBackupLogic.Passphrase
            ? Ui.Secret(_davPassphrase, v => Set(() => _davPassphrase = v), 320, $"{Loc.T("backup.webdav.title")} {Loc.T("backup.passphrase")}", Loc.T("backup.passphrase"))
            : null,
        !_dav.Configured ? null : Ui.Row(8,
            Ui.Button(Loc.T("backup.webdav.upload"), () => _ = RunDavAsync(async () =>
            {
                var count = await Host.Queries.UploadWebDavAsync(_davMode, _davPassphrase);
                Host.Feedback.Success(Loc.T("backup.webdav.uploadDone", ("count", count)));
                _davPassphrase = "";
            }), ButtonVariant.Primary, LucideIconKind.CloudUpload, enabled: !_davBusy && ProviderBackupLogic.CanExport(_davMode, _davPassphrase), size: ControlSize.Medium),
            Ui.Button(Loc.T("backup.webdav.restore"), () => _ = RestoreDavAsync(), icon: LucideIconKind.CloudDownload, enabled: !_davBusy, size: ControlSize.Medium)),
        _davError is null ? null : ProviderUi.Failure(_davError));

    // Takes what the server reports as the form's content; the password box is emptied (the server keeps the stored one).
    private void Apply(WebDavStatus status) => Set(() => (_dav, _davUrl, _davUser, _davPass, _davFolder) = (status, status.Url, status.Username, "", status.Folder));

    // Reads the saved settings when the sheet opens; a failure is shown.
    private async Task LoadDavAsync()
    {
        try
        {
            Apply(await Host.Queries.WebDavStatusAsync());
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            Set(() => _davError = e.Message);
        }
    }

    private async Task<bool> RunDavAsync(Func<Task> work)
    {
        Set(() => (_davError, _davBusy) = (null, true));
        try
        {
            await work();
            return true;
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            _davError = e.Message;
            return false;
        }
        finally
        {
            Set(() => _davBusy = false);
        }
    }

    // Fetches the latest cloud backup and previews it like a chosen file; nothing is imported until the person confirms.
    private async Task RestoreDavAsync()
    {
        JsonObject? file = null;
        if (!await RunDavAsync(async () => file = await Host.Queries.RestoreWebDavAsync()) || file is null) return;
        await AdoptAsync(file);
        if (ProviderBackupLogic.NeedsPassphrase(file)) Host.Feedback.Info(Loc.T("backup.import.encrypted"));
        UiThread.Post(() =>
        {
            if (_import.Current is { } section) _ = section.GetScrollContainer()?.ScrollIntoView(section, ScrollAlignment.Start);
        });
    }
}
