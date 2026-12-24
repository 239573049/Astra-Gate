using System.Text;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Settings;
using Astra.Desktop.Core.Backup;
using Astra.Desktop.Core.I18n;
using AwAUI.Platform;

namespace Astra.Desktop.Pages.Settings;

/// <summary>
/// Settings › Backup &amp; sync (web <c>BackupSyncSettings</c>, linked update 38): a whole-installation backup file, restore from a file or an automatic
/// backup with a per-section preview, the automatic backup schedule and its files, and the multi-machine sync target. Everything but the sync status is
/// local-origin only on the server: a refusal reaches the user as the error toast. The section picker is not mirrored: backups and syncs carry every
/// default section. Rules: <see cref="BackupLogic"/>.
/// </summary>
public sealed partial class BackupSyncView : SettingsPart
{
    private static readonly FilePickerFileType BackupFile = new("Astra backup") { Patterns = { "*.astra-backup", "*.json" } };
    private BackupApi? _api;

    // backup
    private bool _includeKeys;
    private string _exportPass = "";

    // restore
    private string _source = "file", _restorePass = "", _mode = "merge";
    private string? _fileContent, _fileName, _autoName;
    private IReadOnlyList<string> _restoreLines = [];

    // automatic
    private string _autoPass = "";

    // sync
    private string _kind = "folder", _url = "", _user = "", _secret = "", _folder = "", _bucket = "", _region = "", _branch = "", _syncPass = "";
    private bool _pathStyle, _syncKeys, _syncSignins;
    private int _interval = BackupLogic.DefaultIntervalMinutes;
    private bool? _loadedConfigured;
    private IReadOnlyList<string> _syncLines = [];

    private BackupApi Api => _api ??= new BackupApi(Context.Api, Context.Queries);

    /// <inheritdoc />
    protected override Node Render()
    {
        var auto = Use(Api.Auto);
        var sync = Use(Api.SyncStatus).Data;
        if (sync is not null) LoadForm(sync);
        return new Fragment { Children = [Backup(), Restore(), Automatic(auto.Data, auto.IsError ? ErrorText(auto.Error!) : null), Sync(sync)] };
    }

    private void Set(Action change)
    {
        change();
        Refresh();
    }

    private static SettingsRow SwitchRow(string label, string? detail, bool on, Action<bool> asked) => RowBuilder.Row(label, detail, Ui.Toggle(on, asked, label));

    private static Node? Lines(IReadOnlyList<string> lines) => lines.Count == 0 ? null : Ui.Pad(Ui.Stack(4, [.. lines.Select(l => Ui.Note(l, Ink.Secondary))]), 16, 8);

    // ---- backup

    private Node Backup() => RowBuilder.Group(Loc.T("backup.all.export.title"), Loc.T("backup.all.export.noKeys"),
        RowBuilder.NoteLine(Loc.T("backup.all.export.hint")),
        SwitchRow(Loc.T("backup.all.export.keys"), Loc.T("backup.all.localOnly.keys"), _includeKeys, v => Set(() => _includeKeys = v)),
        RowBuilder.Row(Loc.T("backup.all.passphrase"), Loc.T("backup.all.passphrase.warn"),
            Ui.Secret(_exportPass, t => Set(() => _exportPass = t), 240, Loc.T("backup.all.passphrase"), Loc.T("backup.all.passphrase"))),
        RowBuilder.Line(Ui.AsyncButton(Loc.T("backup.all.export.run"), ExportAsync, ButtonVariant.Primary, LucideIconKind.Download, BackupLogic.CanExport(_includeKeys, _exportPass))));

    private async Task ExportAsync()
    {
        if (await TryAsync(() => Api.ExportAsync(BackupLogic.ExportInput(_includeKeys, _exportPass))) is not { } file) return;
        var target = await Platform.Files.PickSaveFileAsync(new FilePickerOptions { SuggestedFileName = file.Name, DefaultExtension = "astra-backup", FileTypes = { BackupFile } });
        if (target is not { IsOk: true, Value: { } saved })
        {
            if (target.Error is { } error) Error(error.Message);
            return;
        }
        if (await TryAsync(() => WriteAsync(saved, file.Content))) Success(Loc.T("backup.all.export.done", ("count", file.Documents)));
    }

