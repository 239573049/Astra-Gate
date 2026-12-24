using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core;
using Astra.Desktop.Components.Accounts;
using Astra.Desktop.Components.ProviderDetail;
using Astra.Desktop.Components.Providers;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.ProviderDetail;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.ProviderDetail;

/// <summary>
/// The provider detail page: the error alert, the loading skeleton, or the three tabs in a centered column at most 860 px wide, plus the header's sheets.
/// <para>A tab is built when it is first shown and then stays, hidden, so what was typed or picked in it is still there on the way back. A refetch that
/// brings the same provider changes nothing; a changed one (a save) resets the settings form only.</para>
/// </summary>
public sealed partial class ProviderDetailView : PageView<ProviderDetailPage>
{
    private readonly HashSet<ProviderTab> _visited = [];
    private ProviderTestSession? _test;
    private ProviderDto? _shown;
    private string? _json;
    private int _version;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        OnDetach(() => Page.SettingsDirty = false);
    }

    // The shell draws its own back button when the page was pushed over the list; this one is for a page opened by Navigate (after "duplicate").
    /// <inheritdoc />
    protected override Node? HeaderLeading() => Page.Ctx.Navigator.CanGoBack
        ? null
        : new Div { Class = "ml-2 shrink-0", Children = [Ui.IconButton(LucideIconKind.ArrowLeft, Loc.T("common.back"), Page.Back, variant: ButtonVariant.Secondary, size: ControlSize.Medium)] };

    /// <inheritdoc />
    protected override Node? HeaderActions()
    {
        if (Page.Api.Provider.IsError || Page.Provider is not { } p) return null;
        var id = p.Id;
        return Ui.Row(8,
            DetailUi.Button(Loc.T("providers.test"), OpenTest, icon: LucideIconKind.FlaskConical),
            Ui.Menu(
                new ArcButton
                {
                    Variant = ButtonVariant.Secondary,
                    Children = [Ui.Icon(LucideIconKind.Ellipsis), Loc.T("common.more"), Ui.Icon(LucideIconKind.ChevronDown, 12, Ink.Muted)],
                },
                [
                    new(Loc.T("providers.duplicate"), LucideIconKind.Copy, () => _ = Page.DuplicateAsync()),
                    new(Loc.T("providers.templateUpdate"), LucideIconKind.Sparkles, () => _ = TemplateUpdateSheet.OpenAsync(Overlays, Page.Ctx, Page.Api), Enabled: !string.IsNullOrEmpty(p.TemplateId)),
                    new(Loc.T("providers.templateSwitch"), LucideIconKind.ArrowLeftRight, () => Show(q => new TemplateSwitchSheet { Context = Page.Ctx, Api = Page.Api, Provider = q }), Enabled: TemplateSwitchLogic.CanSwitch(p)),
                    .. PluginShell.MenuItems("provider.row", () => new JsonObject { ["providerId"] = id }),
                    new(Loc.T("common.delete"), LucideIconKind.Trash2, () => _ = Page.DeleteAsync(), Destructive: true, SeparatorBefore: true),
                ]));
    }

    private void Show(Func<ProviderDto, Node> sheet)
    {
        if (Page.Provider is { } p) _ = Overlays.ShowAsync(() => sheet(p));
    }

    // The session outlives the dialog: protocol, prompt and limits are still set when it opens again (what ran is cleared on close).
    private void OpenTest()
    {
        if (Page.Provider is not { } p) return;
        var session = _test ??= new ProviderTestSession(p, Page.Api.TestStream, Page.Api.AfterTestRun);
        session.Provider = p;
        _ = Overlays.ShowAsync(() => new ProviderTestDialog { Context = Page.Ctx, Api = Page.Api, Session = session });
    }

    /// <inheritdoc />
    protected override Node Body()
    {
        var q = Use(Page.Api.Provider);
        return Ui.Stack(0,
            // the alert replaces the page, also when an older copy is cached
            q.IsError ? ProviderUi.Failure(q.Error?.Message)
            : q.Data is { } p ? Column(Tabs(Current(p)))
            : Column(new Div { Class = "pt-6", Children = [Ui.Loading(4)] }),
            PluginShell.Slot("provider.detail.tabs", new JsonObject { ["providerId"] = Page.Id }));
    }

    private static Node Column(Node content) => new Div { Class = "mx-auto w-full min-w-0 max-w-[860px]", Children = [content] };

    // The same provider again keeps its instance, and with it every form (react-query's structural sharing).
    private ProviderDto Current(ProviderDto p)
    {
        if (ReferenceEquals(p, _shown)) return p;
        var json = Json.SerializeApi(p);
        if (_shown is not null && json == _json) return _shown;
        _json = json;
        _version++;
        return _shown = p;
    }

    private Node Tabs(ProviderDto p)
    {
        _visited.Add(Page.Tab);
        return new Tabs
        {
            // another kind of provider has other tabs
            Key = p.AuthScheme,
            Value = Id(Page.Tab),
            ValueChanged = id => Page.Tab = Enum.GetValues<ProviderTab>().First(t => Id(t) == id),
            Class = "gap-8",
            Children =
            [
                new TabsList
                {
                    Children =
                    [
                        Trigger(ProviderTab.Models, Loc.T("providers.tab.models")),
                        Trigger(ProviderTab.Accounts, ProviderDetailLogic.AccountsTabLabel(p)),
                        Trigger(ProviderTab.Settings, Loc.T("providers.tab.settings")),
                    ],
                },
                Panel(ProviderTab.Models, active => new ModelsTabView { Context = Page.Ctx, Api = Page.Api, Provider = p, Active = active }),
                Panel(ProviderTab.Accounts, active => p.AuthScheme switch
                {
                    "plugin" => new PluginAccountsView { Context = Page.Ctx, Provider = p },
                    "oauth-subscription" => new SubscriptionAccountsView { Context = Page.Ctx, Provider = p },
                    _ => new ApiKeyTabView { Context = Page.Ctx, Api = Page.Api, Provider = p, Active = active },
                }),
                Panel(ProviderTab.Settings, active => new SettingsTabView { Key = _version, Context = Page.Ctx, Api = Page.Api, Provider = p, Active = active, DirtyChanged = d => Page.SettingsDirty = d }),
            ],
        };
    }

    private static string Id(ProviderTab tab) => tab switch
    {
        ProviderTab.Models => "models",
        ProviderTab.Accounts => "accounts",
        ProviderTab.Settings => "settings",
        _ => throw new ArgumentOutOfRangeException(nameof(tab)),
    };

    private static Node Trigger(ProviderTab tab, string label) => new TabsTrigger { Key = Id(tab), Value = Id(tab), Class = "min-w-[90px]", Children = [label] };

    private Node? Panel(ProviderTab tab, Func<bool, Node> content) => _visited.Contains(tab)
        ? new TabsContent { Key = "panel-" + Id(tab), Value = Id(tab), ForceMount = true, Children = [content(Page.Tab == tab)] }
        : null;
}
