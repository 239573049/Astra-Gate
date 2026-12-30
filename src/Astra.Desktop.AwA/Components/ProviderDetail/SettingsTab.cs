using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core.Models;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Pricing;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.Core.Providers;
using Astra.Desktop.Shell;

namespace Astra.Desktop.Components.ProviderDetail;

/// <summary>
/// The settings tab (web <c>SettingsTab</c>): basic info, auth scheme, endpoints with the preferred-protocol chips, billing, advanced (proxy, headers, the
/// adapter settings JSON) and read-only info. Edits go to a working copy (<see cref="ProviderSettingsForm"/>); while it differs from the saved provider a
/// pill offers Revert and Save, and Save sends only the changed fields. The page gives the tab a new key when the provider changed.
/// </summary>
internal sealed partial class SettingsTabView : View
{
    private ProviderSettingsForm? _saved;
    private ProviderSettingsForm _form = null!;
    private string? _adapter;
    private bool _dirty;

    public PageContext Context { get; set; } = null!;

    public ProviderDetailApi Api { get; set; } = null!;

    public ProviderDto Provider { get; set; } = null!;

    /// <summary>Whether the tab is the one shown.</summary>
    public bool Active { get; set; }

    /// <summary>Told when the form starts or stops differing from the saved provider.</summary>
    public Action<bool>? DirtyChanged { get; set; }

    protected override void Attached() => DirtyChanged?.Invoke(false);

    protected override Node Render()
    {
        if (_saved is null) _saved = _form = ProviderSettingsForm.From(Provider);
        return Ui.Stack(0, Basic(), Auth(), Endpoints(), Billing(), ImageCompression(), Advanced(), Info(), _dirty ? Pill() : null);
    }

    private void Set(Func<ProviderSettingsForm, ProviderSettingsForm> change)
    {
        _form = change(_form);
        var dirty = _form.IsDirty(_saved!);
        if (dirty != _dirty) DirtyChanged?.Invoke(_dirty = dirty);
        Refresh();
    }

    private Node Basic() => RowBuilder.Group(Loc.T("providers.section.basic"), null,
        DetailUi.Row(Loc.T("providers.name"), null, DetailUi.Box(_form.Name, v => Set(f => f with { Name = v }), Loc.T("providers.name"), 256)),
        DetailUi.Row(Loc.T("common.enabled"), null, Ui.Toggle(_form.Enabled, on => Set(f => f with { Enabled = on }), Loc.T("common.enabled"))),
        DetailUi.Row(Loc.T("providers.notes"), null, DetailUi.Box(_form.Notes, v => Set(f => f with { Notes = v.Length > 0 ? v : null }), Loc.T("providers.notes"), 256)));

    // The API key and the accounts have their own tab; only the scheme is here.
    private Node Auth() => RowBuilder.Group(Loc.T("providers.section.auth"), null,
        DetailUi.Row(Loc.T("providers.authScheme"), null,
            DetailUi.Choice(ProviderProtocols.AuthOptions, _form.AuthScheme, v => Set(f => f with { AuthScheme = v }), Loc.T("providers.authScheme"), 192)));

