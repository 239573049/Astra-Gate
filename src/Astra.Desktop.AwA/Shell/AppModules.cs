namespace Astra.Desktop.Shell;

/// <summary>
/// The one place that lists the app's page modules, one line each. Adding an area's pages = adding its module here (an explicit list instead of
/// reflection: AOT, and a visible diff). Routes without a module keep the placeholder page.
/// </summary>
public static class AppModules
{
    /// <summary>Every module the app registers at startup.</summary>
    public static IReadOnlyList<IPageModule> All { get; } =
    [
        new Pages.Clients.ClientsModule(),
        new Pages.Mcp.McpModule(),
        new Pages.Library.LibraryModule(),
        new Pages.Tools.ToolsModule(),
        new Pages.Models.ModelsModule(),
        new Pages.Overview.OverviewModule(),
        new Pages.Plugins.PluginsModule(),
        new PluginUi.PluginPageModule(),
        new PluginUi.PluginGalleryModule(),
        new Pages.Privacy.PrivacyModule(),
        new Pages.ProviderDetail.ProviderDetailModule(),
        new Pages.Providers.ProvidersModule(Components.ProviderDetail.ProviderTestDialog.Opener),
        new Pages.Requests.RequestsModule(),
        new Pages.Settings.SettingsModule(),
        new Pages.Skills.SkillsModule(),
        new Pages.SmartRouting.SmartRoutingModule(),
        new Pages.RoutingGroups.RoutingGroupsModule(),
        new Pages.Tokens.TokensModule(),
        new Pages.Traces.TracesModule(),
    ];
}
