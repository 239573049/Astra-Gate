using Astra.Api.Contracts;
using Astra.Desktop.Components.Pricing;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Models;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Models;

/// <summary>
/// The model detail page's body (web <c>ModelDetailPage</c>): basic fields, capabilities, provider prices and overrides on the left, the price editor and the
/// billing simulator on the right; one column below a 1280px window.
/// </summary>
public sealed partial class ModelDetailView : PageView<ModelDetailPage>
{
    /// <inheritdoc />
    // Pushed over another page the toolbar has its own back button; opened from the list there is no history and the page draws one.
    protected override Node? HeaderLeading() => Page.Context!.Navigator.CanGoBack
        ? null
        : new Div { Class = "shrink-0", Children = [Ui.Button(null, () => Page.Context!.Navigator.Navigate("Models"), tip: Loc.T("common.back"), size: ControlSize.Medium, leading: Ui.Icon(LucideIconKind.ArrowLeft, 16))] };

    /// <inheritdoc />
    protected override Node? HeaderActions() => Page.Detail is not { } model
        ? null
        : Ui.Row(8,
            model.Source == "user" ? Keyed("delete", DeleteMorph.Create(Loc.T("models.deleteConfirm", ("id", Page.Id)), Page.DeleteAsync)) : null,
            Page.IsDirty ? Keyed("revert", Ui.Button(Loc.T("common.revert"), Page.Revert, size: ControlSize.Medium)) : null,
            Keyed("save", Ui.Button(Loc.T("common.save"), () => _ = Page.SaveAsync(), ButtonVariant.Primary, loading: Page.IsSaving, enabled: Page.IsDirty, size: ControlSize.Medium)));

    // Without keys the revert button that appears takes over the save button and morphs its label.
    private static Node Keyed(string key, Node node)
    {
        node.Key = key;
        return node;
    }

    /// <inheritdoc />
    protected override Node Body()
    {
        if (Page.IsError) return Ui.Alert(AlertTone.Danger, Loc.T("common.error"), Page.ErrorText);
        if (Page.Detail is not { } model || Page.Form is not { } form) return new Div { Class = "mx-auto max-w-[1100px]", Children = [Ui.Loading(5)] };
        return new Div
        {
            Class = "mx-auto grid min-w-0 max-w-[1100px] grid-cols-1 items-start gap-x-6 xl:grid-cols-2",
            Children =
            [
                Column(Basic(model, form), Capabilities(model, form), ProviderPrices(model), model.ProviderOverrides.Count > 0 ? Overrides(model) : null),
                Column(Pricing(model, form), Simulator(model, form)),
            ],
        };
    }

    private static Node Column(params Node?[] sections) => new Div { Class = "flex min-w-0 flex-col", Children = [.. sections] };

    /// <summary>The "modified" badge and, for a seeded model, the reset button of a field the user changed.</summary>
    private Node? Marker(ModelDetailDto model, string field) => !model.UserModifiedFields.Contains(field)
        ? null
        : Ui.Row(4, Ui.Badge(Loc.T("models.modified"), Tone.Orange),
            model.Source == "seed" ? Ui.IconButton(LucideIconKind.RotateCcw, Loc.T("models.resetField"), () => _ = Page.ResetFieldAsync(field)) : null);

    // ---------- left column ----------

    private Node Basic(ModelDetailDto model, ModelForm form)
    {
        SettingsRow Row(string label, string? field, Node editor) => new()
        {
            // An input starts afresh with a replaced form, whatever was half-typed in it.
            Key = $"{label}-{Page.Version}",
            LabelNode = Ui.Row(8, Ui.Text(Loc.T(label)), field is null ? null : Marker(model, field)),
            Trailing = [editor],
        };
        Node Text(string label, string? value, Func<ModelForm, string, ModelForm> set, bool mono = false, string? placeholder = null)
            => PricingUi.TextBox(value, v => Page.Edit(f => set(f, v)), 240, mono, Loc.T(label), placeholder);
        Node Number(string label, long? value, Func<ModelForm, long?, ModelForm> set)
            => PricingUi.Number(value, v => Page.Edit(f => set(f, (long?)v)), 144, Loc.T(label), integer: true);
        return RowBuilder.Group(Loc.T("models.section.basic"), model.Source == "seed" ? Loc.T("models.modifiedFooter") : null,
            Row("models.field.displayName", "displayName", Text("models.field.displayName", form.DisplayName, (f, v) => f with { DisplayName = v })),
            Row("models.field.vendor", null, Text("models.field.vendor", form.Vendor, (f, v) => f with { Vendor = v })),
            Row("models.field.family", "family", Text("models.field.family", form.Family, (f, v) => f.WithFamily(v))),
            Row("models.field.aliases", "aliases", Text("models.field.aliases", form.AliasText, (f, v) => f with { AliasText = v }, mono: true, "a, b, c")),
            Row("models.field.contextWindow", "contextWindow", Number("models.field.contextWindow", form.ContextWindow, (f, v) => f with { ContextWindow = v })),
            Row("models.field.maxOutputTokens", "maxOutputTokens", Number("models.field.maxOutputTokens", form.MaxOutputTokens, (f, v) => f with { MaxOutputTokens = v })),
            Row("common.enabled", null, Ui.Toggle(form.Enabled, on => Page.Edit(f => f with { Enabled = on }), Loc.T("common.enabled"))));
    }

