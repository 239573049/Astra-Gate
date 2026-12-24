using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Library;
using Astra.Desktop.Core.Settings;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Skills;

/// <summary>
/// Previews what moving Skills into Astra will do (web <c>SkillMigrateSheet</c>) — nothing changes until the button — and asks which copy to keep when
/// copies of one name differ. A Skill the library already has is migrated to the library's version (the others are backed up).
/// </summary>
public sealed partial class SkillMigrateSheet : View
{
    private readonly Dictionary<string, string> _keep = new(StringComparer.Ordinal);
    private List<SkillMigratePreviewItemDto>? _items;
    private string? _error;

    /// <summary>The Skills API.</summary>
    public SkillsApi Api { get; set; } = null!;

    /// <summary>Where the result is reported.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The Skills to move.</summary>
    public IReadOnlyList<string> Names { get; set; } = [];

    /// <summary>Astra's Skills directory; the originals are kept in the backups beside it.</summary>
    public string LibraryDir { get; set; } = "";

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _items = await Api.MigratePreviewAsync(Names);
        }
        catch (ApiException e)
        {
            _error = e.Message;
        }
        Refresh();
    }

    private bool Decided(SkillMigratePreviewItemDto item) => !item.Conflict || _keep.ContainsKey(item.Name);

    /// <inheritdoc />
    protected override Node Render()
    {
        var items = _items ?? [];
        var ready = items.Count(Decided);
        return new Sheet
        {
            Title = Loc.T("skills.migrate.title"),
            Description = Loc.T("skills.migrate.lead"),
            Width = 580,
            Body = Ui.Stack(16,
            [
                _error is { } error ? Ui.Text(error, 12, Ink.Danger, wrap: true) : null,
                _items is null && _error is null ? Ui.Loading(3) : null,
                .. items.Select(Item),
                items.Count > 0 ? Ui.Text(Loc.T("skills.migrate.backup", ("dir", BackupsDir(LibraryDir))), 11, Ink.Muted, wrap: true) : null,
            ]),
            Footer =
            [
                Ui.CancelButton(),
                Ui.AsyncButton(Loc.T("skills.migrate.submit", ("n", ready)), MigrateAsync, ButtonVariant.Primary, enabled: ready > 0 && ready == items.Count, size: ControlSize.Medium),
            ],
        };
    }

    private Node? Item(SkillMigratePreviewItemDto item)
    {
        var field = Ui.Field(item.Name, Ui.Card(Ui.Pad(item.Conflict ? Conflict(item) : Settled(item), 12, 8)));
        field.Key = item.Name;
        return field;
    }

    private Node Conflict(SkillMigratePreviewItemDto item) => Ui.Stack(12,
        Ui.Text(Loc.T("skills.migrate.keep"), 12, Ink.Secondary, wrap: true),
        Ui.Choice(item.Locations.Select(l => (l.Path, $"{l.Path}  ·  {Loc.T("skills.migrate.modified", ("time", SettingsFormat.DateTime(l.Modified, Loc.Language)))}")),
            _keep.GetValueOrDefault(item.Name), v => { _keep[item.Name] = v; Refresh(); }, null, item.Name, Loc.T("skills.migrate.needsChoice")),
        Ui.Text(Loc.T("skills.migrate.keepHint"), 11, Ink.Muted, wrap: true));

    private static Node Settled(SkillMigratePreviewItemDto item) => Ui.Stack(12,
    [
        .. item.Locations.Select(Node? (l) => new Div
        {
            Key = l.Path,
            Children = [Ui.Row(8, Ui.Text(l.Path, 12, mono: true), Ui.Badge(Loc.T(item.InLibrary ? "skills.found.inLibrary" : "skills.migrate.noConflict"), Tone.Green))],
        }),
        item.InLibrary ? Ui.Text(Loc.T("skills.migrate.inLibrary"), 11, Ink.Muted, wrap: true) : null,
    ]);

    private async Task MigrateAsync()
    {
        try
        {
            var outcomes = await Api.MigrateAsync((_items ?? []).Where(Decided).Select(i => new SkillMigrateItemDto(i.Name, i.InLibrary ? "library" : _keep.GetValueOrDefault(i.Name))));
            SkillOutcomes.Report(Feedback, outcomes, Loc.T("skills.toast.migrated", ("n", outcomes.Count)));
            CloseSheet();
        }
        catch (ApiException e)
        {
            _error = e.Message;
            Refresh();
        }
    }

    /// <summary>…/library/skills → …/backups/library, where the originals are kept.</summary>
    private static string BackupsDir(string libraryDir)
    {
        var skills = libraryDir.TrimEnd('/', '\\');
        var root = Path.GetDirectoryName(Path.GetDirectoryName(skills)) ?? skills;
        return Path.Combine(root, "backups", "library");
    }
}
