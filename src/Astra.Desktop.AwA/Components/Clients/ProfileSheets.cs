using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// The profiles of the Clients page (web <c>ProfilesBar</c>): lists the saved profiles (active / drifted marks) with apply, overwrite, rename and delete, and
/// saves the clients' current setup under a new name; applying first shows a preview of what each client would do (<see cref="ApplyProfileSheet"/>). A profile
/// is switched through the regular enable / disable path on the server, so the original configs are backed up and restored as for any client switch.
/// </summary>
public sealed partial class ProfilesSheet : View
{
    private string _name = "";
    // The profile being renamed; null = saving a new one.
    private string? _renaming;
    private bool _busy;

    /// <summary>The profiles endpoints.</summary>
    public ProfilesApi Api { get; set; } = null!;

    /// <summary>Toasts and confirmations.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Render()
    {
        var query = Use(Api.Profiles());
        return new Sheet
        {
            Title = Loc.T("profiles.title"),
            Description = Loc.T("profiles.subtitle"),
            Width = 600,
            Body = Ui.Stack(16,
                query.HasData
                    ? query.Data is { Count: > 0 } list ? new Div { Class = "-mb-5", Children = [new SettingsGroup { Rows = [.. list.Select(Row)] }] } : Ui.Text(Loc.T("profiles.none"), 12, Ink.Secondary, wrap: true)
                    : query.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), query.Error?.Message) : Ui.Loading(3),
                Ui.Row(8,
                    Ui.TextBox(_name, v => _name = v, 220, Loc.T("profiles.name"), Loc.T("profiles.name"), submit: () => _ = SaveAsync(), size: ControlSize.Medium),
                    Ui.Button(Loc.T(_renaming is null ? "profiles.save" : "profiles.rename"), () => _ = SaveAsync(), ButtonVariant.Primary, loading: _busy, size: ControlSize.Medium))),
            Footer = [Ui.CancelButton(Loc.T("common.done"))],
        };
    }

    private Node Row(ProfileDto profile) => new SettingsRow
    {
        Key = profile.Id,
        LabelNode = Ui.Row(8, Ui.Text(profile.Name),
            profile.Active ? Ui.Badge(profile.Drifted ? Loc.T("profiles.active") + " · " + Loc.T("profiles.drifted") : Loc.T("profiles.active"), profile.Drifted ? Tone.Orange : Tone.Green) : null),
        Detail = Loc.T("profiles.clientCount", ("count", profile.Clients.Count)),
        Trailing =
        [
            Ui.Button(Loc.T("profiles.apply"), () => _ = Overlays.ShowAsync(() => new ApplyProfileSheet { Api = Api, Feedback = Feedback, Profile = profile }), ButtonVariant.Primary),
            Ui.Button(null, () => _ = OverwriteAsync(profile), icon: LucideIconKind.Save, tip: Loc.T("profiles.overwrite")),
            Ui.Button(null, () =>
            {
                (_renaming, _name) = (profile.Id, profile.Name);
                Refresh();
            }, icon: LucideIconKind.Pencil, tip: Loc.T("profiles.rename")),
            Ui.Button(null, () => _ = DeleteAsync(profile), icon: LucideIconKind.Trash2, tip: Loc.T("profiles.delete")),
        ],
    };

    private async Task SaveAsync()
    {
        var name = _name.Trim();
        if (name.Length == 0 || _busy) return;
        await RunAsync(async () =>
        {
            if (_renaming is { } id) await Api.UpdateAsync(id, name, overwrite: false);
            else await Api.SaveAsync(name);
            Feedback.Success(Loc.T("profiles.saved", ("name", name)));
            (_renaming, _name) = (null, "");
        });
    }

    private async Task OverwriteAsync(ProfileDto profile)
    {
        if (!await Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("profiles.overwriteConfirm", ("name", profile.Name)), null, Loc.T("profiles.overwrite")))) return;
        await RunAsync(async () =>
        {
            await Api.UpdateAsync(profile.Id, null, overwrite: true);
            Feedback.Success(Loc.T("profiles.saved", ("name", profile.Name)));
        });
    }

    private async Task DeleteAsync(ProfileDto profile)
    {
        if (!await Feedback.ConfirmAsync(new ConfirmRequest(Loc.T("profiles.deleteConfirm", ("name", profile.Name)), null, Loc.T("profiles.delete"), Destructive: true))) return;
        await RunAsync(async () =>
        {
            await Api.DeleteAsync(profile.Id);
            // Its name box would save a profile that is gone.
            if (_renaming == profile.Id) (_renaming, _name) = (null, "");
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        _busy = true;
        Refresh();
        try
        {
            await action();
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Feedback.Error(e.Message);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }
}

/// <summary>The preview of applying a profile (per client: what it would do), and the apply on confirm.</summary>
public sealed partial class ApplyProfileSheet : View
{
    private ProfilePlanDto? _plan;
    private string? _error;
    private bool _busy;

    /// <summary>The profiles endpoints.</summary>
    public ProfilesApi Api { get; set; } = null!;

    /// <summary>Toasts.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The profile to apply.</summary>
    public ProfileDto Profile { get; set; } = null!;

    /// <inheritdoc />
    protected override void Attached() => _ = LoadAsync();

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("profiles.previewTitle", ("name", Profile.Name)),
        Description = Loc.T("profiles.previewDetail"),
        Width = 620,
        Body = _plan is { } plan ? Plan(plan) : _error is { } error ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), error) : Ui.Loading(4),
        Footer = [Ui.CancelButton(), Ui.Button(Loc.T("profiles.apply"), () => _ = ApplyAsync(), ButtonVariant.Primary, loading: _busy, enabled: _plan is not null, size: ControlSize.Medium)],
    };

    /// <summary>One row per client that would change, then what the profile named that no longer exists.</summary>
    public static Node Plan(ProfilePlanDto plan)
    {
        var changing = plan.Steps.Where(s => s.Action != "unchanged").ToList();
        return Ui.Stack(16,
            changing.Count == 0 ? Ui.Alert(AlertTone.Info, Loc.T("profiles.nothing")) : new Div
            {
                Class = "-mb-5",
                Children = [new SettingsGroup { Rows = [.. changing.Select(s => new SettingsRow { Key = s.Kind, Label = s.Name, Detail = StepDetail(s), Trailing = [Ui.Badge(Loc.T("profiles.action." + s.Action), ToneOf(s.Action))] })] }],
            },
            plan.Dropped.Count > 0 ? Ui.Alert(AlertTone.Warning, Loc.T("profiles.dropped"), string.Join("\n", plan.Dropped.Select(DropText))) : null);
    }

    private async Task LoadAsync()
    {
        try { _plan = await Api.PreviewAsync(Profile.Id); }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException) { _error = e.Message; }
        Refresh();
    }

    private async Task ApplyAsync()
    {
        if (_busy) return;
        _busy = true;
        Refresh();
        try
        {
            var result = await Api.ApplyAsync(Profile.Id);
            if (IsMounted) CloseSheet(true);
            var skipped = result.Steps.Count(s => s.Action is "skipped" or "failed");
            Feedback.Success(skipped > 0 ? Loc.T("profiles.appliedPartial", ("name", Profile.Name), ("count", skipped)) : Loc.T("profiles.applied", ("name", Profile.Name)));
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Feedback.Error(e.Message);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private static Tone ToneOf(string action) => action switch
    {
        "enable" => Tone.Green,
        "update" => Tone.Accent,
        "disable" or "skipped" => Tone.Orange,
        "failed" => Tone.Red,
        _ => Tone.Neutral,
    };

    private static string? StepDetail(ProfileStepDto s)
    {
        var parts = new List<string>();
        if (s.Reason is { } reason) parts.Add(s.Action == "failed" ? reason : Loc.T("profiles.reason." + reason));
        if (s.Changes.Count > 0) parts.Add(string.Join(", ", s.Changes.Select(c => c.KeyPath)));
        foreach (var n in s.Notes) parts.Add(n.StartsWith("drifted:", StringComparison.Ordinal) ? Loc.T("profiles.drift", ("key", n["drifted:".Length..])) : n);
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static string DropText(ProfileDropDto d)
        => $"{d.Kind}: {(d.What == "provider" ? Loc.T($"profiles.drop.provider.{d.Reason}", ("id", d.Id)) : Loc.T($"profiles.drop.{d.What}", ("id", d.Id)))}";
}
