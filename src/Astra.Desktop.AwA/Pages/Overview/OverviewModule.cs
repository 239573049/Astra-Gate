using System.Text.Json.Nodes;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;

namespace Astra.Desktop.Pages.Overview;

/// <summary>The Overview route (web <c>OverviewPage</c>).</summary>
public sealed class OverviewModule : IPageModule
{
    /// <summary>
    /// Remembers the daily bill's style in <paramref name="prefs"/> (desktop-prefs.json; web: localStorage astra.bill.style). Called once by the app's start-up;
    /// without it the style lasts as long as the process.
    /// </summary>
    public static void UsePrefs(DesktopPrefs prefs) => BillPrefs.Use(new DesktopBillPrefs(prefs));

    /// <inheritdoc />
    public void Register(IPageRegistrar pages) => pages.Add(AppRoute.Overview, (ctx, param) => new OverviewPage(ctx, param), page => new OverviewView { Page = page });

    /// <summary>The <see cref="BillPrefs.Key"/> entry of the shell's prefs file.</summary>
    private sealed class DesktopBillPrefs(DesktopPrefs prefs) : IBillPrefsStore
    {
        public JsonNode? Get(string key) => prefs.GetExtra(key);

        public void Set(string key, JsonNode? value) => prefs.SetExtra(key, value);
    }
}
