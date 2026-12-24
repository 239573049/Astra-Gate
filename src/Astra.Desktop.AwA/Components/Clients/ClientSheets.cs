using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core.Clients;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Pages.Clients;
using AwAUI.UI;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// Previews enabling (or re-applying) a client (web <c>EnableSheet</c>): the config edits as a unified diff before anything is written. Nothing is written until
/// the user confirms; closing the sheet discards the preview.
/// </summary>
internal sealed partial class EnableSheet : View
{
    private ClientPreviewDto? _preview;
    private Exception? _error;
    private bool _busy;

    public ClientsPageViewModel Page { get; set; } = null!;

    public ClientInfoDto Client { get; set; } = null!;

    /// <summary>The enable request the preview is asked for and the confirm sends.</summary>
    public JsonObject Request { get; set; } = null!;

    private IFeedback Feedback => Page.Context!.Feedback;

    protected override void Attached() => _ = LoadAsync();

    protected override Node Render()
    {
        var name = ClientCatalog.Name(Client.Kind, Client.Name);
        var direct = Request["connectionMode"]?.GetValue<string>() == ClientConnectionModes.Direct;
        return new Sheet
        {
            Title = Loc.T("clients.enableTitle", ("name", name)),
            Description = Loc.T(direct ? "clients.direct.providerFooter" : "clients.enableDetail"),
            Width = 620,
            Body = _preview is { } preview ? Changes(preview) : _error is { } error ? Failure(error) : Ui.Loading(4),
            Footer =
            [
                Ui.CancelButton(),
                Ui.Button(Loc.T(Client.Enabled ? "common.apply" : "clients.enable"), () => _ = ConfirmAsync(name), ButtonVariant.Primary, loading: _busy, enabled: _preview is not null, size: ControlSize.Medium),
            ],
        };
    }

    /// <summary>The preview: warnings, "no changes", then one diff per file under its path (web <c>PreviewView</c>).</summary>
    private static Node Changes(ClientPreviewDto preview) => Ui.Stack(16,
    [
        .. preview.Warnings.Select((w, i) =>
        {
            var alert = Ui.Alert(AlertTone.Warning, w);
            alert.Key = "warning-" + i;
            return alert;
        }),
        preview.Changes.Count == 0 ? Ui.Alert(AlertTone.Info, Loc.T("clients.noChanges")) : null,
        .. preview.Diffs.Select(d => new Div
        {
            Key = d.File, Class = "flex min-w-0 flex-col gap-2", Children = [Ui.Text(d.File, 11, Ink.Secondary, mono: true), new DiffView { Key = "diff", Diff = d.UnifiedDiff }],
        }),
    ]);

    // An incompatible direct provider and a switched-off one are named with where to fix them; the rest says what the server said.
    private (string Title, string Hint)? Known(Exception e)
        => ClientsLogic.DirectUnsupported(e, (key, args) => Loc.T(key, args), Client) ?? ClientsLogic.DisabledProvider(e, (key, args) => Loc.T(key, args));

    private Node Failure(Exception e) => Known(e) is { } known ? Ui.Alert(AlertTone.Danger, known.Title, known.Hint) : Ui.Alert(AlertTone.Danger, Loc.T("common.error"), e.Message);

    private async Task LoadAsync()
    {
        try { _preview = await Page.Api.PreviewEnableAsync(Client.Kind, (JsonObject)Request.DeepClone()); }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException) { _error = e; }
        Refresh();
    }

    private async Task ConfirmAsync(string name)
    {
        if (_busy) return;
        _busy = true;
        Refresh();
        try
        {
            var enabled = await Page.Api.EnableAsync(Client.Kind, (JsonObject)Request.DeepClone());
            if (IsMounted) CloseSheet(true);
            Feedback.Success(Loc.T(enabled.RequiresRestart ? "clients.enabledRestart" : "clients.enabledToast", ("name", name)));
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Feedback.Error(Known(e) is { } known ? $"{known.Title} · {known.Hint}" : e.Message);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }
}

/// <summary>The client's config backups (web <c>BackupsSheet</c>), newest first as the server lists them, each restorable after a confirmation.</summary>
internal sealed partial class BackupsSheet : View
{
    private string? _restoring;

    public ClientsPageViewModel Page { get; set; } = null!;

    public ClientInfoDto Client { get; set; } = null!;

