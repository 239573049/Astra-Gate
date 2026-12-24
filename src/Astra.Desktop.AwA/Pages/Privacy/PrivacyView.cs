using Astra.Desktop.Components.Privacy;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Privacy;

/// <summary>The Privacy body: tabs over four sub-pages; only the selected one is mounted (and watches its queries).</summary>
public sealed partial class PrivacyView : PageView<PrivacyPageViewModel>
{
    /// <inheritdoc />
    protected override Node Body()
    {
        var context = Page.Context!;
        return new Tabs
        {
            Value = PrivacyPageViewModel.NameOf(Page.Tab),
            ValueChanged = tab => Page.Tab = PrivacyPageViewModel.TabOf(tab),
            Class = "gap-5",
            Children =
            [
                new TabsList
                {
                    Rest = new AttributeDictionary { ["aria-label"] = Loc.T("nav.privacy") },
                    Children = [.. Enum.GetValues<PrivacyTab>().Select(t => (Node?)Tab(t))],
                },
                Page.Tab switch
                {
                    PrivacyTab.Overview => new PrivacyOverviewView { Key = "overview", Api = Page.Api },
                    PrivacyTab.Logs => new PrivacyEventLogView { Key = "logs", Context = context, Api = Page.Api },
                    PrivacyTab.Rules => new PrivacyRulesView { Key = "rules", Context = context, Api = Page.Api },
                    PrivacyTab.Tester => new DryRunTesterView { Key = "tester", Api = Page.Api },
                    _ => throw new InvalidOperationException(),
                },
            ],
        };
    }

    private static TabsTrigger Tab(PrivacyTab tab)
    {
        var name = PrivacyPageViewModel.NameOf(tab);
        return new TabsTrigger { Key = name, Value = name, Class = "min-w-[88px]", Children = [Loc.T("privacy.tab." + name)] };
    }
}
