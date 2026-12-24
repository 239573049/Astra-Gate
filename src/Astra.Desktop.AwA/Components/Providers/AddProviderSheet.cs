using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Components.ProviderDetail;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Core.Shell;

namespace Astra.Desktop.Components.Providers;

/// <summary>What the providers page's sheets need from it.</summary>
internal interface IProviderSheetHost
{
    /// <summary>The page's queries and writes.</summary>
    ProviderQueries Queries { get; }

    /// <summary>Toasts and confirmations.</summary>
    IFeedback Feedback { get; }

    /// <summary>The providers listed.</summary>
    IReadOnlyList<ProviderDto> Items { get; }

    /// <summary>The page's clock (tests freeze it).</summary>
    DateTimeOffset Now { get; }

    /// <summary>Opens a provider's page.</summary>
    void Open(ProviderDto provider);

    /// <summary>Goes to another page.</summary>
    void NavigateTo(string route, string? param);
}

/// <summary>
/// The add-provider wizard (ProvidersPage.tsx <c>AddProviderSheet</c>): step 1 chooses a template (search, grouped tiles, plugin providers, custom), step 2
/// fills in the details including the "more options" (endpoints, preferred protocols, headers, proxy, multiplier, initial models, notes). The rules live in
/// <see cref="AddProviderWizard"/>; this class only draws them.
/// </summary>
internal sealed partial class AddProviderSheet : View
{
    private readonly AddProviderWizard _w = new();
    private bool _creating;
    private bool _moreOpen;

    /// <summary>The page.</summary>
    public IProviderSheetHost Host { get; set; } = null!;

    private IReadOnlyList<ProviderTemplateInfo> Templates => Host.Queries.Templates.Data ?? [];

    protected override void Attached()
    {
        _w.StepChanged += Refresh;
        _w.Changed += Refresh;
        OnDetach(() =>
        {
            _w.StepChanged -= Refresh;
            _w.Changed -= Refresh;
        });
    }

    protected override Node Render() => new Sheet
    {
        Title = _w.IsDetails ? Loc.T("providers.addTitleDetails") : Loc.T("providers.addTitle"),
        Description = _w.IsDetails ? _w.Template?.Name ?? Loc.T("providers.custom") : Loc.T("providers.addDetail"),
        Width = 640,
        Body = Ui.Stack(24,
            new Stepper { Steps = [new StepItem(Loc.T("providers.step.template")), new StepItem(Loc.T("providers.step.details"))], ActiveIndex = _w.StepIndex },
            // Each step, and each template's form, types on its own.
            new Div { Key = _w.IsDetails ? "details:" + _w.Template?.Id : "template", Class = "min-w-0", Children = [_w.IsDetails ? Details() : TemplateStep()] }),
        FooterLeading = _w.IsDetails ? Ui.Button(Loc.T("common.back"), _w.Back, ButtonVariant.Ghost, size: ControlSize.Medium) : null,
        Footer =
        [
            Ui.CancelButton(),
            _w.IsDetails
                ? Ui.Button(Loc.T("providers.create"), () => _ = SubmitAsync(), ButtonVariant.Primary, loading: _creating, enabled: _w.CanSubmit && !_creating, size: ControlSize.Medium)
                : Ui.Button(Loc.T("common.continue"), Proceed, ButtonVariant.Primary, enabled: !string.IsNullOrEmpty(_w.Choice), size: ControlSize.Medium),
        ],
    };

    private void Edit(Action change)
    {
        change();
        _w.NotifyChanged();
    }

    private void Proceed()
    {
        var plugin = _w.Proceed(Templates, ProviderTemplates.AddedSubscriptionTemplateIds(Host.Items), ProviderTemplates.PluginProviders(Host.Items, ""));
        if (plugin is null) return;
        CloseSheet();
        if (Host.Items.FirstOrDefault(p => p.Id == plugin) is { } provider) Host.Open(provider);
    }

    private async Task SubmitAsync()
    {
        _creating = true;
        Refresh();
        try
        {
            var created = await Host.Queries.CreateAsync(_w.BuildRequest());
            CloseSheet();
            if (created is null) return;
            Host.Feedback.Success(Loc.T("providers.created", ("name", created.Name)));
            Host.Open(created);
        }
        catch (Exception e) when (PdRun.IsRequestFailure(e))
        {
            Host.Feedback.Error(e.Message);
        }
        finally
        {
            _creating = false;
            Refresh();
        }
    }

    // ---- step 1