    private Node Endpoints() => RowBuilder.Group(Loc.T("providers.section.endpoints"), Loc.T("providers.endpointsFooter"),
    [
        .. _form.Endpoints.Select((e, i) => new Div
        {
            Key = "endpoint-" + i,
            Class = "flex min-w-0 flex-row items-center gap-2 px-4 py-3",
            Children =
            [
                DetailUi.Choice(ProviderProtocols.Options, e.Protocol, v => Set(f => f.WithEndpoint(i, x => x with { Protocol = v })), Loc.T("providers.protocol"), 192),
                Ui.Grow(DetailUi.Box(e.BaseUrl, v => Set(f => f.WithEndpoint(i, x => x with { BaseUrl = v })), Loc.T("providers.baseUrl"), mono: true)),
                Ui.LabeledToggle(e.FullUrl == true, on => Set(f => f.WithEndpoint(i, x => x with { FullUrl = on })), Loc.T("providers.fullUrl")),
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Set(f => f.WithoutEndpoint(i))),
            ],
        }),
        Ui.Pad(Ui.Row(0, Ui.Button(Loc.T("providers.addEndpoint"), () => _ = Overlays.ShowAsync(() => new AddEndpointSheet { Add = e => Set(f => f with { Endpoints = [.. f.Endpoints, e] }) }), ButtonVariant.Ghost, LucideIconKind.Plus)), y: 8),
        new SettingsRow
        {
            LabelNode = DetailUi.Label(Loc.T("providers.preferred")),
            DetailNode = Ui.Stack(4,
                ProviderUi.Hint(Loc.T("providers.preferredHint"), Ink.Secondary),
                // a protocol without an endpoint address is skipped when the upstream is picked: say which ones are dead weight
                new Fragment { Children = [.. _form.PreferredMissing.Select(p => new Div { Key = p, Children = [ProviderUi.Hint(Loc.T("providers.preferredMissing", ("protocol", ProviderProtocols.Name(p))), Ink.Warning)] })] }),
            Trailing =
            [
                Ui.Chips(ProviderProtocols.Options.Select(o => (o.Value, ProviderSettingsForm.ChipLabel(_form.Preferred, o.Value))), _form.Preferred,
                    next => Set(f => f with { Preferred = ProviderSettingsForm.ReorderPreferred(f.Preferred, [.. next]) }), Loc.T("providers.preferred")),
            ],
        },
    ]);

    private Node Billing() => RowBuilder.Group(Loc.T("providers.section.billing"), Loc.T("providers.billingFooter"),
        DetailUi.Row(Loc.T("providers.priceKey"), Loc.T("providers.priceKeyHint"), DetailUi.Choice(
            ProviderDetailLogic.PriceKeyOptions(Provider, (Active ? Use(Api.PriceKeys) : Api.PriceKeys).Data), _form.PriceKeyChoice, v => Set(f => f with { PriceKey = ProviderSettingsForm.PriceKeyOf(v) }), Loc.T("providers.priceKey"), 224)),
        DetailUi.Row(Loc.T("providers.multiplier"), Loc.T("providers.multiplierHint"),
            DetailUi.Number(_form.PriceMultiplier, v => Set(f => f with { PriceMultiplier = v ?? 1 }), Loc.T("providers.multiplier"), min: 0)));

    private Node? ImageCompression()
    {
        if (!ProviderSettingsForm.IsCopilot(Provider)) return null;
        var cfg = _form.ImageCompression;
        var formats = new (string Value, string Label)[]
        {
            (CopilotImageCompression.FormatJpeg, Loc.T("providers.imageCompression.format.jpeg")),
            (CopilotImageCompression.FormatWebp, Loc.T("providers.imageCompression.format.webp")),
        };
        var rows = new List<Node?>
        {
            DetailUi.Row(Loc.T("providers.imageCompression.enabled"), Loc.T("providers.imageCompression.enabledHint"),
                Ui.Toggle(cfg.Enabled, on => Set(f => f.WithImageCompression(c => c with { Enabled = on })), Loc.T("providers.imageCompression.enabled"))),
        };
        if (cfg.Enabled)
        {
            rows.Add(DetailUi.Row(Loc.T("providers.imageCompression.threshold"), Loc.T("providers.imageCompression.thresholdHint"),
                DetailUi.Number(cfg.ThresholdKb, v => { if (v is { } n) Set(f => f.WithImageCompression(c => c with { ThresholdKb = (int)n })); }, Loc.T("providers.imageCompression.threshold"), integer: true, min: CopilotImageCompression.MinThresholdKb)));
            rows.Add(DetailUi.Row(Loc.T("providers.imageCompression.targetMax"), Loc.T("providers.imageCompression.targetMaxHint"),
                DetailUi.Number(cfg.TargetMaxKb, v => { if (v is { } n) Set(f => f.WithImageCompression(c => c with { TargetMaxKb = (int)n })); }, Loc.T("providers.imageCompression.targetMax"), integer: true, min: CopilotImageCompression.MinTargetMaxKb)));
            rows.Add(DetailUi.Row(Loc.T("providers.imageCompression.maxDimension"), Loc.T("providers.imageCompression.maxDimensionHint"),
                DetailUi.Number(cfg.MaxDimension, v => { if (v is { } n) Set(f => f.WithImageCompression(c => c with { MaxDimension = (int)n })); }, Loc.T("providers.imageCompression.maxDimension"), integer: true, min: 0)));
            rows.Add(DetailUi.Row(Loc.T("providers.imageCompression.quality"), Loc.T("providers.imageCompression.qualityHint"),
                DetailUi.Number(cfg.Quality, v => { if (v is { } n) Set(f => f.WithImageCompression(c => c with { Quality = (int)n })); }, Loc.T("providers.imageCompression.quality"), integer: true, min: CopilotImageCompression.MinQuality)));
            rows.Add(DetailUi.Row(Loc.T("providers.imageCompression.format"), Loc.T("providers.imageCompression.formatHint"),
                DetailUi.Choice(formats, cfg.Format, v => Set(f => f.WithImageCompression(c => c with { Format = v })), Loc.T("providers.imageCompression.format"), 240)));
        }
        if (cfg != CopilotImageCompression.Default)
            rows.Add(Ui.Pad(Ui.Row(0, Ui.Button(Loc.T("providers.imageCompression.reset"), () => Set(f => f.WithImageCompression(_ => CopilotImageCompression.Default)), ButtonVariant.Ghost, LucideIconKind.RotateCcw)), y: 8));
        return RowBuilder.Group(Loc.T("providers.imageCompression.title"), Loc.T("providers.imageCompression.footer"), [.. rows]);
    }

    private Node Advanced() => RowBuilder.Group(Loc.T("providers.section.advanced"), null,
        _form.AuthScheme is not ("oauth-subscription" or "plugin") && _form.Endpoints.Any(e => e.Protocol == "anthropic")
            ? DetailUi.Row(Loc.T("providers.mimicClaudeCode"), Loc.T("providers.mimicClaudeCode.hint"), Ui.Toggle(_form.MimicClaudeCode, on => Set(f => f.WithMimicClaudeCode(on)), Loc.T("providers.mimicClaudeCode")))
            : null,
        DetailUi.Row(Loc.T("providers.proxy"), Loc.T("providers.proxyHint"),
            DetailUi.Box(_form.HttpProxy, v => Set(f => f with { HttpProxy = v.Length > 0 ? v : null }), Loc.T("providers.proxy"), 256, "http://127.0.0.1:7890", mono: true)),
        Ui.Pad(Headers()),
        Provider.Settings.Count == 0 ? null : Ui.Pad(ProviderUi.Labeled(Loc.T("providers.adapterSettings"), new Div
        {
            // read when the box is left: half-typed JSON is not an error
            OnFocusOut = _ => ApplyAdapter(),
            Children = [Ui.Area(_adapter ?? PricingDocument.PrettyJson(_form.Settings), v => _adapter = v, name: Loc.T("providers.adapterSettings"), mono: true, height: 96)],
        })));

    private void ApplyAdapter()
    {
        if (_adapter is not { } text) return;
        JsonNode? parsed = null;
        try { parsed = JsonNode.Parse(text); }
        catch (JsonException) { }
        if (parsed is JsonObject settings) Set(f => f with { Settings = settings });
        else Context.Feedback.Error(Loc.T("common.invalidJson"));
    }

    private Node Headers() => Ui.Stack(8,
    [
        Ui.Text(Loc.T("providers.headers"), 13),
        .. _form.Headers.Select((h, i) => new Div
        {
            Key = "header-" + i,
            Class = "flex min-w-0 flex-row items-center gap-2",
            Children =
            [
                DetailUi.Box(h.Name, v => Set(f => f.WithHeader(i, v, f.Headers[i].Value)), Loc.T("providers.headerName"), 192, "Header", mono: true),
                Ui.Grow(DetailUi.Box(h.Value, v => Set(f => f.WithHeader(i, f.Headers[i].Name, v)), Loc.T("providers.headerValue"), placeholder: "value", mono: true)),
                Ui.IconButton(LucideIconKind.Trash2, Loc.T("common.delete"), () => Set(f => f.WithoutHeader(i))),
            ],
        }),
        Ui.Row(0, Ui.Button(Loc.T("providers.addHeader"), () => _ = Overlays.ShowAsync(() => new AddHeaderSheet { Add = (name, value) => Set(f => f.AddHeader(name, value)) }), ButtonVariant.Ghost, LucideIconKind.Plus)),
    ]);

    private Node Info() => RowBuilder.Group(Loc.T("providers.section.info"), null, Ui.Pad(Ui.Stack(0,
        Ui.KeyValue("ID", Provider.Id),
        string.IsNullOrEmpty(Provider.AdapterId) ? null : Ui.KeyValue(Loc.T("providers.adapter"), Provider.AdapterId),
        Ui.KeyValue(Loc.T("providers.boundClients"), ProviderDetailLogic.BoundClients(Provider.BoundClients)))));

    private Node Pill() => new Div
    {
        Class = "sticky bottom-2 z-10 mb-2 ml-auto flex w-fit flex-row items-center gap-2 rounded-full border-[0.5px] border-border bg-surface-raised py-1 pr-1 pl-4 shadow-floating",
        Role = Role.Group,
        AriaLabel = Loc.T("common.unsaved"),
        Children =
        [
            Ui.Text(Loc.T("common.unsaved"), 12, Ink.Secondary),
            Ui.Button(Loc.T("common.revert"), Revert),
            Ui.AsyncButton(Loc.T("common.save"), SaveAsync, ButtonVariant.Primary),
        ],
    };

    private void Revert()
    {
        _adapter = null;
        Set(_ => _saved!);
    }

    private async Task SaveAsync()
    {
        var patch = _form.Patch(_saved!);
        if (await PdRun.TryAsync(Context, () => Api.UpdateAsync(patch))) Context.Feedback.Success(Loc.T("common.saved"));
    }
}

