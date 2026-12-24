using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Library;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Skills;

/// <summary>
/// Installs Skills from a Git repository or a folder (web <c>SkillInstallSheet</c>): look into the source first, pick, then install and optionally
/// switch clients on. Only offered on the machine Astra runs on (the server refuses it elsewhere).
/// </summary>
public sealed partial class SkillInstallSheet : View
{
    private readonly HashSet<string> _picked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _clients = new(StringComparer.Ordinal);
    private string _kind = "git";
    private string _repo = "";
    private string _ref = "";
    private string _dir = "";
    private SkillProbeResultDto? _found;
    private string? _error;

    /// <summary>The Skills API.</summary>
    public SkillsApi Api { get; set; } = null!;

    /// <summary>Where the result is reported.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The library as it stands: the clients a Skill can be switched on for.</summary>
    public SkillLibraryDto Library { get; set; } = null!;

    private bool Git => _kind == "git";

    private string Source => Git ? _repo : _dir;

    /// <inheritdoc />
    protected override Node Render() => new Sheet
    {
        Title = Loc.T("skills.install.title"),
        Description = Loc.T("skills.install.localOnly"),
        Width = 540,
        Body = Ui.Stack(16,
            Ui.Row(0, Ui.Segmented([("git", Loc.T("skills.install.kind.git")), ("local", Loc.T("skills.install.kind.local"))], _kind, v =>
            {
                _kind = v;
                _found = null;
                Refresh();
            }, Loc.T("skills.install.title"))),
            Git
                ? Keyed("git", Ui.Stack(16,
                    Ui.Field(Loc.T("skills.install.repo"), Ui.TextBox(_repo, v => { _repo = v; Refresh(); }, mono: true, name: Loc.T("skills.install.repo"), placeholder: "https://github.com/owner/skills"),
                        Loc.T("skills.install.repoHint")),
                    Ui.Field(Loc.T("skills.install.ref"), Ui.TextBox(_ref, v => _ref = v, name: Loc.T("skills.install.ref"), placeholder: Loc.T("skills.install.refPlaceholder")))))
                : Keyed("local", Ui.Field(Loc.T("skills.install.dir"),
                    Ui.TextBox(_dir, v => { _dir = v; Refresh(); }, mono: true, name: Loc.T("skills.install.dir"), placeholder: "/Users/me/skills"))),
            Ui.Row(0, Ui.AsyncButton(Loc.T("skills.install.probe"), LookAsync, enabled: Source.Trim().Length > 0)),
            _error is { } error ? Ui.Text(error, 12, Ink.Danger, wrap: true) : null,
            _found is { } found ? Results(found) : null),
        Footer =
        [
            Ui.CancelButton(),
            Ui.AsyncButton(Loc.T("skills.install.submit", ("n", _found is null ? 0 : _picked.Count)), InstallAsync, ButtonVariant.Primary, enabled: _found is not null && _picked.Count > 0, size: ControlSize.Medium),
        ],
    };

    private static Node Keyed(string key, Node node)
    {
        node.Key = key;
        return node;
    }

    private Node Results(SkillProbeResultDto found) => Ui.Stack(16,
        Ui.Field(Loc.T("skills.install.found", ("n", found.Skills.Count)), Ui.Card(Ui.Stack(0, [.. found.Skills.Select(Candidate)]))),
        Ui.Field(Loc.T("skills.install.apply"), Ui.Wrap(16, 8, [.. Library.Targets.Where(t => t is { Supported: true, Detected: true }).Select(Client)])));

    private Node? Candidate(SkillCandidateDto c)
    {
        var usable = c.Status is "new" or "exists";
        return new Div
        {
            Key = c.Name,
            Class = usable ? "flex min-w-0 flex-col gap-0.5 px-3 py-2" : "flex min-w-0 flex-col gap-0.5 px-3 py-2 opacity-60",
            Children =
            [
                Ui.Row(8,
                    new Checkbox { Checked = _picked.Contains(c.Name), Disabled = !usable, Rest = Ui.Named(c.Name), CheckedChanged = on => Set(_picked, c.Name, on) },
                    Ui.Text(c.Name, 13, weight: Weight.SemiBold),
                    c.Status == "new" ? null : Ui.Badge(
                        Loc.T("skills.status." + c.Status) + (c.Reason is { Length: > 0 } reason ? " · " + Loc.T(reason == "size" ? "skills.reason.size" : "skills.reason.name") : ""),
                        c.Status == "exists" ? Tone.Green : Tone.Orange)),
                c.Description.Length > 0 ? Ui.Text(c.Description, 11.5, Ink.Secondary, wrap: true) : null,
            ],
        };
    }

    private Node? Client(SkillTargetDto t) => Keyed(t.Kind, Ui.Check(_clients.Contains(t.Kind), on => Set(_clients, t.Kind, on),
        SkillClientNames.Of(t.Kind) + (t.ReadsShared ? " · " + Loc.T("skills.badge.shared") : "")));

    private void Set(HashSet<string> set, string value, bool on)
    {
        if (on) set.Add(value);
        else set.Remove(value);
        Refresh();
    }

    private async Task LookAsync()
    {
        var kind = _kind;
        _error = null;
        _found = null;
        Refresh();
        try
        {
            var result = await Api.ProbeAsync(kind, Source, Git ? _ref : null);
            // The user turned to the other kind of source meanwhile: this answer is not for what is shown.
            if (kind != _kind) return;
            _found = result;
            _picked.Clear();
            _picked.UnionWith(result.Skills.Where(c => c.Status == "new").Select(c => c.Name));
        }
        catch (ApiException e)
        {
            _error = e.Message;
        }
        Refresh();
    }

    private async Task InstallAsync()
    {
        if (_found is not { } found) return;
        try
        {
            var outcomes = await Api.InstallAsync(found.ProbeId, _picked, _clients);
            SkillOutcomes.Report(Feedback, outcomes, Loc.T("skills.toast.installed", ("n", outcomes.Count)));
            CloseSheet();
        }
        catch (ApiException e)
        {
            _error = e.Message;
            Refresh();
        }
    }
}
