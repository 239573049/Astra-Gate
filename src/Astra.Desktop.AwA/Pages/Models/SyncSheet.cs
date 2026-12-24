using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Models;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Pages.Models;

/// <summary>What the catalog sync has fetched and what is ticked; outlives its sheet when the page keeps it.</summary>
public sealed class SyncSession
{
    /// <summary>The pending changes; null before "check for updates".</summary>
    public SyncPreviewDto? Preview { get; set; }

    /// <summary>Why the check failed.</summary>
    public string? Error { get; set; }

    /// <summary>A check is running.</summary>
    public bool Loading { get; set; }

    /// <summary>The ticked changes.</summary>
    public SyncSelection Selection { get; set; } = new();

    /// <summary>The models whose changes are folded away.</summary>
    public HashSet<string> Collapsed { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// "Sync model catalog" (web <c>SyncSheet</c>): fetches the models.dev preview when asked to, lists the pending changes by model with tri-state checkboxes and
/// a leaf diff per change, and applies the ticked ones. A change that would overwrite the user's edit starts unticked and says so.
/// </summary>
public sealed partial class SyncSheet : View
{
    private SyncSession? _own;
    private bool _applying;

    /// <summary>The app's services.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The state to show; null = a fresh one for this sheet.</summary>
    public SyncSession? Session { get; set; }

    private SyncSession State => Session ?? (_own ??= new SyncSession());

    /// <inheritdoc />
    protected override Node Render()
    {
        var s = State;
        return new Sheet
        {
            Title = Loc.T("models.sync"),
            Description = Loc.T("models.syncDetail"),
            Width = 720,
            Body = s switch
            {
                { Loading: true } => Ui.Loading(4),
                { Error: { } error } => Ui.Alert(AlertTone.Danger, Loc.T("common.error"), error),
                { Preview: null } => new Div { Class = "flex justify-center py-6", Children = [Ui.Button(Loc.T("models.sync.check"), Load, ButtonVariant.Primary, size: ControlSize.Medium)] },
                { Preview.Changes.Count: 0 } => Ui.Alert(AlertTone.Success, Loc.T("models.sync.none")),
                { Preview: { } preview } => Changes(preview.Changes),
            },
            FooterLeading = Ui.Button(Loc.T("common.refresh"), Load, ButtonVariant.Ghost, loading: s.Loading, size: ControlSize.Medium),
            Footer =
            [
                Ui.CancelButton(),
                Ui.Button(Loc.T("models.sync.apply", ("count", s.Selection.Count)), Apply, ButtonVariant.Primary, loading: _applying, enabled: s.Selection.Count > 0, size: ControlSize.Medium),
            ],
        };
    }

    private async void Load()
    {
        var s = State;
        if (s.Loading) return;
        s.Loading = true;
        s.Error = null;
        Refresh();
        try
        {
            s.Preview = await Context.Api.PostAsync<SyncPreviewDto>("/api/models/sync/preview");
            s.Selection = new SyncSelection(s.Preview is null ? [] : ModelSync.InitialSelection(s.Preview));
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            // Like the web's failed mutation, which has no data: the old list and its ticks go.
            s.Error = e.Message;
            s.Preview = null;
            s.Selection = new SyncSelection();
        }
        finally
        {
            s.Loading = false;
            Refresh();
        }
    }

    private async void Apply()
    {
        var s = State;
        if (_applying || s.Selection.Count == 0) return;
        _applying = true;
        Refresh();
        try
        {
            var result = await Context.Api.PostAsync<SyncApplyRequest, SyncApplyResult>("/api/models/sync/apply", new SyncApplyRequest { ChangeIds = s.Selection.Ids() });
            ModelQueries.Invalidate(Context.Queries);
            Context.Feedback.Success(Loc.T("models.sync.applied", ("count", result?.Applied ?? 0)));
            s.Preview = null;
            s.Selection = new SyncSelection();
            CloseSheet();
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            Context.Feedback.Error(e.Message);
        }
        finally
        {
            _applying = false;
            Refresh();
        }
    }

    // ---------- the list ----------

    private Node Changes(List<SyncChangeDto> changes)
    {
        var groups = ModelSync.Group(changes);
        return Ui.Card(Ui.Stack(0,
            new Div
            {
                Class = "flex min-w-0 flex-row items-center gap-3 px-4 py-2",
                Children = [Check([.. changes.Select(c => c.Id)], Loc.T("models.sync.selectAll")), Ui.Text(State.Selection.Summary(changes.Count, groups.Count), 11, Ink.Muted)],
            },
            Ui.Divider(),
            new Div { Class = "max-h-[480px] overflow-y-auto", Children = [Ui.Divided(groups.Select(Group))] }));
    }

    /// <summary>A checkbox over <paramref name="ids"/>: it shows how many of them are ticked, a click ticks or clears them all.</summary>
    private Node Check(IReadOnlyCollection<string> ids, string name)
    {
        var state = State.Selection.StateOf(ids);
        return new Checkbox
        {
            Checked = state == CheckState.Checked,
            Indeterminate = state == CheckState.Mixed,
            Rest = new AttributeDictionary { ["aria-label"] = name },
            CheckedChanged = _ =>
            {
                State.Selection.Toggle(ids);
                Refresh();
            },
        };
    }

    private static Node Line(Node check, Node content, string? key = null)
        => new Div { Key = key, Class = "flex min-w-0 flex-row items-start gap-3", Children = [new Div { Class = "mt-0.5 flex shrink-0", Children = [check] }, new Div { Class = "min-w-0 flex-1", Children = [content] }] };

    private Node Group(SyncGroup group)
    {
        var open = !State.Collapsed.Contains(group.ModelId);
        var model = Ui.Tip(group.ModelId, Ui.Text(group.ModelId, 12, weight: Weight.Medium, mono: true));
        return new Div
        {
            Key = group.ModelId,
            Class = "min-w-0 px-4 py-2.5",
            Children =
            [
                Line(Check(group.Ids, group.ModelId), group.IsSingle ? Ui.Stack(6, model, Change(group.Items[0])) : Ui.Pressable(new Div
                {
                    Class = "flex min-w-0 flex-row items-center gap-1",
                    Children =
                    [
                        Ui.Icon(LucideIconKind.ChevronRight, 14, Ink.Muted, open ? "rotate-90 transition-transform" : "transition-transform"),
                        Ui.Grow(model),
                        Ui.Text(Loc.T("models.sync.groupCount", ("n", group.Items.Count)), 11, Ink.Muted, cls: "ml-2 shrink-0"),
                    ],
                }, () =>
                {
                    if (!State.Collapsed.Remove(group.ModelId)) State.Collapsed.Add(group.ModelId);
                    Refresh();
                }, name: group.ModelId)),
                group.IsSingle || !open ? null : new Div
                {
                    Class = "mt-2 ml-7 flex min-w-0 flex-col gap-2 border-l border-border pl-3",
                    Children = [.. group.Items.Select(c => Line(Check([c.Id], $"{group.ModelId} {ModelSync.Label(c)}"), Change(c), c.Id))],
                },
            ],
        };
    }

    private static Node Change(SyncChangeDto change) => Ui.Stack(4,
        Ui.Wrap(4, 4,
            Ui.Badge(ModelSync.Label(change), change.Kind == "new_model" ? Tone.Green : Tone.Neutral),
            change.SkippedBecauseUserModified ? Ui.Badge(Loc.T("models.sync.userModified"), Tone.Orange) : null),
        change.Kind == "new_model" ? null : Diff(change.Before, change.After));

    private static Node Diff(JsonNode? before, JsonNode? after)
    {
        var lines = ModelSync.DiffLines(before, after);
        var hidden = lines.Count - ModelSync.DiffLinesShown;
        return Ui.Tip(ModelSync.Tooltip(before, after), Ui.Stack(2,
        [
            .. lines.Take(ModelSync.DiffLinesShown).Select(line =>
            {
                var row = Ui.Row(6,
                    line.Path.Length == 0 ? null : Mono(line.Path, Ink.Secondary),
                    line.Before is null ? null : Mono(SyncDiffLine.LeafText(line.Before), Ink.Danger, "line-through opacity-80"),
                    line.Before is null || line.After is null ? null : Mono("→", Ink.Secondary),
                    line.After is null ? null : Mono(SyncDiffLine.LeafText(line.After), Ink.Success));
                row.Key = line.Path;
                return (Node?)row;
            }),
            hidden > 0 ? Mono(Loc.T("models.sync.more", ("n", hidden)), Ink.Secondary) : null,
        ]));
    }

    private static Node Mono(string text, Ink ink, string? cls = null) => Ui.Text(text, 11, ink, mono: true, cls: cls);
}
