using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Mcp;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Mcp;

/// <summary>
/// "Import existing" (web <c>useLocalMcpCandidates</c> / <c>useImportLocalMcp</c>): the MCP entries the clients already have that Astra did not write.
/// Importing takes one over — Astra manages it from then on, and removing it from Astra puts the user's own entry back.
/// </summary>
public sealed partial class LocalMcpImportSheet : View
{
    private readonly HashSet<LocalMcpCandidateDto> _chosen = [];
    private List<LocalMcpCandidateDto>? _candidates;
    private string? _error;

    /// <summary>What is written into clients.</summary>
    public ClientMcpApi Api { get; set; } = null!;

    /// <summary>Where the result is reported.</summary>
    public IFeedback Feedback { get; set; } = null!;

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
            _candidates = await Api.CandidatesAsync();
        }
        catch (ApiException e)
        {
            _error = e.Message;
        }
        Refresh();
    }

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("mcp.local.importTitle"),
        Description = Loc.T("mcp.local.importHint"),
        Width = 600,
        Body = new Div
        {
            Class = "max-h-[420px] overflow-y-auto",
            Children =
            [
                _error is { } error ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), error)
                    : _candidates is not { } candidates ? Ui.Loading()
                    : Ui.Stack(8,
                    [
                        Ui.Text(Loc.T("mcp.local.importSecrets"), 11.5, Ink.Muted, wrap: true),
                        candidates.Count == 0 ? Ui.Text(Loc.T("mcp.local.importEmpty"), 12, Ink.Secondary) : null,
                        .. candidates.Select(Candidate),
                    ]),
            ],
        },
        Footer =
        [
            Ui.CancelButton(Loc.T("common.close")),
            Ui.AsyncButton(Loc.T("mcp.local.importRun"), () => GuardAsync(ImportAsync), ButtonVariant.Primary, enabled: _chosen.Count > 0, size: ControlSize.Medium),
        ],
    };

    private Node? Candidate(LocalMcpCandidateDto c)
    {
        var importable = c.Importable && !c.Taken;
        var note = importable ? c.Summary : c.Taken ? Loc.T("mcp.local.importTaken") : c.Reason;
        var line = Ui.Stack(2,
            Ui.LabeledToggle(_chosen.Contains(c), on =>
            {
                if (on) _chosen.Add(c);
                else _chosen.Remove(c);
                Refresh();
            }, $"{LocalMcpDraft.ClientName(c.Kind)} · {c.Name}", enabled: importable),
            string.IsNullOrEmpty(note) ? null : Ui.Text(note, 11.5, Ink.Muted, mono: importable, wrap: true));
        line.Key = $"{c.Kind}/{c.Name}";
        return line;
    }

    private async Task ImportAsync()
    {
        var result = await Api.ImportAsync(_chosen);
        Feedback.Success(Loc.T("mcp.local.importDone", ("count", result.Imported.Count)));
        if (result.Skipped.Count > 0)
            Feedback.Info(Loc.T("mcp.local.importSkipped", ("count", result.Skipped.Count), ("reasons", string.Join("; ", result.Skipped.Select(s => $"{s.Name}: {s.Reason}")))));
        CloseSheet();
    }
}