    private Node TemplateStep()
    {
        var templates = Use(Host.Queries.Templates);
        return Ui.Stack(16,
        [
            Ui.TextBox(_w.Search, v => Edit(() => _w.Search = v), name: Loc.T("providers.searchTemplates"), placeholder: Loc.T("providers.searchTemplates"), size: ControlSize.Medium, icon: LucideIconKind.Search),
            !templates.HasData && !templates.IsError ? Ui.Loading(4) : null,
            templates.IsError ? ProviderUi.Failure(templates.Error?.Message) : null,
            .. Groups(),
        ]);
    }

    private IEnumerable<Node> Groups()
    {
        var added = ProviderTemplates.AddedSubscriptionTemplateIds(Host.Items);
        foreach (var (category, items) in ProviderTemplates.Group(Templates, _w.Search))
            yield return Section(category, Loc.T("providers.category." + category), Cards(items.Select(x =>
            {
                var (label, plan) = ProviderTemplates.SplitPlan(x.Name);
                return new CompactCard(x.Id, label, plan ?? string.Join(" · ", x.Endpoints.Select(e => e.Protocol).Distinct().Select(ProviderProtocols.Short)), BrandIcon.Provider(x.Name, x.Icon, 28),
                    added.Contains(x.Id) ? Loc.T("providers.subscriptionAdded") : null);
            })));

        // Plugins' providers are generated by plugin sync (nothing to create): choosing one opens it, to sign in there.
        var plugins = ProviderTemplates.PluginProviders(Host.Items, _w.Search);
        yield return Section("plugins", Loc.T("providers.category.plugin"), plugins.Count > 0
            ? Cards(plugins.Select(p => new CompactCard(ProviderTemplates.PluginChoice + p.Id, p.Name, Loc.T("providers.pluginProvided"), BrandIcon.Provider(p.Name, p.Icon, 28))))
            : new Div
            {
                Class = "rounded-control border border-border px-3 py-2.5",
                Children =
                [
                    Ui.Split(ProviderUi.Secondary(Loc.T("providers.pluginHint")), Ui.Button(Loc.T("plugins.browseMarket"), () =>
                    {
                        CloseSheet();
                        Host.NavigateTo("Plugins", "market");
                    }), 12),
                ],
            });

        yield return Section("custom", Loc.T("providers.custom"), CompactRadioCards.Create(
            [
                new CompactCard(ProviderTemplates.CustomChoice, Loc.T("providers.custom"), Loc.T("providers.customDetail"), new Div
                {
                    Class = "flex size-7 items-center justify-center rounded-[8px] border border-dashed border-border-strong",
                    Children = [Ui.Icon(LucideIconKind.Plus, 16, Ink.Secondary)],
                }),
            ], _w.Choice, Choose, Loc.T("providers.custom"), list: true));
    }

    private static Node Section(string key, string title, Node body) => new Div { Key = key, Class = "min-w-0", Children = [ProviderUi.Heading(title), body] };

    private Node Cards(IEnumerable<CompactCard> cards) => CompactRadioCards.Create(cards, _w.Choice, Choose, Loc.T("providers.addTitle"));

    private void Choose(string value) => Edit(() => _w.Choice = value);

    // ---- step 2

    private Node Details()
    {
        var tpl = _w.Template;
        var alternatives = _w.Alternatives(Templates);
        return Ui.Stack(16,
        [
            Text(Loc.T("providers.name"), _w.Name, v => _w.Name = v),
            tpl is { Variants.Count: > 0 }
                ? ProviderUi.Labeled(Loc.T("providers.variant"), Ui.Choice([("", Loc.T("providers.variantDefault")), .. tpl.Variants.Select(v => (v.Id, v.Name))], _w.VariantId,
                    id => Edit(() => _w.ChooseVariant(id)), null, Loc.T("providers.variant"), size: ControlSize.Medium))
                : null,
            _w.IsCustom ? ProviderUi.Labeled(Loc.T("providers.section.endpoints"), Endpoints(), Loc.T("providers.baseUrlHint")) : null,
            _w.IsCustom ? AuthScheme() : null,
            .. Credential(tpl),
            // A key a template's endpoints refuse (a plan key vs a pay-as-you-go key): offer the sibling templates (issues #8/#9).
            tpl is not null && alternatives.Count > 0
                ? Ui.Wrap(8, 4,
                [
                    ProviderUi.Secondary(Loc.T("providers.keyAlternative.wizard", ("name", tpl.Name), ("alt", string.Join(" / ", alternatives.Select(a => a.Name))))),
                    .. alternatives.Select(alt => Ui.Button(Loc.T("providers.keyAlternative.pick", ("alt", alt.Name)), () =>
                    {
                        _w.Choice = alt.Id;
                        _w.Pick(alt);
                    }, ButtonVariant.Ghost)),
                ])
                : null,
            ProviderUi.Labeled(Loc.T("providers.priceKey"), Ui.Choice(
                [new Option("", Loc.T("providers.priceKeyNone")), .. (Use(Host.Queries.PriceKeys).Data ?? []).Select(k => new Option(k.PriceKey, k.Label, k.PriceKey))], _w.PriceKey,
                v => Edit(() => _w.PriceKey = v), null, Loc.T("providers.priceKey"), size: ControlSize.Medium), Loc.T("providers.priceKeyHint")),
            _w.Accounts ? null : MoreOptions(tpl),
            _w.ShowTemplateModelsHint ? ProviderUi.Secondary(Loc.T("providers.templateModels", ("count", tpl!.ModelCount))) : null,
        ]);
    }

