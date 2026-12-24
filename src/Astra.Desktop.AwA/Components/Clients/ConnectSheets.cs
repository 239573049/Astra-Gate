using Astra.Api.Contracts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.Clients;
using Astra.Desktop.Core.Connect;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Clients;

/// <summary>
/// The "connect to a unified gateway" sheet (the employee's side of the join links): confirm a link (or enter the gateway and a key), let the
/// local server verify it and keep the gateway as a provider, pick the clients to send through it, and report each client. Nothing is
/// exchanged before the person confirms; the key goes from the gateway to the local server and never shows here.
/// </summary>
public sealed partial class ConnectSheet : View
{
    private enum Step
    {
        Link,
        Manual,
        Pick,
        Done,
    }

    private readonly HashSet<string> _chosen = new(StringComparer.Ordinal);
    private Step? _step;
    private string _url = "";
    private string _key = "";
    private string? _problem;
    private bool _busy;
    private ConnectJoinResultDto? _joined;
    private List<ClientInfoDto> _clients = [];
    private ConnectApplyResultDto? _result;

    /// <summary>The join / apply writes.</summary>
    public ConnectApi Connect { get; set; } = null!;

    /// <summary>The client list to pick from.</summary>
    public ClientsApi Clients { get; set; } = null!;

    /// <summary>Where a failed apply is said.</summary>
    public IFeedback Feedback { get; set; } = null!;

    /// <summary>The join link the person opened; null = the manual entry (gateway + key).</summary>
    public JoinLink? Link { get; set; }

    /// <inheritdoc />
    protected override Node Render() => (_step ??= Link is null ? Step.Manual : Step.Link) switch
    {
        Step.Link => LinkStep(Link!),
        Step.Manual => ManualStep(),
        Step.Pick => PickStep(_joined!),
        Step.Done => DoneStep(_result!),
        _ => throw new InvalidOperationException(),
    };

    // ---- step 1a: a link the person opened
    private Sheet LinkStep(JoinLink link) => new()
    {
        Title = Loc.T("connect.title"),
        Description = Loc.T("connect.link.detail"),
        Width = 520,
        Body = Ui.Stack(12, Ui.CodeBox(link.Display, 13, cls: "border border-border"), Ui.Alert(AlertTone.Warning, Loc.T("connect.link.trust")), Problem()),
        Footer =
        [
            Ui.CancelButton(),
            Ui.Button(Loc.T("connect.useKey"), () =>
            {
                _url = link.GatewayUrl;
                Go(Step.Manual);
            }, size: ControlSize.Medium),
            Ui.Button(Loc.T("connect.link.continue"), () => _ = JoinAsync(() => Connect.JoinAsync(link), e => Loc.T(ConnectApi.JoinProblemKey(e))), ButtonVariant.Primary, loading: _busy, size: ControlSize.Medium),
        ],
    };

    // ---- step 1b: the gateway and the employee's own key
    private Sheet ManualStep() => new()
    {
        Title = Loc.T("connect.title"),
        Description = Loc.T("connect.manual.detail"),
        Width = 520,
        Body = Ui.Stack(14,
            Ui.Field(Loc.T("connect.gateway"), Ui.TextBox(_url, v => _url = v, name: Loc.T("connect.gateway"), placeholder: "https://astra.example.com", mono: true)),
            Ui.Field(Loc.T("connect.key"), Ui.Secret(_key, v => _key = v, name: Loc.T("connect.key")), Loc.T("connect.keyHint")),
            Problem()),
        Footer =
        [
            Ui.CancelButton(),
            Ui.Button(Loc.T("connect.verify"), () =>
            {
                var (url, key) = (_url.Trim(), _key.Trim());
                if (url.Length > 0 && key.Length > 0) _ = JoinAsync(() => Connect.JoinWithKeyAsync(url, key), e => e.Status == 400 ? e.Message : Loc.T(ConnectApi.JoinProblemKey(e)));
            }, ButtonVariant.Primary, loading: _busy, size: ControlSize.Medium),
        ],
    };

    // ---- step 2: the clients to send through the gateway
    private Sheet PickStep(ConnectJoinResultDto joined) => new()
    {
        Title = Loc.T("connect.pick.title"),
        Description = Loc.T("connect.pick.detail"),
        Width = 520,
        Body = Ui.Stack(12,
            Ui.Alert(AlertTone.Success, Loc.T("connect.joined", ("name", joined.TokenName), ("count", joined.Models.Count))),
            joined.Insecure ? Ui.Alert(AlertTone.Warning, Loc.T("connect.insecure")) : null,
            _clients.Count == 0 ? Ui.Text(Loc.T("connect.pick.none"), 13, Ink.Secondary) : Ui.Stack(6,
            [
                .. _clients.Select(c => new Div
                {
                    Key = c.Kind,
                    Children =
                    [
                        Ui.Check(_chosen.Contains(c.Kind), on =>
                        {
                            if (on) _chosen.Add(c.Kind);
                            else _chosen.Remove(c.Kind);
                            Refresh();
                        }, c.Name),
                    ],
                }),
            ])),
        Footer =
        [
            Ui.CancelButton(Loc.T("connect.pick.skip")),
            Ui.Button(Loc.T("connect.pick.apply", ("n", _chosen.Count)), () => _ = ApplyAsync(), ButtonVariant.Primary, loading: _busy, enabled: _chosen.Count > 0, size: ControlSize.Medium),
        ],
    };

    // ---- step 3: what happened to each client
    private Sheet DoneStep(ConnectApplyResultDto result)
    {
        string NameOf(string kind) => _clients.FirstOrDefault(c => c.Kind == kind)?.Name ?? kind;
        return new Sheet
        {
            Title = Loc.T("connect.done.title"),
            Width = 520,
            Body = Ui.Stack(8,
            [
                .. result.Results.Select(r => new Div
                {
                    Key = r.Kind,
                    Children =
                    [
                        r.Ok ? Ui.Alert(AlertTone.Success, Loc.T("connect.done.ok", ("name", NameOf(r.Kind))))
                            : Ui.Alert(AlertTone.Danger, Loc.T("connect.done.failed", ("name", NameOf(r.Kind)), ("error", r.Error ?? ""))),
                    ],
                }),
                result.Results.Any(r => r.Ok) ? Ui.Text(Loc.T("connect.done.restart"), 12, Ink.Secondary, wrap: true) : null,
            ]),
            Footer = [Ui.Button(Loc.T("common.done"), () => CloseSheet(), ButtonVariant.Primary, size: ControlSize.Medium)],
        };
    }

    private Node? Problem() => _problem is null ? null : Ui.Alert(AlertTone.Danger, Loc.T("common.error"), _problem);

    private void Go(Step step)
    {
        (_step, _problem) = (step, null);
        Refresh();
    }

    private async Task JoinAsync(Func<Task<ConnectJoinResultDto>> join, Func<ApiException, string> problem)
    {
        if (_busy) return;
        (_busy, _problem) = (true, null);
        Refresh();
        try
        {
            _joined = await join();
            _clients = (Clients.Clients().Data ?? []).Where(c => c.Availability == "available").ToList();
            _chosen.UnionWith(_clients.Where(c => c.Detection.Installed || c.Enabled).Select(c => c.Kind));
            Go(Step.Pick);
        }
        catch (ApiException e)
        {
            _problem = problem(e);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            _problem = e.Message;
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private async Task ApplyAsync()
    {
        if (_busy) return;
        _busy = true;
        Refresh();
        try
        {
            _result = await Connect.ApplyAsync(_chosen);
            Go(Step.Done);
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
