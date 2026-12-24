using Astra.Api.Contracts;
using Astra.Desktop.Components.ProviderDetail;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;

namespace Astra.Desktop.Components.Providers;

/// <summary>
/// "Import providers from other apps" (ImportProvidersSheet.tsx): previews a read-only scan (the server never sends keys, only masks), lets the user
/// tick entries (only brand-new ones start ticked) and imports them; a 409 means a source changed since the preview, so the server's message is shown
/// and the scan repeats. Rules in <see cref="ImportLogic"/>.
/// </summary>
internal sealed partial class ImportProvidersSheet : View
{
    private HashSet<string> _selected = new(StringComparer.Ordinal);
    private DateTimeOffset? _scan;
    private string _query = "";
    private string? _error;
    private bool _importing;

    /// <summary>The page.</summary>
    public IProviderSheetHost Host { get; set; } = null!;

    private Query<List<ImportSourceDto>> Sources => Host.Queries.ImportSources;

    // The scan runs only while the sheet is open.
    protected override void Attached()
    {
        Sources.Enabled = true;
        var sources = Sources;
        Watch(sources, nameof(sources.IsFetching));
        OnDetach(() => sources.Enabled = false);
    }

    protected override Node Render()
    {
        var q = Use(Sources, _ => Sources.DataUpdatedAt);
        // Every (re)scan resets the selection to the defaults: only brand-new, enabled entries are ticked.
        if (q.DataUpdatedAt != _scan)
        {
            _scan = q.DataUpdatedAt;
            _selected = ImportLogic.DefaultSelection(q.Data);
        }
        var chosen = ImportLogic.Chosen(q.Data, _selected).Count;
        return new Sheet
        {
            Title = Loc.T("import.title"),
            Description = Loc.T("import.detail"),
            Width = 680,
            Body = Ui.Stack(16,
                Ui.TextBox(_query, v =>
                {
                    _query = v;
                    Refresh();
                }, name: Loc.T("import.search"), placeholder: Loc.T("import.search"), size: ControlSize.Medium, icon: LucideIconKind.Search),
                _error is null ? null : ProviderUi.Failure(_error),
                q.IsError ? ProviderUi.Failure(q.Error?.Message) : null,
                !q.HasData && !q.IsError ? Ui.Loading(3) : null,
                q.Data is { Count: > 0 } sources ? new Div { Class = "flex max-h-[460px] min-w-0 flex-col gap-4 overflow-y-auto pr-1", Children = [.. sources.Select(Source)] } : null,
                ProviderUi.Hint(Loc.T("import.footnote"))),
            Footer =
            [
                Ui.Button(Loc.T("import.rescan"), () => _ = Sources.RefetchAsync(), icon: LucideIconKind.RefreshCw, enabled: !q.IsFetching && !_importing, size: ControlSize.Medium),
                Ui.Button(Loc.T("import.selected", ("count", chosen)), () => _ = SubmitAsync(), ButtonVariant.Primary, enabled: chosen > 0 && !_importing, size: ControlSize.Medium),
            ],
        };
    }

    private Node Source(ImportSourceDto source)
    {
        var items = source.Items.Where(c => ImportLogic.Matches(c, _query)).ToList();
        return new Div
        {
            Key = source.Id,
            Class = "min-w-0",
            Children =
            [
                new Div
                {
                    Class = "mb-1.5 ml-1 flex min-w-0 flex-row items-center gap-2",
                    Children =
                    [
                        Ui.Text(source.Name, 13, weight: Weight.Medium, cls: "shrink-0"),
                        string.IsNullOrEmpty(source.Path) ? null : ProviderUi.Trimmed(Loc.T("import.path", ("path", source.Path)), Ui.Text(source.Path, 11, Ink.Muted, mono: true)),
                    ],
                },
                !string.IsNullOrEmpty(source.Error) ? Ui.Alert(AlertTone.Danger, Loc.T("import.sourceError", ("error", source.Error)))
                    : !source.Found ? ProviderUi.Secondary(Loc.T("import.notFound"), "ml-1")
                    : items.Count == 0 ? ProviderUi.Secondary(Loc.T(_query.Trim().Length > 0 ? "import.noMatch" : "import.noItems"), "ml-1")
                    : Ui.Card(Ui.Divided(items.Select(Row))),
            ],
        };
    }

