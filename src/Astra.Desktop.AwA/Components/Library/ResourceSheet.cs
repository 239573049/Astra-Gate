using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Library;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Library;

/// <summary>
/// The add / edit sheet of one library item (web <c>ResourceSheet</c>): the fields of its kind and, for each client, a switch for its user-wide file and
/// one for each project directory it can also be written into.
/// </summary>
public sealed partial class ResourceSheet : View
{
    private ResourceDraft? _draft;
    private string? _timeout;

    /// <summary>The library API.</summary>
    public LibraryApi Api { get; set; } = null!;

    /// <summary>Where the result is reported.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The kind's URL segment (<see cref="LibraryApi.Segments"/>).</summary>
    public string Segment { get; set; } = "instructions";

    /// <summary>The kind's library as it stands: the clients and projects an item can go into.</summary>
    public ResourceLibraryDto Library { get; set; } = null!;

    /// <summary>The item to edit; null = a new one.</summary>
    public ResourceItemDto? Existing { get; set; }

    /// <summary>The kind a URL segment stands for.</summary>
    public static string KindOf(string segment) => segment switch { "agents" => "agent", "commands" => "command", "hooks" => "hook", "env" => "env", _ => "instruction" };

    /// <inheritdoc />
    protected override Node Render()
    {
        var kind = KindOf(Segment);
        var d = _draft ??= new ResourceDraft(kind, Existing);
        var bodyLabel = Loc.T("library.field.body." + kind);
        return new Sheet
        {
            Title = Existing is null ? Loc.T("library.addTitle." + kind) : Loc.T("library.editTitle", ("name", Existing.Name)),
            Width = 580,
            Body = Ui.Stack(16,
            [
                Ui.Field(Loc.T("library.field.name"), Ui.TextBox(d.Name, v => { d.Name = v; Refresh(); }, mono: true, name: Loc.T("library.field.name")), Loc.T("library.nameHint." + kind)),
                kind is "agent" or "command" or "hook"
                    ? Ui.Field(Loc.T("library.field.description"), Ui.TextBox(d.Description, v => { d.Description = v; Refresh(); }, name: Loc.T("library.field.description"))) : null,
                .. kind == "hook" ? Hook(d) : [],
                Ui.Field(bodyLabel, kind is "hook" or "env"
                        ? Ui.TextBox(d.Body, v => { d.Body = v; Refresh(); }, mono: true, name: bodyLabel)
                        : Ui.Area(d.Body, v => { d.Body = v; Refresh(); }, kind == "instruction" ? 7 : 5, bodyLabel, mono: true),
                    kind == "command" ? Loc.T("library.field.commandArgsHint") : null),
                kind == "agent"
                    ? Ui.Field(Loc.T("library.field.model"), Ui.TextBox(d.Model, v => d.Model = v, mono: true, name: Loc.T("library.field.model"), placeholder: "gpt-5"), Loc.T("library.field.modelHint")) : null,
                Ui.Field(Loc.T("library.targets"), Ui.Stack(10, [.. Library.Clients.Select(Node? (c) => Client(d, c))]),
                    Loc.T(Library.Projects.Count > 0 ? "library.targetsHint" : "library.targetsHintNoProjects")),
                Ui.LabeledToggle(d.Enabled, v => { d.Enabled = v; Refresh(); }, Loc.T("library.enabled")),
            ]),
            Footer = [Ui.CancelButton(), Ui.AsyncButton(Loc.T("common.save"), () => GuardAsync(() => SaveAsync(d)), ButtonVariant.Primary, enabled: d.IsValid, size: ControlSize.Medium)],
        };
    }

    private Node?[] Hook(ResourceDraft d)
    {
        // What was typed stays as typed, also when it is no number yet.
        _timeout ??= d.Timeout > 0 ? d.Timeout.ToString(CultureInfo.InvariantCulture) : "";
        return
        [
            Ui.Field(Loc.T("library.field.event"), Ui.Row(0, Ui.Segmented(ResourceDraft.HookEvents.Select(e => (e, Loc.T("library.event." + e))),
                ResourceDraft.HookEvents.Contains(d.Event) ? d.Event : "turn-end", v => { d.Event = v; Refresh(); }, Loc.T("library.field.event"))), Loc.T("library.field.eventHint")),
            d.Event.Contains(':') || d.Event is not ("turn-end" or "prompt")
                ? Ui.Field(Loc.T("library.field.matcher"),
                    Ui.TextBox(d.Matcher, v => d.Matcher = v, mono: true, name: Loc.T("library.field.matcher"), placeholder: "shell | edit | startup|resume"),
                    Loc.T("library.field.matcherTools") + " " + Loc.T("library.field.matcherStarts"))
                : null,
            Ui.Field(Loc.T("library.field.timeout"), Ui.TextBox(_timeout, v =>
            {
                _timeout = v;
                d.Timeout = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : 0;
            }, mono: true, name: Loc.T("library.field.timeout"))),
        ];
    }

    private Node Client(ResourceDraft d, ResourceClientDto client) => new Div
    {
        Key = client.Kind,
        Class = "flex min-w-0 flex-col gap-1",
        Children =
        [
            Ui.Row(8, Ui.Text(SkillClientNames.Of(client.Kind), 12.5, weight: Weight.SemiBold), client.Detected ? null : Ui.Badge(Loc.T("library.undetected"))),
            Ui.Wrap(12, 4,
            [
                TargetToggle(d, client.Kind, "", Loc.T("library.userWide"), true),
                .. client.Project ? Library.Projects.Select(p => TargetToggle(d, client.Kind, p.Path, p.Name, p.Exists)) : [],
            ]),
        ],
    };

    private Node? TargetToggle(ResourceDraft d, string client, string project, string label, bool enabled)
    {
        var toggle = Ui.LabeledToggle(d.Targets.Contains((client, project)), on =>
        {
            if (on) d.Targets.Add((client, project));
            else d.Targets.Remove((client, project));
            Refresh();
        }, label, enabled: enabled);
        toggle.Key = "@" + project;
        return toggle;
    }

    private async Task SaveAsync(ResourceDraft d)
    {
        var saved = await Api.SaveAsync(Segment, Existing?.Id, d.ToBody());
        if (saved.LastError is { Count: > 0 } || saved.Targets.Any(t => t.State is "conflict" or "drifted")) Feedback.Error(Loc.T("library.toast.savedWithProblems"));
        else Feedback.Success(Loc.T("library.toast.saved", ("name", saved.Name)));
        CloseSheet();
    }
}