    protected override Node Render()
    {
        var query = Use(Page.Api.Backups(Client.Kind));
        return new Sheet
        {
            Title = Loc.T("clients.backups"),
            Description = Loc.T("clients.backupsDetail"),
            Width = 520,
            Body = query.HasData
                ? query.Data is { Count: > 0 } list
                    ? new Div { Class = "-mb-5", Children = [new SettingsGroup { Rows = [.. list.Select(Row)] }] }
                    : Ui.Empty(Loc.T("clients.noBackups"), icon: LucideIconKind.Archive)
                : query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message) : Ui.Loading(3),
            Footer = [Ui.CancelButton(Loc.T("common.done"))],
        };
    }

    private Node Row(ClientBackupDto backup) => new SettingsRow
    {
        Key = backup.Id,
        LabelNode = Ui.Row(8, Ui.Text(StatsFormat.DateTime(backup.CreatedAt, Page.Zone, Loc.Language)), backup.FirstWrite ? Ui.Badge(Loc.T("clients.firstWrite"), Tone.Accent) : null),
        Detail = string.Join(", ", backup.Files),
        Trailing = [Ui.Button(Loc.T("clients.restore"), () => _ = RestoreAsync(backup), icon: LucideIconKind.RotateCcw, loading: _restoring == backup.Id)],
    };

    private async Task RestoreAsync(ClientBackupDto backup)
    {
        var feedback = Page.Context!.Feedback;
        if (!await feedback.ConfirmAsync(new ConfirmRequest(Loc.T("clients.restoreConfirm"), string.Join("\n", backup.Files), Loc.T("clients.restore"), Destructive: true))) return;
        _restoring = backup.Id;
        Refresh();
        try
        {
            await Page.Api.RestoreBackupAsync(Client.Kind, backup.Id);
            feedback.Success(Loc.T("clients.restored"));
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            feedback.Error(e.Message);
        }
        finally
        {
            _restoring = null;
            Refresh();
        }
    }
}

/// <summary>
/// Runs an install / update / uninstall after showing the exact command, then follows its output (polled; web <c>InstallSheet</c>).
/// <see cref="InstallSheetMode.Log"/> only shows the current or last run. Closing the sheet does not stop a run; "Stop" does. Confirming an uninstall of a
/// client Astra has taken over says its original config is restored first (the server does it before the command runs).
/// </summary>
internal sealed partial class InstallSheet : View
{
    private bool _started;
    private bool _starting;
    private bool _cancelling;

    public ClientsPageViewModel Page { get; set; } = null!;

    public ClientInfoDto Client { get; set; } = null!;

    public InstallSheetMode Mode { get; set; }

    private IFeedback Feedback => Page.Context!.Feedback;

    protected override Node Render()
    {
        var query = Use(Page.Api.InstallJob(Client.Kind), j => j);
        var job = query.HasData ? query.Data : null;
        var confirming = InstallLogic.Confirming(Mode, _started, job);
        var name = ClientCatalog.Name(Client.Kind, Client.Name);
        return new Sheet
        {
            Title = Loc.T(InstallLogic.TitleKey(Mode, job), ("name", name)),
            Description = confirming ? Loc.T(Mode == InstallSheetMode.Uninstall ? "clients.uninstallRunDetail" : "clients.installRunDetail") : null,
            Width = 620,
            Body = confirming ? Confirm(name)
                : job is not null ? Output(job)
                : query.HasData || query.IsError ? Ui.Empty(Loc.T("clients.noInstallLog"), icon: LucideIconKind.ScrollText)
                : Ui.Loading(4),
            Footer = [.. Buttons(confirming, job)],
        };
    }

    private Node Confirm(string name)
    {
        var install = Client.Install;
        var command = InstallLogic.CommandFor(Mode, install);
        var admin = install?.NeedsAdmin == true;
        return Ui.Stack(12,
            InstallLogic.RestoresFirst(Mode, Client.Enabled) ? Ui.Alert(AlertTone.Warning, Loc.T("clients.uninstallRestoreTitle"), Loc.T("clients.uninstallRestoreDetail", ("name", name))) : null,
            admin ? Ui.Alert(AlertTone.Warning, Loc.T("clients.admin.title"), Loc.T(install?.AdminAvailable == true ? "clients.admin.prompt" : "clients.admin.manual")) : null,
            command is null ? Ui.Alert(AlertTone.Warning, Loc.T("clients.installUnavailable")) : Box(admin ? "sudo " + command : command),
            Mode == InstallSheetMode.Uninstall ? Ui.Note(Loc.T("clients.uninstallKeepsData"), size: 11) : install?.Method == "npm" ? Ui.Note(Loc.T("clients.installNpmNote"), size: 11) : null,
            admin ? AdminFix() : null);
    }

    private Node Output(ClientInstallJobDto job)
    {
        var tone = InstallLogic.NotEffective(job) ? AlertTone.Warning : job.State switch
        {
            "running" => AlertTone.Info,
            "succeeded" => AlertTone.Success,
            "failed" => AlertTone.Danger,
            _ => AlertTone.Warning,
        };
        return Ui.Stack(12,
            Ui.Alert(tone, Loc.T(InstallLogic.StatusTitleKey(job)), InstallLogic.StatusBody(job, InstallLogic.RetryAsAdmin(job, Client.Install), (k, a) => Loc.T(k, a))),
            new LogBox { Text = string.Join("\n", job.Log) },
            job.Hint == "permission-denied" ? AdminFix() : null);
    }

