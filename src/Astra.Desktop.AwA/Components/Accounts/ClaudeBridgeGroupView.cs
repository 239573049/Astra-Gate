using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// "Through the claude program" on a Claude subscription's accounts tab (web <c>ClaudeBridgePanel</c>, linked update 36): the <c>claude</c> program that was
/// found, how it is run, the accounts that are answered through it (each with a sign-in check and a sign-in button) and the form that adds one. Shown for
/// the Claude subscription provider only; the run list is a line a run, no sheet.
/// </summary>
internal sealed partial class ClaudeBridgeGroupView : View
{
    private static readonly TimeSpan LoginPoll = TimeSpan.FromSeconds(2);
    private readonly Dictionary<string, string> _signIn = [];
    private readonly Dictionary<string, string> _login = [];
    private ClaudeBridgeApi? _api;
    private ClaudeBridgeSettingsDto? _filledFrom;
    private string _binary = "";
    private string _maxRuns = "";
    private string _idle = "";
    private string _name = "";
    private string _dir = "";
    private string _proxy = "";

    public PageContext Context { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    private ClaudeBridgeApi Api => _api ??= new ClaudeBridgeApi(Context.Api, Context.Queries);

    protected override Node Render()
    {
        if (Provider.TemplateId != "claude-subscription" || Use(Api.Status).Data is not { } s) return new Fragment();
        var accounts = (Use(new AccountsApi(Context.Api, Context.Queries).Accounts(Provider.Id)).Data ?? []).Where(a => a.Kind == "claude_bridge").ToList();
        if (_filledFrom is null)
        {
            _filledFrom = s.Settings;
            _binary = s.Settings.BinaryPath ?? "";
            _maxRuns = s.Settings.MaxRuns.ToString(CultureInfo.InvariantCulture);
            _idle = s.Settings.IdleMinutes.ToString(CultureInfo.InvariantCulture);
        }
        return new Div
        {
            Class = "mt-5",
            Children =
            [
                Status(s),
                RowBuilder.Group(Loc.T("claudeBridge.settings"), null,
                    RowBuilder.Row(Loc.T("claudeBridge.binaryPath"), null, Box("claudeBridge.binaryPath", _binary, v => _binary = v, 280, Loc.T("claudeBridge.binaryPathPlaceholder"))),
                    RowBuilder.Row(Loc.T("claudeBridge.maxRuns"), null, Box("claudeBridge.maxRuns", _maxRuns, v => _maxRuns = v, 80)),
                    RowBuilder.Row(Loc.T("claudeBridge.idleMinutes"), null, Box("claudeBridge.idleMinutes", _idle, v => _idle = v, 80), Ui.AsyncButton(Loc.T("common.save"), SaveAsync))),
                accounts.Count == 0 ? null : RowBuilder.Group(null, null, [.. accounts.Select(a => AccountRow(a, s.Found))]),
                RowBuilder.Group(Loc.T("claudeBridge.add"), null,
                    RowBuilder.Row(Loc.T("claudeBridge.add.name"), null, Box("claudeBridge.add.name", _name, v => _name = v, 180)),
                    RowBuilder.Row(Loc.T("claudeBridge.add.configDir"), Loc.T("claudeBridge.add.configDirHint"), Box("claudeBridge.add.configDir", _dir, v => _dir = v, 280, "~/.claude-work")),
                    RowBuilder.Row(Loc.T("claudeBridge.add.proxy"), null, Box("claudeBridge.add.proxy", _proxy, v => _proxy = v, 220, "http://127.0.0.1:7890"),
                        Ui.AsyncButton(Loc.T("claudeBridge.add"), AddAsync, ButtonVariant.Primary))),
            ],
        };
    }

    private static Node Box(string name, string value, Action<string> changed, double width, string? placeholder = null) => Ui.TextBox(value, changed, width, Loc.T(name), placeholder);

    private static Node Status(ClaudeBridgeStatusDto s) => RowBuilder.Group(Loc.T("claudeBridge.title"), Loc.T("claudeBridge.hint"),
    [
        RowBuilder.Row(ClaudeBridgeLogic.FoundText(s),
            s.Found && s.Path is not null ? Loc.T("claudeBridge.path", ("path", s.Path), ("source", Loc.T("claudeBridge.source." + (s.Source ?? "path")))) : null,
            s.Runs.Count > 0 ? Ui.Badge(Loc.T("claudeBridge.runs", ("n", s.Runs.Count))) : null),
        .. s.Runs.Select(r => RowBuilder.Row($"{r.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—"} · {r.Model}",
            string.IsNullOrEmpty(r.ConfigDir) ? Loc.T("claudeBridge.defaultDir") : r.ConfigDir, Ui.Text(Loc.T("claudeBridge.run." + r.State)))),
        s.ClientPolicy == "claude-code-only" ? RowBuilder.AlertLine(AlertTone.Info, Loc.T("claudeBridge.clientPolicy")) : null,
        RowBuilder.NoteLine(Loc.T("claudeBridge.cost")),
    ]);