/// <summary>Adds an endpoint (web <c>AddEndpointSheet</c>): protocol, an http(s) address, and whether it is the full request URL.</summary>
internal sealed partial class AddEndpointSheet : View
{
    private string _protocol = "openai-chat";
    private string _url = "";
    private bool _full;

    /// <summary>Receives the endpoint.</summary>
    public Action<EndpointRow> Add { get; set; } = null!;

    protected override Node Render()
    {
        var valid = ProviderSettingsForm.ValidBaseUrl(_url);
        return new Sheet
        {
            Title = Loc.T("providers.addEndpoint"),
            Description = Loc.T("providers.addEndpointDetail"),
            Body = Ui.Stack(12,
                ProviderUi.Labeled(Loc.T("providers.protocol"), DetailUi.Choice(ProviderProtocols.Options, _protocol, v => { _protocol = v; Refresh(); }, Loc.T("providers.protocol"))),
                ProviderUi.Labeled(Loc.T("providers.baseUrl"),
                    DetailUi.Box(_url, v => { _url = v; Refresh(); }, Loc.T("providers.baseUrl"), placeholder: "https://api.example.com/v1", mono: true, invalid: _url.Length > 0 && !valid, autoFocus: true),
                    Loc.T(_full ? "providers.fullUrlHint" : "providers.baseUrlHint")),
                Ui.LabeledToggle(_full, on => { _full = on; Refresh(); }, Loc.T("providers.fullUrl"))),
            Footer =
            [
                Ui.CancelButton(),
                DetailUi.Button(Loc.T("common.add"), () =>
                {
                    Add(new EndpointRow(_protocol, _url.Trim(), _full ? true : null));
                    CloseSheet();
                }, ButtonVariant.Primary, enabled: valid),
            ],
        };
    }
}