    private IEnumerable<Node?> Credential(ProviderTemplateInfo? tpl)
    {
        if (_w.Accounts)
        {
            yield return Ui.Alert(AlertTone.Info, Loc.T("providers.subscriptionWizardHint"), Loc.T("providers.subscriptionWizardDetail"));
        }
        else if (_w.AuthScheme == CloudCredentials.AwsSigV4)
        {
            yield return CloudCredentialFields.Aws(doc => Edit(() => _w.ApiKey = doc), _w.ApiKey);
            yield return CloudCredentialFields.RegionHint(_w.Endpoints.Select(e => e.BaseUrl));
        }
        else if (_w.AuthScheme == CloudCredentials.GcpServiceAccount)
        {
            yield return CloudCredentialFields.ServiceAccount(doc => Edit(() => _w.ApiKey = doc), f => Edit(() => _w.KeyProject = f?.ProjectId ?? ""), _w.ApiKey);
            yield return CloudCredentialFields.VertexTarget(_w.VertexProject, _w.VertexLocation, _w.KeyProject, (project, location) => Edit(() =>
            {
                _w.VertexProject = project;
                _w.VertexLocation = location;
            }));
        }
        else
        {
            yield return Ui.Stack(8,
                ProviderUi.Labeled(Loc.T("providers.apiKey"), Ui.Secret(_w.ApiKey, v => Edit(() => _w.ApiKey = v), name: Loc.T("providers.apiKey"), placeholder: "sk-…", mono: true, size: ControlSize.Medium), Loc.T("providers.apiKeyHint")),
                tpl?.ApiKeyUrl is { Length: > 0 } url && url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? Ui.Row(0, Ui.Button(Loc.T("providers.getKey"), () => OpenUrl(url), ButtonVariant.Ghost, LucideIconKind.ExternalLink))
                    : null);
        }
    }

    private Node Text(string label, string value, Action<string> set, string? placeholder = null, bool mono = false, string? hint = null)
        => ProviderUi.Labeled(label, Ui.TextBox(value, v => Edit(() => set(v)), name: label, placeholder: placeholder, mono: mono, size: ControlSize.Medium), hint);

    private Node AuthScheme() => ProviderUi.Labeled(Loc.T("providers.authScheme"),
        Ui.Choice(ProviderProtocols.AuthOptions, _w.AuthScheme, v => Edit(() => _w.AuthScheme = v), null, Loc.T("providers.authScheme"), size: ControlSize.Medium));

    private Node MoreOptions(ProviderTemplateInfo? tpl) => new Accordion
    {
        Collapsible = true,
        Value = _moreOpen ? "more" : "",
        ValueChanged = open =>
        {
            _moreOpen = open == "more";
            Refresh();
        },
        Children =
        [
            new AccordionItem
            {
                Value = "more",
                Title = Loc.T("providers.moreOptions"),
                Children =
                [
                    // Built only while open: a closed panel would still be read by assistive technology and hold focusable boxes.
                    !_moreOpen ? null : Ui.Stack(16,
                        tpl is null ? null : ProviderUi.Labeled(Loc.T("providers.section.endpoints"), Endpoints(), Loc.T("providers.endpointsFooter")),
                        _w.Endpoints.Select(e => e.Protocol).Distinct().Count() > 1 ? ProviderUi.Labeled(Loc.T("providers.preferred"), Preferred(), Loc.T("providers.preferredHint")) : null,
                        tpl is null ? null : AuthScheme(),
                        ProviderUi.Labeled(Loc.T("providers.headers"), Headers()),
                        Text(Loc.T("providers.proxy"), _w.Proxy, v => _w.Proxy = v, "http://127.0.0.1:7890", mono: true, hint: Loc.T("providers.proxyHint")),
                        ProviderUi.Labeled(Loc.T("providers.multiplier"), new Div
                        {
                            Class = "w-36",
                            Children =
                            [
                                new NumberField
                                {
                                    Value = (double)_w.Multiplier, Min = 0, Step = 0.01, Format = "0.####", Size = ControlSize.Small, AllowNegative = false, Rest = Ui.Named(Loc.T("providers.multiplier")),
                                    ValueChanged = v => Edit(() => _w.Multiplier = Math.Round((decimal)v, 4)),
                                },
                            ],
                        }, Loc.T("providers.multiplierHint")),
                        ProviderUi.Labeled(Loc.T("providers.initialModels"), Ui.Area(_w.Models, v => Edit(() => _w.Models = v), name: Loc.T("providers.initialModels"), mono: true, height: 84),
                            tpl is not null ? Loc.T("providers.initialModelsTemplateHint", ("count", tpl.ModelCount)) : Loc.T("providers.initialModelsCustomHint")),
                        Text(Loc.T("providers.notes"), _w.Notes, v => _w.Notes = v),
                        ProviderUi.Hint(Loc.T("providers.moreOptionsDetail"))),
                ],
            },
        ],
    };