    private static async Task WriteAsync(StorageFile file, string text)
    {
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(new UTF8Encoding(false).GetBytes(text));
    }

    // ---- restore

    private Node Restore()
    {
        var source = _source switch
        {
            "auto" => _autoName is null ? Loc.T("backup.all.restore.pickAuto") : Loc.T("backup.all.restore.source.auto") + ": " + _autoName,
            _ => _fileName,
        };
        return RowBuilder.Group(Loc.T("backup.all.restore.title"), Loc.T(_mode == "replace" ? "backup.all.restore.mode.replaceHint" : "backup.all.restore.mode.mergeHint"),
            RowBuilder.Line(Ui.Segmented(
                [("file", Loc.T("backup.all.restore.source.file")), ("auto", Loc.T("backup.all.restore.source.auto")), ("remote", Loc.T("backup.all.restore.source.remote"))],
                _source, v => Set(() => (_source, _restoreLines) = (v, [])), Loc.T("backup.all.restore.title"))),
            _source == "remote"
                ? RowBuilder.NoteLine(Loc.T("backup.all.restore.remoteHint"))
                : RowBuilder.Row(Loc.T("backup.all.restore.source.file"), source, Ui.Button(Loc.T("backup.all.restore.choose"), () => _ = TryAsync(PickAsync), icon: LucideIconKind.FolderOpen)),
            RowBuilder.Row(Loc.T("backup.all.restore.passphrase"), null,
                Ui.Secret(_restorePass, t => _restorePass = t, 240, Loc.T("backup.all.restore.passphrase"), Loc.T("backup.all.restore.passphrase"))),
            RowBuilder.Row(Loc.T("backup.all.restore.mode"), null, Ui.Segmented(
                [("merge", Loc.T("backup.all.restore.mode.merge")), ("replace", Loc.T("backup.all.restore.mode.replace"))],
                _mode, v => Set(() => (_mode, _restoreLines) = (v, [])), Loc.T("backup.all.restore.mode"))),
            RowBuilder.Line(Ui.Row(8, Ui.AsyncButton(Loc.T("backup.all.restore.preview"), PreviewAsync), Ui.AsyncButton(Loc.T("backup.all.restore.run"), RestoreAsync, ButtonVariant.Primary))),
            Lines(_restoreLines));
    }

    private async Task PickAsync()
    {
        var picked = await Platform.Files.PickFilesAsync(new FilePickerOptions { FileTypes = { BackupFile } });
        if (picked.Error is { } error) Error(error.Message);
        if (picked is not { IsOk: true, Value: [var file, ..] }) return;
        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var content = await reader.ReadToEndAsync();
        Set(() => (_fileContent, _fileName, _autoName, _source, _restoreLines) = (content, file.Name, null, "file", []));
    }

    // What to restore from; null (and a toast that says to choose one) when nothing was picked.
    private BackupSourceInput? Source()
    {
        var source = _source switch
        {
            "remote" => BackupLogic.RemoteSource(_restorePass, _mode),
            "auto" => _autoName is { } name ? BackupLogic.AutoSource(name, _restorePass, _mode) : null,
            _ => _fileContent is { } content ? BackupLogic.FileSource(content, _restorePass, _mode) : null,
        };
        if (source is null) Error(Loc.T("backup.all.restore.choose"));
        return source;
    }

    private async Task PreviewAsync()
    {
        if (Source() is { } source && await TryAsync(() => Api.PreviewAsync(source)) is { } plan) Set(() => _restoreLines = BackupLogic.PlanLines(plan));
    }

    private async Task RestoreAsync()
    {
        if (Source() is not { } source) return;
        if (_mode == "replace" && !await ConfirmAsync(Loc.T("backup.all.restore.replaceConfirm"), Loc.T("backup.all.restore.replaceDetail"), Loc.T("backup.all.restore.run"), destructive: true)) return;
        if (await TryAsync(() => Api.RestoreAsync(source)) is not { } result) return;
        Set(() => _restoreLines = BackupLogic.RestoreLines(result));
        Success(Loc.T("backup.all.restore.done", ("written", result.Written), ("removed", result.Removed)));
    }