/// <summary>Adds an extra header (web <c>AddHeaderSheet</c>): a name of letters, digits and dashes, and a value.</summary>
internal sealed partial class AddHeaderSheet : View
{
    private string _name = "";
    private string _value = "";

    /// <summary>Receives the name and the value.</summary>
    public Action<string, string> Add { get; set; } = null!;

    protected override Node Render()
    {
        var valid = ProviderSettingsForm.ValidHeaderName(_name);
        return new Sheet
        {
            Title = Loc.T("providers.addHeader"),
            Description = Loc.T("providers.addHeaderDetail"),
            Body = Ui.Stack(12,
                ProviderUi.Labeled(Loc.T("providers.headerName"),
                    DetailUi.Box(_name, v => { _name = v; Refresh(); }, Loc.T("providers.headerName"), placeholder: "X-Custom-Header", mono: true, invalid: _name.Length > 0 && !valid, autoFocus: true)),
                ProviderUi.Labeled(Loc.T("providers.headerValue"), DetailUi.Box(_value, v => _value = v, Loc.T("providers.headerValue"), mono: true))),
            Footer =
            [
                Ui.CancelButton(),
                DetailUi.Button(Loc.T("common.add"), () =>
                {
                    Add(_name.Trim(), _value);
                    CloseSheet();
                }, ButtonVariant.Primary, enabled: valid),
            ],
        };
    }
}