    // The chips show their priority order.
    private Node Preferred() => Ui.Chips(
        ProviderProtocols.Options.Where(o => _w.Endpoints.Any(e => e.Protocol == o.Value)).Select(o =>
        {
            var index = _w.Preferred.IndexOf(o.Value);
            return (o.Value, index >= 0 ? $"{index + 1}. {o.Label}" : o.Label);
        }),
        _w.Preferred, next => Edit(() => _w.SetPreferred([.. next])), Loc.T("providers.preferred"));

    private Node Endpoints()
    {
        var used = _w.Endpoints.Select(e => e.Protocol).ToList();
        var free = ProviderProtocols.Options.Where(o => !used.Contains(o.Value)).ToList();
        return Ui.Stack(8,
        [
            .. _w.Endpoints.Select((e, i) => new Div
            {
                Key = i.ToString(CultureInfo.InvariantCulture),
                Class = "flex min-w-0 flex-row items-center gap-2",
                Children =
                [
                    Ui.Choice(ProviderProtocols.Options.Where(o => o.Value == e.Protocol || !used.Contains(o.Value)), e.Protocol, v => SetEndpoint(i, x => x with { Protocol = v }), 176, Loc.T("providers.protocol")),
                    Ui.Grow(Ui.TextBox(e.BaseUrl, v => SetEndpoint(i, x => x with { BaseUrl = v }), name: Loc.T("providers.baseUrl"), placeholder: "https://api.example.com/v1", mono: true)),
                    Ui.Tip(Loc.T("providers.fullUrlHint"), Ui.LabeledToggle(e.FullUrl == true, on => SetEndpoint(i, x => x with { FullUrl = on }), Loc.T("providers.fullUrl"))),
                    Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Edit(() => _w.SetEndpoints([.. _w.Endpoints.Where((_, j) => j != i)])), enabled: _w.Endpoints.Count > 1),
                ],
            }),
            free.Count == 0 ? null : Ui.Row(0, Ui.Button(Loc.T("providers.addEndpoint"),
                () => Edit(() => _w.SetEndpoints([.. _w.Endpoints, new TemplateEndpoint(free[0].Value, _w.Endpoints.FirstOrDefault()?.BaseUrl ?? "")])), ButtonVariant.Ghost, LucideIconKind.Plus)),
        ]);
    }

    // An in-place edit of one endpoint: the preferred order does not change (the protocol set is the same) unless the protocol itself did.
    private void SetEndpoint(int index, Func<TemplateEndpoint, TemplateEndpoint> change) => Edit(() => _w.SetEndpoints([.. _w.Endpoints.Select((e, j) => j == index ? change(e) : e)]));

    private Node Headers() => Ui.Stack(8,
    [
        .. _w.Headers.Select((h, i) => new Div
        {
            Key = i.ToString(CultureInfo.InvariantCulture),
            Class = "flex min-w-0 flex-row items-center gap-2",
            Children =
            [
                Ui.TextBox(h.Name, v => _w.Headers[i] = (v, _w.Headers[i].Value), 176, Loc.T("providers.headerName"), "Header", mono: true),
                Ui.Grow(Ui.TextBox(h.Value, v => _w.Headers[i] = (_w.Headers[i].Name, v), name: Loc.T("providers.headerValue"), placeholder: "value", mono: true)),
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Edit(() => _w.Headers.RemoveAt(i))),
            ],
        }),
        Ui.Row(0, Ui.Button(Loc.T("providers.addHeader"), () => Edit(() => _w.Headers.Add(("", ""))), ButtonVariant.Ghost, LucideIconKind.Plus)),
    ]);
}