    /// <summary>The command that gives this user the right to install without administrator rights, when there is one.</summary>
    private Node? AdminFix() => Client.Install?.AdminFixCommand is not { } fix ? null : Ui.Stack(8,
        Ui.Note(Loc.T("clients.admin.fixTip"), Ink.Secondary, 11),
        Ui.Split(Box(fix), Ui.Button(null, () => _ = CopyAsync(fix), icon: LucideIconKind.Copy, tip: Loc.T("common.copy")), top: true));

    private static Node Box(string command) => Ui.CodeBox(command, cls: "border border-border");

    private IEnumerable<Node?> Buttons(bool confirming, ClientInstallJobDto? job)
    {
        var install = Client.Install;
        switch (InstallLogic.FooterFor(confirming, job))
        {
            case InstallFooter.Confirm:
                yield return Ui.CancelButton();
                var command = InstallLogic.CommandFor(Mode, install);
                var admin = install?.NeedsAdmin == true;
                // No system prompt here (e.g. Linux without pkexec): the user runs it in a terminal.
                if (admin && install?.AdminAvailable != true)
                    yield return Ui.Button(Loc.T("clients.admin.copyCommand"), () => _ = CopyAsync("sudo " + command), ButtonVariant.Primary, LucideIconKind.Copy, enabled: command is not null, size: ControlSize.Medium);
                else
                    yield return Ui.Button(Loc.T(admin ? "clients.admin.start" : Mode == InstallSheetMode.Uninstall ? "clients.uninstall" : "clients.installStart"),
                        () => _ = RunAsync(InstallLogic.ActionName(Mode), admin), Mode == InstallSheetMode.Uninstall ? ButtonVariant.Danger : ButtonVariant.Primary,
                        admin ? LucideIconKind.ShieldAlert : null, loading: _starting, enabled: command is not null, size: ControlSize.Medium);
                break;
            case InstallFooter.Running:
                // An elevated command runs as root under the system prompt; it cannot be stopped from here.
                if (job?.Elevated != true)
                    yield return Ui.Button(Loc.T("clients.installStop"), () => _ = CancelAsync(), ButtonVariant.Danger, loading: _cancelling, size: ControlSize.Medium);
                yield return Ui.CancelButton(Loc.T("common.close"));
                break;
            default:
                yield return Ui.CancelButton(Loc.T("common.done"));
                if (job is not null && InstallLogic.RetryAsAdmin(job, install))
                    yield return Ui.Button(Loc.T("clients.admin.retry"), () => _ = RunAsync(job.Action, true), ButtonVariant.Primary, LucideIconKind.ShieldAlert, loading: _starting, size: ControlSize.Medium);
                break;
        }
    }

    private async Task RunAsync(string action, bool elevated)
    {
        _starting = true;
        Refresh();
        if (await Try(() => Page.Api.StartInstallAsync(Client.Kind, action, elevated)))
        {
            _started = true;
            Page.JobStarted();
        }
        _starting = false;
        Refresh();
    }

    private async Task CancelAsync()
    {
        _cancelling = true;
        Refresh();
        await Try(() => Page.Api.CancelInstallAsync(Client.Kind));
        _cancelling = false;
        Refresh();
    }

    // The run outlives the sheet, so its errors are said by the page's toasts.
    private async Task<bool> Try(Func<Task> work)
    {
        try
        {
            await work();
            return true;
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Feedback.Error(e.Message);
            return false;
        }
    }

    private async Task CopyAsync(string text)
    {
        if (await Platform.Clipboard.SetTextAsync(text)) Feedback.Info(Loc.T("common.copied"));
    }
}

/// <summary>A run's output: a scrolling box that stays at its end as lines arrive.</summary>
internal sealed partial class LogBox : View
{
    private readonly Ref<Element> _box = new();
    private string? _shown;

    public string Text { get; set; } = "";

    protected override Node Render()
    {
        if (_shown != Text)
        {
            _shown = Text;
            Root?.RequestAfterLayout(() =>
            {
                if (_box.Current?.ScrollController is { } scroll) scroll.JumpTo(0, scroll.MaxOffset.Y);
            });
        }
        return new Div
        {
            Ref = _box,
            Class = "max-h-[340px] min-h-40 min-w-0 overflow-y-auto overflow-x-hidden rounded-control border border-border bg-surface-muted px-3 py-2",
            Children = [new SelectableTextBlock(Text) { Class = "select-text whitespace-pre-wrap break-all font-mono text-[11px] leading-[18px] text-foreground" }],
        };
    }
}
