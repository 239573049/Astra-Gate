using System.ComponentModel;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Plugins;

namespace Astra.Desktop.Components.Plugins;

/// <summary>A sheet of the Plugins page: open while the page model's flag says so, busy while an action of its runs.</summary>
internal abstract partial class PluginSheet : View
{
    /// <summary>The page model.</summary>
    public PluginsPageModel Model { get; set; } = null!;

    /// <summary>An action is running.</summary>
    protected bool Busy { get; private set; }

    /// <summary>Whether the page model still wants this sheet.</summary>
    protected abstract bool Wanted { get; }

    /// <inheritdoc />
    protected override void Attached()
    {
        void Changed(object? sender, PropertyChangedEventArgs e)
        {
            if (Wanted) Refresh();
            else CloseSheet();
        }
        Model.PropertyChanged += Changed;
        OnDetach(() => Model.PropertyChanged -= Changed);
    }

    /// <summary>Runs <paramref name="work"/> once at a time; failures are the page model's to report and leave the sheet open.</summary>
    protected async void Run(Func<Task> work)
    {
        if (Busy) return;
        Busy = true;
        Refresh();
        try
        {
            await work();
        }
        finally
        {
            Busy = false;
            Refresh();
        }
    }
}

/// <summary>Installs a plugin by its npm name, git address or folder (web <c>AddPluginSheet</c>).</summary>
internal sealed partial class AddPluginSheet : PluginSheet
{
    private string _spec = "";

    /// <inheritdoc />
    protected override bool Wanted => Model.Adding;

    /// <inheritdoc />
    protected override Node Render()
    {
        void Submit()
        {
            if (!string.IsNullOrWhiteSpace(_spec)) Run(() => Model.AddAsync(_spec));
        }
        return new Sheet
        {
            Title = Loc.T("plugins.addTitle"),
            Description = Loc.T("plugins.addDetail"),
            Body = Ui.Stack(16,
                Ui.Field(Loc.T("plugins.spec"), Ui.TextBox(_spec, v =>
                {
                    _spec = v;
                    Refresh();
                }, name: Loc.T("plugins.spec"), placeholder: "@astragate-community/middleware-word-guard", mono: true, submit: Submit, autoFocus: true, size: ControlSize.Medium), Loc.T("plugins.specHint")),
                Ui.Alert(AlertTone.Warning, Loc.T("plugins.trustTitle"), Loc.T("plugins.trustDetail"))),
            Footer = [Ui.Button(Loc.T("plugins.install"), Submit, ButtonVariant.Primary, loading: Busy, enabled: !Busy && !string.IsNullOrWhiteSpace(_spec), size: ControlSize.Medium)],
        };
    }
}

/// <summary>Takes over the plugins (and on request the sign-ins) of a magpie installation on this computer (web <c>ImportMagpieSheet</c>).</summary>
internal sealed partial class ImportMagpieSheet : PluginSheet
{
    private bool _signIns;

    /// <inheritdoc />
    protected override bool Wanted => Model.Importing;

