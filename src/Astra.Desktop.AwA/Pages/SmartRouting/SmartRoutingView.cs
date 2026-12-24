using Astra.Desktop.Components.SmartRouting;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.SmartRouting;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.SmartRouting;

/// <summary>The body of the Smart routing page: the settings form, or why there is none yet.</summary>
public sealed partial class SmartRoutingView : PageView<SmartRoutingPage>
{
    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        Watch(Page.Model, nameof(SmartRoutingPageModel.Form));
    }

    /// <inheritdoc />
    protected override Node Body()
    {
        if (Page.Model.Form is { } form) return new SmartRoutingFormView { Form = form, Api = Page.Model.Api, Now = () => Page.Now };
        var settings = Use(Page.Model.Api.Settings);
        return new Div
        {
            Class = "mx-auto w-full max-w-[760px]",
            Children = [settings.Error is { } error ? Ui.Alert(AlertTone.Danger, Loc.T("smartRouting.loadFailed"), error.Message) : new Div { Class = "py-8", Children = [Ui.Loading()] }],
        };
    }
}
