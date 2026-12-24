using Astra.Api.Contracts;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// Moving an API-key provider onto another template / variant (web <c>TemplateSwitchSheet</c>): the target among the services that take an API key, its
/// variant, and the endpoints it would give. The key, models and edited settings stay.
/// </summary>
internal sealed partial class TemplateSwitchSheet : View
{
    private string? _template;
    private string _variant = "";

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    protected override Node Render()
    {
        var q = Use(Api.Templates);
        var template = _template ?? Provider.TemplateId ?? "";
        var choices = (q.Data ?? []).Where(TemplateSwitchLogic.Switchable).ToList();
        var target = choices.FirstOrDefault(x => x.Id == template);
        return new Sheet
        {
            Title = Loc.T("providers.templateSwitch"),
            Description = Loc.T("providers.templateSwitchDetail"),
            Body = Ui.Stack(16,
                q.IsLoading ? Ui.Loading(2) : null,
                q.IsError ? ProviderUi.Failure(q.Error?.Message) : null,
                ProviderUi.Labeled(Loc.T("providers.templateSwitchTarget"), DetailUi.Choice(
                    choices.Select(x => (x.Id, TemplateSwitchLogic.OptionLabel(Provider, x), (string?)x.Id)), template, v =>
                    {
                        (_template, _variant) = (v, "");
                        Refresh();
                    }, Loc.T("providers.templateSwitchTarget"))),
                target is { Variants.Count: > 0 }
                    ? ProviderUi.Labeled(Loc.T("providers.variant"), DetailUi.Choice(
                        [("", Loc.T("providers.variantDefault")), .. target.Variants.Select(v => (v.Id, v.Name))], _variant, v => { _variant = v; Refresh(); }, Loc.T("providers.variant")))
                    : null,
                target is null ? null : ProviderUi.Labeled(Loc.T("providers.templateSwitchEndpoints"), Ui.Stack(4,
                    [.. TemplateSwitchLogic.Endpoints(target, _variant).Select((e, i) => new Div
                    {
                        Key = i,
                        Class = "grid grid-cols-[144px_1fr] gap-3",
                        Children = [Ui.Text(ProviderProtocols.Name(e.Protocol), 12, Ink.Secondary), Ui.Text(e.BaseUrl, 12, wrap: true, mono: true, cls: "break-all")],
                    })]))),
            Footer = [Ui.CancelButton(), DetailUi.Run(Loc.T("common.apply"), () => ApplyAsync(target), enabled: target is not null && !(template == Provider.TemplateId && _variant.Length == 0))],
        };
    }

    private async Task ApplyAsync(ProviderTemplateInfo? target)
    {
        if (target is null || !await PdRun.TryAsync(Context, () => Api.SwitchTemplateAsync(target.Id, _variant.Length > 0 ? _variant : null))) return;
        CloseSheet();
        Context.Feedback.Success(Loc.T("providers.templateSwitched", ("name", target.Name)));
    }
}

/// <summary>Applying the template's newer version (web <c>TemplateUpdateSheet</c>): the two versions, the list of changes, or "up to date".</summary>
internal sealed partial class TemplateUpdateSheet : View
{
    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    /// <summary>Opens the sheet; the difference is only asked for while it is open.</summary>
    public static async Task OpenAsync(Overlays overlays, PageContext context, ProviderDetailApi api)
    {
        api.TemplateUpdate.Enabled = true;
        await overlays.ShowAsync(() => new TemplateUpdateSheet { Context = context, Api = api });
        api.TemplateUpdate.Enabled = false;
    }

    protected override Node Render()
    {
        var q = Use(Api.TemplateUpdate);
        var info = q.HasData ? q.Data : null;
        var upToDate = ProviderDetailLogic.UpToDate(info);
        return new Sheet
        {
            Title = Loc.T("providers.templateUpdate"),
            Description = info is null ? null : Loc.T("providers.templateVersions", ("current", info.CurrentVersion), ("latest", info.LatestVersion)),
            Body = Ui.Stack(12,
                q.IsLoading ? Ui.Loading(2) : null,
                q.IsError ? ProviderUi.Failure(q.Error?.Message) : null,
                upToDate ? Ui.Alert(AlertTone.Success, Loc.T("providers.templateUpToDate")) : null,
                info is not null && !upToDate ? Ui.Bullets(info.Changes, 12, Ink.Foreground) : null),
            Footer = [Ui.CancelButton(), DetailUi.Run(Loc.T("common.apply"), ApplyAsync, enabled: info is not null && !upToDate)],
        };
    }

    private async Task ApplyAsync()
    {
        if (!await PdRun.TryAsync(Context, () => Api.ApplyTemplateUpdateAsync())) return;
        CloseSheet();
        Context.Feedback.Success(Loc.T("providers.templateApplied"));
    }
}

/// <summary>
/// Shown under an upstream 401 / 403 (model list, connection test) when the provider's template names key alternatives (issue #9): the key probably
/// belongs to one of them, and switching keeps the key and models. Draws nothing otherwise.
/// </summary>
internal sealed partial class KeyAlternativeHint : View
{
    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>What the upstream answered.</summary>
    public int? HttpStatus { get; set; }

    protected override Node Render()
    {
        if (!TemplateSwitchLogic.OffersAlternatives(Provider, HttpStatus)) return new Fragment();
        var (current, alternatives) = TemplateSwitchLogic.Alternatives(Provider, Use(Api.Templates).Data);
        if (current is null || alternatives.Count == 0) return new Fragment();
        return Ui.Alert(AlertTone.Warning, Loc.T("providers.keyAlternative.title"), content: Ui.Stack(8,
            Ui.Note(Loc.T("providers.keyAlternative.rejected", ("name", current.Name), ("alt", string.Join(" / ", alternatives.Select(x => x.Name)))), Ink.Foreground, 13),
            Ui.Wrap(8, 8, [.. alternatives.Select(a => new AsyncButton { Key = a.Id, Text = Loc.T("providers.keyAlternative.switch", ("alt", a.Name)), Work = () => SwitchAsync(a) })])));
    }

    private async Task SwitchAsync(ProviderTemplateInfo target)
    {
        var agreed = await Context.Feedback.ConfirmAsync(new ConfirmRequest(
            Loc.T("providers.templateSwitchConfirm", ("alt", target.Name)),
            Loc.T("providers.templateSwitchConfirmDetail", ("urls", TemplateSwitchLogic.Urls(target))),
            Loc.T("providers.keyAlternative.switch", ("alt", target.Name))));
        if (agreed && await PdRun.TryAsync(Context, () => Api.SwitchTemplateAsync(target.Id, null)))
            Context.Feedback.Success(Loc.T("providers.templateSwitched", ("name", target.Name)));
    }
}