    // ---- automatic backups

    private void SaveAuto(AutoBackupInput input) => _ = TryAsync(() => Api.SetAutoAsync(input));

    private Node Automatic(AutoBackupDto? a, string? error)
    {
        var hint = Loc.T("backup.all.auto.passphraseHint");
        return RowBuilder.Group(Loc.T("backup.all.auto.title"), a is null ? null : Loc.T("backup.all.auto.hint", ("dir", a.Dir)),
        [
            SwitchRow(Loc.T("backup.all.auto.enabled"), null, a?.Enabled ?? false, on => SaveAuto(new AutoBackupInput(on, null, null, null, null))),
            RowBuilder.Row(Loc.T("backup.all.auto.every"), null, Ui.DeferredNumber(Loc.T("backup.all.auto.every"), a?.Hours ?? 24,
                v => SaveAuto(new AutoBackupInput(null, (int)v, null, null, null)), Loc.T("backup.all.auto.hours"))),
            RowBuilder.Row(Loc.T("backup.all.auto.keep"), null, Ui.DeferredNumber(Loc.T("backup.all.auto.keep"), a?.Keep ?? 10, v => SaveAuto(new AutoBackupInput(null, null, (int)v, null, null)))),
            RowBuilder.Row(Loc.T("backup.all.auto.passphrase"), a?.HasPassphrase == true ? Loc.T("backup.all.auto.passphraseSet") + " · " + hint : hint,
                Ui.Secret(_autoPass, t => _autoPass = t, 200, Loc.T("backup.all.auto.passphrase"), Loc.T("backup.all.auto.passphrase")),
                Ui.AsyncButton(Loc.T("backup.all.auto.setPassphrase"), SetAutoPassAsync),
                Ui.Button(Loc.T("backup.all.auto.clearPassphrase"), () => SaveAuto(new AutoBackupInput(null, null, null, null, true)), ButtonVariant.Ghost)),
            RowBuilder.Line(Ui.AsyncButton(Loc.T("backup.all.auto.run"), RunAutoAsync, icon: LucideIconKind.Archive)),
            a is null && error is not null ? RowBuilder.NoteLine(error, Ink.Danger) : null,
            a is { Files.Count: 0 } ? RowBuilder.NoteLine(Loc.T("backup.all.auto.empty")) : null,
            .. (a?.Files ?? []).Select(f => new SettingsRow
            {
                Key = f.Name,
                Label = f.Name,
                Detail = $"{Loc.T("backup.all.auto.kind." + f.Kind)} · {BackupLogic.FormatTime(f.At.ToString("O"))} · {BackupLogic.FormatSize(f.Size)}" + (f.Encrypted ? " · " + Loc.T("backup.all.auto.encrypted") : ""),
                Trailing =
                [
                    Ui.Button(Loc.T("backup.all.auto.restoreFrom"), () => UseAuto(f.Name), ButtonVariant.Ghost),
                    Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => DeleteAuto(f.Name)),
                ],
            }),
        ]);
    }

    private async Task SetAutoPassAsync()
    {
        if (_autoPass.Length == 0 || BackupLogic.PassphraseTooShort(_autoPass))
        {
            Error(Loc.T("backup.all.passphrase.short", ("min", BackupLogic.MinPassphrase)));
            return;
        }
        if (await TryAsync(() => Api.SetAutoAsync(new AutoBackupInput(null, null, null, _autoPass, null))) is not null) Set(() => _autoPass = "");
    }

    private async Task RunAutoAsync()
    {
        if (await TryAsync(() => Api.RunAutoAsync()) is not null) Success(Loc.T("backup.all.auto.ran"));
    }

    private void UseAuto(string name)
    {
        Set(() => (_autoName, _fileContent, _fileName, _source, _restoreLines) = (name, null, null, "auto", []));
        Success(Loc.T("backup.all.restore.source.auto") + ": " + name);
    }

    private async void DeleteAuto(string name)
    {
        if (!await ConfirmAsync(Loc.T("backup.all.auto.deleteConfirm", ("name", name)), null, Loc.T("common.delete"), destructive: true)) return;
        if (await TryAsync(() => Api.DeleteAutoAsync(name)) && _autoName == name) Set(() => _autoName = null);
    }

    // ---- sync

    // The saved target fills the form once, and again after Forget (configured flips).
    private void LoadForm(SyncStatusDto s)
    {
        if (_loadedConfigured == s.Configured) return;
        _loadedConfigured = s.Configured;
        var t = s.Target;
        (_kind, _url, _user, _folder, _bucket, _region, _branch, _pathStyle) =
            (string.IsNullOrEmpty(t.Kind) ? "folder" : t.Kind, t.Url, t.Username, t.Folder, t.Bucket, t.Region, t.Branch, t.PathStyle);
        _interval = s.IntervalMinutes > 0 ? s.IntervalMinutes : BackupLogic.DefaultIntervalMinutes;
        (_syncKeys, _syncSignins) = (s.IncludeKeys, s.IncludeSignins);
    }

    private Node Sync(SyncStatusDto? s)
    {
        SettingsRow Field(string label, string? value, Action<string> set, double width, string? placeholder = null, string? detail = null)
            => RowBuilder.Row(label, detail, Ui.TextBox(value, t => Set(() => set(t)), width, label, placeholder));
        var remote = _kind is "webdav" or "s3" or "github";
        var s3 = _kind == "s3";
        var configured = s?.Configured == true;
        var url = Loc.T("sync.url." + _kind);
        var savable = BackupLogic.MissingTargetField(_kind, _url, _folder, _bucket) is null && BackupLogic.CanSaveSync(_syncPass, s?.HasPassphrase == true);
        return RowBuilder.Group(Loc.T("sync.title"), Loc.T("sync.hint"),
        [
            RowBuilder.Row(Loc.T("sync.kind"), null, Ui.Choice(BackupLogic.Kinds.Select(k => (k, Loc.T("sync.kind." + k))), _kind, k => Set(() => _kind = k), 200, Loc.T("sync.kind"))),
            remote ? Field(url, _url, t => _url = t, 280, url) : null,
            s3 ? Field(Loc.T("sync.bucket"), _bucket, t => _bucket = t, 220, Loc.T("sync.bucket")) : null,
            s3 ? Field(Loc.T("sync.region"), _region, t => _region = t, 160, Loc.T("sync.region")) : null,
            _kind is "webdav" or "s3" ? Field(Loc.T(s3 ? "sync.accessKey" : "sync.username"), _user, t => _user = t, 220) : null,
            remote ? RowBuilder.Row(Loc.T("sync.secret"), null, Ui.Secret(_secret, t => _secret = t, 220, Loc.T("sync.secret"),
                s is { Target.HasSecret: true } && s.Target.Kind == _kind ? Loc.T("sync.secret.saved") : null)) : null,
            s3 ? SwitchRow(Loc.T("sync.pathStyle"), null, _pathStyle, v => Set(() => _pathStyle = v)) : null,
            _kind == "github" ? Field(Loc.T("sync.branch"), _branch, t => _branch = t, 220, Loc.T("sync.branch"), Loc.T("sync.github.private")) : null,
            Field(Loc.T("sync.folder." + _kind), _folder, t => _folder = t, 280),
            RowBuilder.Row(Loc.T("sync.passphrase"), Loc.T("sync.passphrase.warn"), Ui.Secret(_syncPass, t => Set(() => _syncPass = t), 240, Loc.T("sync.passphrase"))),
            RowBuilder.Row(Loc.T("sync.interval"), null, Ui.DeferredNumber(Loc.T("sync.interval"), _interval, v => Set(() => _interval = BackupLogic.Interval(v)), Loc.T("sync.minutes"), min: 1, delay: TimeSpan.FromMilliseconds(100))),
            SwitchRow(Loc.T("sync.includeSignins"), null, _syncSignins, v => Set(() => _syncSignins = v)),
            SwitchRow(Loc.T("sync.includeKeys"), Loc.T("sync.includeKeys.hint"), _syncKeys, v => Set(() => _syncKeys = v)),
            RowBuilder.Line(Ui.Wrap(8, 8,
                Ui.AsyncButton(Loc.T("sync.test"), TestAsync),
                Ui.AsyncButton(Loc.T("common.save"), async () => { if (await SaveSyncAsync()) Success(Loc.T("sync.saved")); }, ButtonVariant.Primary, enabled: savable),
                Ui.AsyncButton(Loc.T("sync.now"), () => RunAsync(false), enabled: configured),
                Ui.AsyncButton(Loc.T("sync.preview"), () => RunAsync(true), enabled: configured),
                Ui.AsyncButton(Loc.T("sync.upload"), UploadAsync, enabled: configured),
                Ui.Button(Loc.T("sync.forget"), Forget, ButtonVariant.Ghost, enabled: configured))),
            SwitchRow(Loc.T("sync.enabled"), null, s?.Enabled ?? false, on => _ = TryAsync(() => Api.SetSyncAsync(new SyncConfigInput(null, null, null, null, null, null, on)))),
            .. s is null ? [] : Status(s),
            Lines(_syncLines),
        ]);
    }

    private IEnumerable<Node?> Status(SyncStatusDto s) =>
    [
        RowBuilder.NoteLine(s.Configured ? BackupLogic.LastSyncText(s) + " · " + BackupLogic.CountsText(s) : Loc.T("sync.notConfigured")),
        string.IsNullOrEmpty(s.LastError) ? null : RowBuilder.AlertLine(AlertTone.Danger, Loc.T("sync.status.error"), s.LastError),
        s.Conflicts.Count == 0 ? null : RowBuilder.Line(Ui.Stack(4,
        [
            Ui.Row(8, Ui.Note(Loc.T("sync.conflicts", ("count", s.Conflicts.Count))),
                Ui.Button(Loc.T("sync.conflicts.clear"), () => _ = TryAsync(() => Api.ClearConflictsAsync()), ButtonVariant.Ghost)),
            .. s.Conflicts.Take(10).Select(c => Ui.Note(BackupLogic.ConflictLine(c), Ink.Secondary)),
        ])),
        RowBuilder.NoteLine(Loc.T("sync.status.device") + ": " + s.DeviceId),
    ];

    private async Task<bool> SaveSyncAsync()
    {
        var target = BackupLogic.Target(_kind, _url, _user, _secret, _folder, _bucket, _region, _pathStyle, _branch);
        if (await TryAsync(() => Api.SetSyncAsync(BackupLogic.SyncConfig(target, _syncPass, _interval, _syncKeys, _syncSignins))) is null) return false;
        Set(() => _secret = _syncPass = "");
        return true;
    }

    // The server tests what is saved, so the form is saved first.
    private async Task TestAsync()
    {
        if (await SaveSyncAsync() && await TryAsync(() => Api.TestSyncAsync())) Success(Loc.T("sync.test.ok"));
    }

    private async Task RunAsync(bool dry)
    {
        Set(() => _syncLines = []);
        if (await TryAsync(() => Api.SyncNowAsync(dry)) is not { } run) return;
        Set(() => _syncLines = [BackupLogic.RunText(run), .. run.Items.Take(20).Select(i => $"{i.Status}: {i.Label}"), .. run.Conflicts.Select(BackupLogic.ConflictLine), .. run.Errors]);
        if (!dry && run.Errors.Count == 0) Success(BackupLogic.RunText(run));
    }

    private async Task UploadAsync()
    {
        var input = new RemoteBackupInput(null, _syncKeys, false, string.IsNullOrEmpty(_syncPass) ? null : _syncPass);
        if (await TryAsync(() => Api.UploadAsync(input)) is { } uploaded) Success(Loc.T("sync.upload.done", ("name", uploaded.Name)));
    }

    private async void Forget()
    {
        if (!await ConfirmAsync(Loc.T("sync.forget.confirm"), Loc.T("sync.forget.detail"), Loc.T("sync.forget"), destructive: true)) return;
        if (await TryAsync(() => Api.ForgetSyncAsync()) is not null) Set(() => _syncLines = []);
    }
}
