using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.Accounts;
using Astra.Desktop.Core.I18n;

namespace Astra.Desktop.Components.Accounts;

/// <summary>
/// The unified account import sheet (web AccountImportSheet.tsx): paste — one or many — refresh tokens, setup-tokens, credential JSON, API keys or GitHub
/// tokens. "Preview" only classifies and de-duplicates on the server (nothing goes upstream, nothing is written); "import" exchanges / checks each entry and
/// stores it; the result lists every entry, masked. The entry count under the box follows the server's splitting rules
/// (<see cref="AccountImport.CountEntries"/>).
/// </summary>
internal sealed partial class AccountImportSheet : View
{
    private string _text = "";
    private string _proxy = "";
    private (BatchImportResultDto Result, bool DryRun)? _result;
    private bool? _pendingDry;

    public SubscriptionAccountsModel Model { get; set; } = null!;

    public ImportMode Mode { get; set; }

    public AccountImportInfoDto Info { get; set; } = null!;

    protected override void Attached()
    {
        base.Attached();
        OnDetach(ModelSheet.CloseWhen(Model, () => Model.ImportMode != Mode, CloseSheet));
    }

    protected override Node Render()
    {
        var label = AccountImport.Label(Mode);
        var batch = Mode == ImportMode.Batch;
        var n = AccountImport.CountEntries(_text);
        return new Sheet
        {
            Title = Loc.T(AccountImport.TitleKey(Mode)),
            Description = Loc.T("providers.accounts.import.desc"),
            Width = 560,
            Body = Ui.Stack(12,
                AccountImport.FormatsHint(Info, Mode) is { } hint ? Ui.Note(hint, Ink.Secondary, 11.5) : null,
                Ui.Area(_text, v =>
                {
                    _text = v;
                    Refresh();
                }, batch ? 8 : 3, label, label, mono: true),
                Ui.Field(Loc.T("providers.accounts.import.proxy"), Ui.TextBox(_proxy, v => _proxy = v, name: Loc.T("providers.accounts.import.proxy"), mono: true, size: ControlSize.Medium,
                    placeholder: string.IsNullOrEmpty(Model.Provider.HttpProxy) ? Loc.T("providers.accounts.proxyFallbackSystem") : Model.Provider.HttpProxy)),
                AccountImport.TakesRefreshTokens(Info, Mode) ? Ui.Alert(AlertTone.Info, Loc.T("providers.accounts.import.rotateWarning")) : null,
                Ui.Split(Ui.Text(Loc.T("providers.accounts.import.count", ("n", n)), 11, Ink.Muted), Ui.Row(8,
                    batch
                        ? Ui.Button(Loc.T("providers.accounts.import.preview"), () => _ = SubmitAsync(true), loading: _pendingDry == true, enabled: n > 0 && _pendingDry is null, size: ControlSize.Medium)
                        : null,
                    Ui.Button(Loc.T("providers.accounts.import.run"), () => _ = SubmitAsync(false), ButtonVariant.Primary, loading: _pendingDry == false,
                        enabled: AccountImport.CanRun(n, Info) && _pendingDry is null, size: ControlSize.Medium))),
                _result is { } r ? Result(r.Result, r.DryRun) : null),
        };
    }

    private async Task SubmitAsync(bool dryRun)
    {
        _pendingDry = dryRun;
        Refresh();
        try
        {
            var r = await Model.Api.ImportAsync(Model.Provider.Id, AccountImport.Request(_text, Mode, dryRun, _proxy));
            _result = (r, dryRun);
            if (dryRun) return;
            var summary = AccountImport.Summary(r, false);
            if (r.Failed > 0)
            {
                Model.Feedback.Info(summary);
                return;
            }
            Model.Feedback.Success(summary);
            // All in: a single-entry sheet closes; the batch sheet clears the box and keeps the result for reading.
            if (Mode != ImportMode.Batch) CloseSheet();
            else _text = "";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Model.Feedback.Error(AccountRules.ErrorText(e));
        }
        finally
        {
            _pendingDry = null;
            Refresh();
        }
    }

    private static Node Result(BatchImportResultDto r, bool dryRun) => Ui.Stack(4,
        Ui.Text(AccountImport.Summary(r, dryRun), 12, weight: Weight.Medium, wrap: true),
        Ui.Card(new Div { Class = "max-h-72 overflow-y-auto", Children = [Ui.Divided(r.Items.Select(Row))] }));

    private static Node Row(BatchImportItemDto item) => new Div
    {
        Key = item.Index.ToString(CultureInfo.InvariantCulture),
        Class = "flex min-w-0 flex-row items-start gap-2 px-3 py-1.5",
        Children =
        [
            Ui.Text(item.Index.ToString(CultureInfo.InvariantCulture), 12, Ink.Muted, cls: "w-6 shrink-0 leading-[22px]"),
            Ui.Selectable(item.Source, 12, mono: true, wrap: false, cls: "w-28 shrink-0 leading-[22px]"),
            new Div { Class = "shrink-0", Children = [Ui.Badge(Loc.T(AccountImport.StatusKey(item.Status)), AccountImport.StatusTone(item.Status))] },
            AccountImport.KindText(item.Kind) is { } kind ? Ui.Text(kind, 11, Ink.Muted, cls: "shrink-0 leading-[22px]") : null,
            Ui.Selectable(AccountImport.RowText(item), 12, Ink.Secondary, cls: "flex-1 leading-[22px]"),
        ],
    };
}