    private Node Row(ImportCandidateDto c)
    {
        var enabled = ImportLogic.Selectable(c);
        var key = ImportLogic.Key(c);
        var protocols = ImportLogic.ProtocolsLine(c);
        return ImportRow.Create(key, c.Name, enabled, _selected.Contains(key), on =>
            {
                if (on) _selected.Add(key);
                else _selected.Remove(key);
                Refresh();
            },
            Ui.Badge(Loc.T("import.status." + c.Status), ImportRow.Tone(ImportLogic.ToneOf(c.Status))), c.FromApp,
            protocols.Length > 0 ? ProviderUi.Trimmed(protocols, Ui.Text(protocols, 11, Ink.Muted, mono: true)) : null,
            Ui.Row(12,
                Ui.Text(c.HasKey ? c.KeyMasked ?? "••••" : Loc.T("import.noKey"), 11, Ink.Muted, mono: true),
                c.Models.Count > 0 ? Ui.Text(Loc.T("import.models", ("count", c.Models.Count)), 11, Ink.Muted) : null,
                string.IsNullOrEmpty(c.TemplateId) ? null : Ui.Text(Loc.T("import.template", ("id", c.TemplateId)), 11, Ink.Muted)),
            ImportLogic.Hint(c) is { } hint ? ProviderUi.Hint(hint, Ink.Secondary, "mt-0.5") : null,
            c.IgnoredFields.Count > 0 ? ProviderUi.Hint(Loc.T("import.ignored", ("fields", string.Join(", ", c.IgnoredFields))), Ink.Warning, "mt-0.5") : null);
    }

    private async Task SubmitAsync()
    {
        var chosen = ImportLogic.Chosen(Sources.Data, _selected);
        if (chosen.Count == 0) return;
        _error = null;
        _importing = true;
        Refresh();
        try
        {
            if (await Host.Queries.ImportAsync(chosen) is { } result) Host.Feedback.Success(ImportLogic.DoneText(result));
            CloseSheet();
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            // A 409 means a source changed since the preview: show the server's message and rescan.
            _error = e.Message;
            _ = Sources.RefetchAsync();
        }
        finally
        {
            _importing = false;
            Refresh();
        }
    }
}

/// <summary>One tickable entry of the import and the backup preview: name, badge, and lines of facts under it.</summary>
internal static class ImportRow
{
    public static Node Create(string key, string name, bool enabled, bool ticked, Action<bool> tick, Node badge, string? origin, params Node?[] lines) => new Div
    {
        Key = key,
        Class = enabled ? "flex min-w-0 flex-row items-start gap-3 px-4 py-3" : "flex min-w-0 flex-row items-start gap-3 px-4 py-3 opacity-60",
        Children =
        [
            new Div { Class = "mt-0.5 shrink-0", Children = [ProviderUi.Tick(ticked && enabled, tick, name, enabled)] },
            Ui.Grow(Ui.Stack(2,
            [
                Ui.Row(8, ProviderUi.Trimmed(name, Ui.Text(name, 13, weight: Weight.Medium)), badge, string.IsNullOrEmpty(origin) ? null : Ui.Text(origin, 11, Ink.Muted, cls: "shrink-0")),
                .. lines,
            ])),
        ],
    };

    public static Tone Tone(ImportTone tone) => tone switch
    {
        ImportTone.Green => Kit.Tone.Green,
        ImportTone.Orange => Kit.Tone.Orange,
        ImportTone.Red => Kit.Tone.Red,
        ImportTone.Neutral => Kit.Tone.Neutral,
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };
}