    private SettingsRow AccountRow(ProviderAccountDto a, bool found) => new()
    {
        Key = a.Id,
        Label = string.IsNullOrEmpty(a.DisplayName) ? a.Id : a.DisplayName,
        Detail = _login.GetValueOrDefault(a.Id) ?? _signIn.GetValueOrDefault(a.Id)
            ?? Loc.T("claudeBridge.dir", ("dir", string.IsNullOrEmpty(a.ClaudeConfigDir) ? Loc.T("claudeBridge.defaultDir") : a.ClaudeConfigDir)),
        Trailing =
        [
            Ui.AsyncButton(Loc.T("claudeBridge.signin.check"), () => CheckAsync(a), ButtonVariant.Ghost, enabled: found),
            Ui.Button(Loc.T("claudeBridge.login"), () => _ = LoginAsync(a), enabled: found),
        ],
    };

    // Unlike View.GuardAsync this also works once the tab was left: a sign-in is followed to its end.
    private async Task<T?> TryAsync<T>(Func<Task<T>> call) where T : class
    {
        try
        {
            return await call();
        }
        catch (ApiException e)
        {
            Context.Feedback.Error(e.Message);
            return null;
        }
    }

    private async Task SaveAsync()
    {
        if (!int.TryParse(_maxRuns, CultureInfo.InvariantCulture, out var runs) || !int.TryParse(_idle, CultureInfo.InvariantCulture, out var idle)) return;
        if (!await GuardAsync(() => Api.UpdateSettingsAsync(new ClaudeBridgeSettingsPatch(_binary.Trim(), runs, idle)))) return;
        // What the server made of it is shown once it answers again.
        await Api.Status.RefetchAsync();
        _filledFrom = null;
        Refresh();
        Context.Feedback.Success(Loc.T("claudeBridge.saved"));
    }

    private async Task AddAsync()
    {
        var request = new ClaudeBridgeAccountRequest(Provider.Id, _name.Trim(), _dir.Trim(), string.IsNullOrWhiteSpace(_proxy) ? null : _proxy.Trim());
        if (await TryAsync(() => Api.AddAccountAsync(request)) is null) return;
        _name = _dir = _proxy = "";
        Refresh();
        Context.Feedback.Success(Loc.T("claudeBridge.added"));
    }

    private async Task CheckAsync(ProviderAccountDto a)
    {
        if (await TryAsync(() => Api.SignInAsync(a.Id)) is not { } s) return;
        _signIn[a.Id] = ClaudeBridgeLogic.SignInText(s);
        Refresh();
    }

    private async Task LoginAsync(ProviderAccountDto a)
    {
        if (await TryAsync(() => Api.StartLoginAsync(a.Id)) is not { } start) return;
        // The program opens the browser on a desktop; the address is shown for a server and polled until the sign-in is over.
        _login[a.Id] = start.Url is { Length: > 0 } url ? Loc.T("claudeBridge.login.waiting") + " " + url : Loc.T("claudeBridge.login.waiting");
        Refresh();
        for (var i = 0; i < 300; i++)
        {
            await Task.Delay(LoginPoll);
            if (await TryAsync(() => Api.LoginStateAsync(a.Id)) is not { } state || state.State == "waiting") continue;
            _login.Remove(a.Id);
            if (state.State == "done")
            {
                Context.Feedback.Success(Loc.T("claudeBridge.login.done"));
                await CheckAsync(a);
            }
            else
            {
                Context.Feedback.Error(Loc.T("claudeBridge.login.failed", ("message", state.Message ?? "")));
            }
            Refresh();
            return;
        }
    }
}