    // A group heading with a marker right after its text (web: a node as the title).
    private static Node Titled(string title, Node? after, Node group) => new Div
    {
        Class = "min-w-0",
        Children = [new Div { Class = "mx-1 mb-2", Children = [Ui.Row(8, Ui.Text(title, 12, Ink.Secondary, Weight.Medium), after)] }, group],
    };

    private Node Capabilities(ModelDetailDto model, ModelForm form) => Titled(Loc.T("models.section.capabilities"), Marker(model, "capabilities"), RowBuilder.Group(null, null, new Div
    {
        Class = "grid grid-cols-2 gap-x-4 gap-y-3 p-4",
        Children =
        [
            .. ModelCapabilityList.All.Select(c => new Div
            {
                Key = c.Key,
                Class = "flex min-h-8 min-w-0 items-center",
                Children = [Ui.Check(ModelCapabilityList.Get(form.Capabilities, c.Key) == true, on => Page.Edit(f => f.WithCapability(c.Key, on)), Loc.T(c.LabelKey))],
            }),
        ],
    }));

    private void OpenPrice(ModelDetailDto model, ModelPriceDto? editing)
        => _ = Overlays.ShowAsync(() => new PriceSheet { Context = Page.Context!, PriceKeys = Page.PriceKeys, Model = model, Editing = editing });

    private Node ProviderPrices(ModelDetailDto model) => new SettingsGroup
    {
        Title = Loc.T("models.section.providerPrices"),
        Action = Ui.Button(Loc.T("common.add"), () => OpenPrice(model, null), ButtonVariant.Ghost, LucideIconKind.Plus),
        Footer = Loc.T("models.providerPricesFooter"),
        Rows = model.ProviderPrices.Count == 0
            ? [new SettingsRow { LabelNode = Ui.Note(Loc.T("models.noProviderPrices")) }]
            :
            [
                .. model.ProviderPrices.Select(price => new SettingsRow
                {
                    Key = price.PriceKey,
                    LabelNode = Ui.Row(8, Ui.Text(price.PriceKey, 12.5, mono: true), price.UserModified ? Ui.Badge(Loc.T("models.modified"), Tone.Orange) : null),
                    Detail = ModelDetailText.PriceDetail(price.Pricing, price.UpstreamModelId),
                    Trailing =
                    [
                        Ui.IconButton(LucideIconKind.Pencil, Loc.T("common.edit"), () => OpenPrice(model, price)),
                        DeleteMorph.Create(Loc.T("models.deletePrice", ("key", price.PriceKey)), () => Page.DeletePriceAsync(price.PriceKey)),
                    ],
                }),
            ],
    };

    private Node Overrides(ModelDetailDto model) => RowBuilder.Group(Loc.T("models.section.overrides"), Loc.T("models.overridesFooter"),
    [
        .. model.ProviderOverrides.Select((o, i) => new SettingsRow
        {
            Key = $"{o.ProviderId}-{i}",
            LabelNode = Ui.Row(0, Ui.Link(o.ProviderName, () => Page.Context!.Navigator.Navigate("ProviderDetail", o.ProviderId), 13)), // a link on its own is stretched and centres its text
            Detail = ModelDetailText.OverrideDetail(o),
        }),
    ]);

    // ---------- right column ----------

    private Node Pricing(ModelDetailDto model, ModelForm form) => new Div
    {
        Class = "mb-5 min-w-0",
        Children =
        [
            Ui.SectionTitle(Loc.T("models.section.pricing"), Marker(model, "pricing")),
            Ui.Note(Loc.T("models.pricingHint"), Ink.Secondary, cls: "mx-1 mb-3"),
            Ui.Card(new PricingEditor { Key = Page.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), Value = form.Pricing, AllowEmpty = true, Changed = v => Page.Edit(f => f with { Pricing = v }) }, 16),
        ],
    };

    // While the form is unsaved the simulator prices the working document, otherwise the saved model.
    private Node Simulator(ModelDetailDto model, ModelForm form)
    {
        var dirty = Page.IsDirty;
        return new Div
        {
            Class = "mb-5 min-w-0",
            Children =
            [
                Ui.SectionTitle(Loc.T("models.section.simulator")),
                Ui.Card(Ui.Stack(12,
                    new BillingSimulator { Context = Page.Context!, ModelId = dirty ? null : model.Id, Pricing = dirty ? form.Pricing : null },
                    dirty ? Ui.Note(Loc.T("models.simulatorUnsaved")) : null), 16),
            ],
        };
    }
}
