using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.ProviderDetail;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Providers;

/// <summary>What a provider card or table row needs from the page: the writes, feedback, what opening and testing do, and the batch selection.</summary>
internal sealed record ProviderCardServices(
    ProviderQueries Queries,
    IFeedback Feedback,
    Action<ProviderDto> Open,
    Action<ProviderDto> Test,
    bool Selecting,
    Func<string, bool> IsSelected,
    Action<string> ToggleSelect)
{
    /// <summary>What pressing a provider does: opens it, or ticks it in batch mode.</summary>
    public void Press(ProviderDto provider)
    {
        if (Selecting) ToggleSelect(provider.Id);
        else Open(provider);
    }
}

/// <summary>
/// One compact provider card (ProvidersPage.tsx <c>ProviderCard</c>, 116 px): the name row (icon, name, health dot, template-update badge or
/// model count, test button, enabled switch), the host with the credential or the balance, and the last week as <see cref="MiniBars"/> on the
/// shared scale with requests / success rate / cost. Protocols, bound clients and pricing live on the provider's page. The whole card opens
/// the provider; the switch, the test button and the bars do not.
/// </summary>
internal static class ProviderCardView
{
    private const string CardClass =
        "flex h-[116px] min-w-0 cursor-pointer flex-col gap-[7px] overflow-hidden rounded-panel bg-surface px-3 py-2.5 shadow-card outline-none focus-visible:ring-2 focus-visible:ring-focus-ring";

    public static Node Create(ProviderCardModel model, ProviderStatDto? stat, IReadOnlyList<string> labels, long max, ProviderCardServices services)
    {
        var p = model.Provider;
        var selected = services.Selecting && services.IsSelected(p.Id);
        return new Div
        {
            Key = p.Id,
            Class = Ui.Join(CardClass, selected ? "border border-accent" : "hairline border-[0.5px] border-border hover:border-border-strong", p.Enabled ? null : "opacity-60"),
            Role = Role.Button,
            AriaLabel = p.Name,
            TabIndex = 0,
            OnClick = e =>
            {
                if (!Ui.FromInnerControl(e.Target, e.CurrentTarget)) services.Press(p);
            },
            OnKeyDown = e =>
            {
                if (e.Key is not ("Enter" or " ") || !ReferenceEquals(e.Target, e.CurrentTarget)) return;
                e.PreventDefault();
                services.Press(p);
            },
            Children = [NameRow(model, ProviderHealthRules.Of(p, stat), selected, services), SecondRow(model), StatsRow(model, stat, labels, max)],
        };
    }

    private static Node NameRow(ProviderCardModel model, ProviderHealth health, bool selected, ProviderCardServices services)
    {
        var p = model.Provider;
        return Ui.Row(8,
            services.Selecting ? ProviderUi.Tick(selected, _ => services.ToggleSelect(p.Id), p.Name) : null,
            BrandIcon.Provider(p.Name, p.Icon, 24),
            // The name gets what is left and trims; the dot stays beside it however short it is.
            new Div
            {
                Class = "flex min-w-0 flex-1 flex-row items-center gap-2",
                Children = [ProviderUi.Trimmed(p.Name, Ui.Text(p.Name, 14, weight: Weight.SemiBold)), Ui.Tip(Loc.T(ProviderHealthRules.LabelKey(health)), Ui.Dot(ProviderPalette.Tone(health)))],
            },
            // The narrowest card has no room for both the badge and the count.
            new Div { Class = "shrink-0", Children = [p.TemplateUpdateAvailable ? Ui.Badge(Loc.T("providers.templateUpdate"), Tone.Accent) : Ui.Text(model.ModelCountText, 11.5, Ink.Muted)] },
            new Div
            {
                Class = "flex shrink-0 flex-row items-center gap-1.5",
                Children = [Ui.IconButton(LucideIconKind.FlaskConical, Loc.T("providers.test"), () => services.Test(p)), new ProviderEnabledSwitch { Provider = p, Services = services }],
            });
    }

    // host · balance (or its failure) · else the credential
    private static Node SecondRow(ProviderCardModel model)
    {
        var p = model.Provider;
        var snapshot = QuotaText.Enabled(p) ? QuotaSnapshot.Parse(p.Quota) : null;
        Node detail;
        if (QuotaText.Enabled(p) && QuotaText.Failure(snapshot) is { } f)
            detail = ProviderUi.Trimmed(f.Message, Small(Loc.T("providers.quota.failed", ("error", QuotaText.FailureText(f))), Ink.Warning), "flex-1");
        else if (QuotaText.Enabled(p) && QuotaText.Summary(snapshot) is { } summary)
            detail = ProviderUi.Trimmed(summary, Small(summary, Ink.Secondary), "flex-1");
        else
            detail = Small(model.Credential, Ink.Muted, model.CredentialMono, "flex-1");
        return Ui.Row(6,
            ProviderUi.Trimmed(p.Endpoints.FirstOrDefault()?.BaseUrl, Small(model.Host ?? "—", Ink.Muted, mono: true), "max-w-40 shrink-0"),
            Small("·", Ink.Muted, cls: "shrink-0"),
            detail);
    }

    private static Node StatsRow(ProviderCardModel model, ProviderStatDto? stat, IReadOnlyList<string> labels, long max)
    {
        Node right = model.TotalRequests == 0
            ? Small(Loc.T("providers.card.noRequests7d"), Ink.Muted)
            : Ui.Row(10,
                Ui.Tip(Loc.T("providers.card.requests7d"), Ui.Row(3,
                    Ui.Text(ProviderFormat.FormatTokens(model.TotalRequests, true), 11.5, weight: Weight.SemiBold), Small(Loc.T("providers.card.requestsUnit"), Ink.Secondary))),
                stat is { Requests: > 0 } s ? Ui.Tip(Loc.T("providers.col.successRate"), Small(StatsFormat.Percent(s.SuccessRate), ProviderPalette.Success(s.SuccessRate))) : null,
                stat is { CostUsd: > 0 } c ? Ui.Tip(Loc.T("providers.card.requests7d"), Small(ProviderFormat.FormatUsd(c.CostUsd), Ink.Secondary)) : null);
        return new Div
        {
            Class = "mt-auto flex min-w-0 flex-row items-end justify-between gap-2.5",
            OnClick = e => e.StopPropagation(), // scrubbing the bars must not open the provider
            Children = [MiniBars.Create(model.Requests, max, labels), right],
        };
    }

    private static Node Small(string text, Ink ink, bool mono = false, string? cls = null) => Ui.Text(text, 11.5, ink, mono: mono, cls: cls);
}

/// <summary>A provider's enabled switch (web <c>ProviderEnabledSwitch</c>): writes at once and shows what the server kept when it refuses.</summary>
internal sealed partial class ProviderEnabledSwitch : View
{
    private (bool On, ProviderDto For)? _asked;

    public ProviderDto Provider { get; set; } = null!;

    public ProviderCardServices Services { get; set; } = null!;

    protected override Node Render()
        // What was asked for shows until the list brings the provider anew.
        => Ui.Toggle(_asked is { } asked && ReferenceEquals(asked.For, Provider) ? asked.On : Provider.Enabled, on => _ = SetAsync(on), Loc.T("common.enabled"));

    private async Task SetAsync(bool on)
    {
        _asked = (on, Provider);
        Refresh();
        try
        {
            await Services.Queries.UpdateAsync(Provider.Id, new JsonObject { ["enabled"] = on });
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            Services.Feedback.Error(e.Message);
            _asked = null;
            Refresh();
        }
    }
}