    /// <inheritdoc />
    protected override Node Render()
    {
        var q = Use(Model.Api.MagpiePreview);
        var p = q.Data;
        return new Sheet
        {
            Title = Loc.T("plugins.magpie.title"),
            Description = p?.Path,
            Width = 560,
            Body = p is null
                ? q.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), PluginsPageModel.ErrorText(q.Error)) : Ui.Loading(3)
                : Ui.Stack(12,
                    string.IsNullOrEmpty(p.Error) ? null : Ui.Alert(AlertTone.Danger, Loc.T("common.error"), p.Error),
                    p.Plugins.Count == 0 ? null : Ui.Card(Ui.Divided(p.Plugins.Select(x =>
                    {
                        var row = Ui.Pad(Ui.Split(Ui.Text(x.Spec, 12, mono: true), Ui.Row(8,
                            x.Off ? Ui.Badge(Loc.T("plugins.magpie.off")) : null,
                            x.HasOptions ? Ui.Badge(Loc.T("plugins.options"), Tone.Accent) : null,
                            x.Installed ? Ui.Badge(Loc.T("plugins.installed"), Tone.Green) : null)), 12, 8);
                        row.Key = x.Spec;
                        return row;
                    }))),
                    p.SignIns == 0 ? null : Ui.Stack(8,
                        Ui.LabeledToggle(_signIns, on =>
                        {
                            _signIns = on;
                            Refresh();
                        }, Loc.T("plugins.magpie.signIns", ("count", p.SignIns))),
                        Ui.Text(Loc.T("plugins.magpie.signInsDetail"), 12, Ink.Secondary, wrap: true))),
            Footer = [Ui.Button(Loc.T("plugins.magpie.import"), () => Run(() => Model.ImportMagpieAsync(_signIns)), ButtonVariant.Primary, loading: Busy, enabled: !Busy && p is { Found: true }, size: ControlSize.Medium)],
        };
    }
}

/// <summary>A plugin job (install, update, remove) as it runs: its log and how it ended (web <c>JobSheet</c>). Another job replaces the one shown.</summary>
internal sealed partial class PluginJobSheet : PluginSheet
{
    /// <inheritdoc />
    protected override bool Wanted => Model.JobId is not null;

    /// <inheritdoc />
    protected override Node Render()
    {
        // The last frames of a closing sheet have no job any more.
        var job = Model.JobId is { } id ? Use(Model.Api.Job(id)).Data : null;
        return new Sheet
        {
            Title = Loc.T("plugins.job.title"),
            Description = PluginJobTexts.Description(job),
            Width = 620,
            Body = Ui.Stack(12,
                job is null ? Ui.Loading(3) : CodePanel.Create(PluginJobTexts.LogText(job), "text", 15),
                PluginJobTexts.FailureText(job) is { } failure ? Ui.Alert(AlertTone.Danger, Loc.T("plugins.job.failedTitle"), failure) : null),
            Footer = [Ui.Button(Loc.T("common.close"), () => CloseSheet(), size: ControlSize.Medium)],
        };
    }
}

/// <summary>A plugin's options as JSON (web <c>OptionsSheet</c>).</summary>
internal sealed partial class PluginOptionsSheet : PluginSheet
{
    private string? _text;
    private string? _error;

    /// <summary>The plugin whose options are edited.</summary>
    public PluginDto Plugin { get; set; } = null!;

    /// <inheritdoc />
    protected override bool Wanted => Model.Editing is not null;

    /// <inheritdoc />
    protected override Node Render()
    {
        var p = Plugin;
        _text ??= PluginOptions.InitialText(p.Options, p.OptionsExample);
        return new Sheet
        {
            Title = Loc.T("plugins.optionsTitle", ("name", p.ShortName)),
            Description = PluginOptions.Description(p.Options, p.OptionsExample),
            Width = 560,
            Body = Ui.Field(Loc.T("plugins.options"), Ui.Area(_text, v =>
            {
                _text = v;
                if (_error is null) return;
                _error = null;
                Refresh();
            }, 14, Loc.T("plugins.options"), mono: true), error: _error),
            Footer =
            [
                p.Options is null ? null : Ui.Button(Loc.T("plugins.optionsClear"), () => Save(null), enabled: !Busy, size: ControlSize.Medium),
                Ui.Button(Loc.T("common.save"), () =>
                {
                    if (PluginOptions.TryParse(_text, out var options, out var message)) Save(options);
                    else
                    {
                        _error = message;
                        Refresh();
                    }
                }, ButtonVariant.Primary, loading: Busy, enabled: !Busy, size: ControlSize.Medium),
            ],
        };
    }

    private void Save(JsonObject? options) => Run(() => Model.SaveOptionsAsync(Plugin, options));
}
