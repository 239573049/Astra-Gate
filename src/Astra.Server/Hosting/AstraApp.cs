using System.Net;
using Astra.Clients.Config;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Data;
using Astra.Gateway.Http;
using Astra.Gateway.Pipeline;
using Astra.Gateway.Protocol;
using Astra.Gateway.Routing;
using Astra.Plugins;
using Astra.Plugins.Packages;
using Astra.Plugins.Runtime;
using Astra.Providers.Quota;
using Astra.Providers.Subscription;
using Astra.Providers.Templates;
using Astra.Server.Alerts;
using Astra.Server.Api;
using Astra.Server.Backup;
using Astra.Server.Security;
using Microsoft.AspNetCore.DataProtection;

namespace Astra.Server.Hosting;

/// <summary>Builds the Astra web application (used by `serve` and by integration tests).</summary>
public static class AstraApp
{
    public sealed class BuildOptions
    {
        public required AstraPaths Paths { get; init; }
        public required ServerOptions Server { get; init; }

        /// <summary>Integration tests plug in TestServer / fake upstreams here.</summary>
        public Action<WebApplicationBuilder>? ConfigureBuilder { get; init; }

        public bool WriteRuntimeFile { get; init; } = true;

        /// <summary>Pre-initialized database (tests); otherwise migrated + seeded from <see cref="Paths"/>.</summary>
        public AstraDatabase? Database { get; init; }
    }

    public static WebApplication Create(BuildOptions o)
    {
        var paths = o.Paths;
        var server = o.Server;
        paths.EnsureCreated();
        // Migrations + seed import run before the host starts (console context: no sync-context deadlock risk).
        var database = o.Database ?? AstraDatabase.InitializeAsync(paths).GetAwaiter().GetResult();

        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Directory.Exists(webRoot) ? webRoot : null,
        });

        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            if (server.Host is "localhost") k.ListenLocalhost(server.Port);
            else if (server.Host is "0.0.0.0" or "*") k.ListenAnyIP(server.Port);
            else k.Listen(IPAddress.Parse(server.Host.Trim('[', ']')), server.Port);
        });

        var level = Enum.TryParse<LogLevel>(server.LogLevel, true, out var l) ? l : LogLevel.Information;
        builder.Logging.SetMinimumLevel(level);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        // Keys live in ~/.astra/keys with owner-only permissions; the "unencrypted key" warning is expected.
        builder.Logging.AddFilter("Microsoft.AspNetCore.DataProtection", LogLevel.Error);
        builder.Logging.AddProvider(new FileLoggerProvider(paths.LogsDir, level));

        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(paths.KeysDir))
            .SetApplicationName("Astra");

        builder.Services.AddSingleton(paths);
        builder.Services.AddSingleton(server);
        builder.Services.AddSingleton(database);
        builder.Services.AddSingleton(ClientEnvironment.Real);
        builder.Services.AddSingleton<ClientInstallService>();
        builder.Services.AddHostedService<ClientProbeWarmup>();
        builder.Services.AddHostedService<TemplateAutoUpdate>();
        builder.Services.AddSingleton<ClientService>();
        builder.Services.AddSingleton<ProfileService>();
        builder.Services.AddSingleton<ClaudeDirectService>();
        builder.Services.AddSingleton<TokenService>();
        builder.Services.AddSingleton<TokenInviteService>();
        Astra.Gateway.Mcp.McpUpstreamPool.ServerVersion = ServerOptions.Version.Split('+')[0];
        builder.Services.AddSingleton<Astra.Gateway.Mcp.McpRuntime>();
        builder.Services.AddSingleton<Astra.Gateway.Mcp.McpUpstreamPool>();
        builder.Services.AddSingleton<Astra.Gateway.Mcp.McpAggregator>();
        builder.Services.AddSingleton<McpService>();
        builder.Services.AddSingleton<McpOAuthService>();
        builder.Services.AddSingleton<ConnectService>();
        builder.Services.AddHostedService<TokenMigrationWorker>();
        builder.Services.AddSingleton<ProviderTemplateCatalog>();
        builder.Services.AddSingleton<ProviderProbe>();
        builder.Services.AddSingleton<ImportService>();
        builder.Services.AddSingleton<ClientMcpService>();
        builder.Services.AddSingleton<LocalMcpService>();
        builder.Services.AddSingleton<LibraryService>();
        builder.Services.AddSingleton<ResourceLibraryService>();
        builder.Services.AddSingleton<ProviderBackupService>();
        builder.Services.AddSingleton<WebDavBackupService>();
        // whole-installation backup, restore and multi-machine sync (linked update 38)
        builder.Services.AddSingleton<Astra.Server.Backup.SyncStateStore>();
        builder.Services.AddSingleton<Astra.Server.Backup.DeviceIdentity>();
        builder.Services.AddSingleton<Astra.Server.Backup.ConfigDocs>();
        builder.Services.AddSingleton<Astra.Server.Backup.BackupService>();
        builder.Services.AddSingleton<Astra.Server.Backup.AutoBackupService>();
        builder.Services.AddSingleton<Astra.Server.Backup.RestoreService>();
        builder.Services.AddSingleton<Astra.Server.Backup.SyncService>();
        builder.Services.AddSingleton<Astra.Server.Backup.BackupAccess>();
        builder.Services.AddHostedService<Astra.Server.Backup.AutoBackupWorker>();
        builder.Services.AddHostedService<Astra.Server.Backup.SyncWorker>();
        builder.Services.AddHttpClient(Astra.Server.Backup.SyncTargets.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(120))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        builder.Services.AddHttpClient(WebDavBackupService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        builder.Services.AddSingleton<IModelProtocolResolver>(sp => sp.GetRequiredService<ProviderProbe>());
        builder.Services.AddSingleton<ModelSyncService>();
        builder.Services.AddSingleton<Astra.Core.Models.IProviderAccountStore>(database.Accounts);
        builder.Services.AddSingleton<SettingsService>();
        builder.Services.AddSingleton<ProxyTestService>();
        builder.Services.AddSingleton<PrivacyGuardService>();
        builder.Services.AddSingleton<SmartRoutingService>();
        // Built-in tools (linked update 34): search APIs, search on behalf of models, web fetch, the built-in MCP server.
        builder.Services.AddSingleton<Astra.Gateway.Tools.ToolsSettingsService>();
        builder.Services.AddSingleton<Astra.Gateway.Tools.SearchKeyRotation>();
        builder.Services.AddSingleton<Astra.Gateway.Tools.SearchService>();
        builder.Services.AddSingleton<Astra.Gateway.Tools.ISearchService>(sp => sp.GetRequiredService<Astra.Gateway.Tools.SearchService>());
        builder.Services.AddSingleton<Astra.Gateway.Tools.WebFetcher>();
        builder.Services.AddSingleton<Astra.Gateway.Tools.BuiltInTools>();
        builder.Services.AddSingleton<Astra.Gateway.Mcp.IMcpBuiltIn>(sp => sp.GetRequiredService<Astra.Gateway.Tools.BuiltInTools>());
        builder.Services.AddSingleton<Astra.Gateway.Tools.WebSearchBridge>();
        builder.Services.AddSingleton<ToolsService>();
        builder.Services.AddSingleton<EffectiveModelResolver>();
        builder.Services.AddSingleton<BodyStore>();
        builder.Services.AddSingleton<LiveRequestFeed>();
        builder.Services.AddSingleton<TokenUsageLedger>();
        builder.Services.AddSingleton<TokenLimiter>();
        builder.Services.AddSingleton<UsageWriter>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<UsageWriter>());
        builder.Services.AddHostedService<RetentionService>();
        builder.Services.AddSingleton<OAuthClient>();
        builder.Services.AddSingleton<SubscriptionTokenService>();
        builder.Services.AddSingleton<SubscriptionQuotaService>();
        builder.Services.AddSingleton<Astra.Providers.Cloud.GoogleAccessTokens>();
        builder.Services.AddSingleton<UpstreamAuthResolver>();
        builder.Services.AddSingleton<AccountScheduler>();
        builder.Services.AddSingleton<CopilotReasoningOpaqueCache>();
        builder.Services.AddSingleton<ProviderHealth>();
        builder.Services.AddSingleton<ProviderPoolScheduler>();
        builder.Services.AddSingleton<PoolRouting>();
        // Gateway (plan §6): codecs are registered by GatewayCodecs.Register; the pipeline picks them per protocol.
        GatewayCodecs.Register(builder.Services);
        builder.Services.AddSingleton<CodecRegistry>();
        builder.Services.AddSingleton<ClientRouting>();
        builder.Services.AddSingleton<GatewayRouter>();
        // Routing groups (`group/<slug>`, magpie parity): the in-memory scheduler and the router that plans a request over a group's members.
        builder.Services.AddSingleton<Astra.Gateway.Routing.GroupScheduler>();
        builder.Services.AddSingleton<Astra.Gateway.Routing.GroupRouter>(sp => new Astra.Gateway.Routing.GroupRouter(
            sp.GetRequiredService<AstraDatabase>(), sp.GetRequiredService<GatewayRouter>(), sp.GetRequiredService<UpstreamAuthResolver>(),
            sp.GetRequiredService<PoolRouting>(), sp.GetRequiredService<ProviderHealth>(), sp.GetRequiredService<Astra.Gateway.Routing.GroupScheduler>()));
        builder.Services.AddSingleton<GatewayHttpClients>();
        builder.Services.AddSingleton<Astra.Gateway.Tracing.TraceLinker>(_ => new Astra.Gateway.Tracing.TraceLinker());
        // Smart routing (plan §5): the routing judges (one per wire dialect) and the router that asks them.
        RoutingJudges.Register(builder.Services);
        builder.Services.AddSingleton<SmartRouter>();
        // The pipeline's host contracts (PipelineContracts.cs), answered by the SQLite-backed services above.
        builder.Services.AddSingleton<IGatewayRouter>(sp => sp.GetRequiredService<GatewayRouter>());
        builder.Services.AddSingleton<IUpstreamAuthResolver>(sp => sp.GetRequiredService<UpstreamAuthResolver>());
        builder.Services.AddSingleton<IEffectiveModelResolver>(sp => sp.GetRequiredService<EffectiveModelResolver>());
        builder.Services.AddSingleton<IGatewaySettings>(sp => sp.GetRequiredService<SettingsService>());
        builder.Services.AddSingleton<IRequestSink>(sp => new Astra.Server.PluginsV2.PluginEventSink(
            sp.GetRequiredService<UsageWriter>(), sp.GetRequiredService<Astra.Plugins.V2.PluginV2Host>()));
        builder.Services.AddSingleton<ISmartRouter>(sp => sp.GetRequiredService<SmartRouter>());
        // The Claude bridge (linked update 36): a Claude subscription account of kind claude_bridge is answered by the local claude program.
        builder.Services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<ClientEnvironment>();
            return new Astra.Gateway.ClaudeBridge.ClaudeCodeLocator(() => env.ToolSearchPath(),
                () => sp.GetRequiredService<IGatewaySettings>().Current.ClaudeBridge.BinaryPath, () => env.HomeDirectory);
        });
        builder.Services.AddSingleton(sp => new Astra.Gateway.ClaudeBridge.ClaudeBridgeService(sp.GetRequiredService<IGatewaySettings>(),
            sp.GetRequiredService<Astra.Gateway.ClaudeBridge.ClaudeCodeLocator>(), Astra.Server.Api.ClaudeBridgeHost.HelperCommand,
            sp.GetRequiredService<ILogger<Astra.Gateway.ClaudeBridge.ClaudeBridgeService>>()));
        builder.Services.AddSingleton<Astra.Gateway.ClaudeBridge.ClaudeBridgeHandler>();
        builder.Services.AddSingleton<ClaudeBridgeAdmin>();
        // Warm-up of 5-hour windows (linked update 36)
        builder.Services.AddSingleton<IWarmupSender, WarmupSender>();
        builder.Services.AddSingleton(sp => new WarmupService(sp.GetRequiredService<AstraDatabase>(), sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IWarmupSender>(), TimeProvider.System, sp.GetRequiredService<ILogger<WarmupService>>()));
        builder.Services.AddHostedService<WarmupWorker>();
        builder.Services.AddSingleton<GatewayPipeline>();
        builder.Services.AddSingleton<GatewayAuxiliary>();
        builder.Services.AddSingleton<PendingSubscriptionLogins>();
        // Balance / quota queries of API-key providers: built-in templates, the query service, and its worker.
        builder.Services.AddSingleton<QuotaTemplateCatalog>();
        builder.Services.AddSingleton<ProviderQuotaService>();
        builder.Services.AddSingleton<ProviderQuotaManager>();
        builder.Services.AddSingleton<SubscriptionQuotaSync>();
        // Alerts (plan: alerts-webhooks-token-limits §3): the engine is the IAlertSignals sink and a hosted sweep; the
        // dispatcher sends webhook deliveries.
        builder.Services.AddSingleton<WebhookDispatcher>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<WebhookDispatcher>());
        builder.Services.AddSingleton<AlertEngine>();
        builder.Services.AddSingleton<Astra.Core.Alerts.IAlertSignals>(sp => sp.GetRequiredService<AlertEngine>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<AlertEngine>());
        builder.Services.AddSingleton<AlertService>();
        builder.Services.AddHttpClient(WebhookDispatcher.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(10)))
            .RemoveAllLoggers();
        builder.Services.AddHttpClient(WebhookDispatcher.DirectHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(10),
            })
            .RemoveAllLoggers();
        builder.Services.AddHostedService<ProviderQuotaWorker>();
        // Plugins (magpie-compatible; .plan/plugins.md): the installed list, Bun, the vendored host files and installs.
        builder.Services.AddSingleton(sp => new PluginCatalog(database.Plugins, paths, o.Server.PluginsOff));
        builder.Services.AddSingleton(sp => new BunRuntime(paths,
            () => sp.GetRequiredService<IHttpClientFactory>().CreateClient(PluginService.HttpClientName)));
        builder.Services.AddSingleton(sp => new NpmTarballFetcher(
            () => sp.GetRequiredService<IHttpClientFactory>().CreateClient(PluginService.HttpClientName)));
        builder.Services.AddSingleton(sp => new HostAssets(paths));
        builder.Services.AddSingleton<PluginJobs>();
        builder.Services.AddSingleton(sp => new Astra.Plugins.Market.PluginMarket(paths,
            () => sp.GetRequiredService<IHttpClientFactory>().CreateClient(PluginService.HttpClientName),
            configuredUrl: () => sp.GetRequiredService<SettingsService>().Current.PluginMarketUrl));
        builder.Services.AddSingleton(sp => new PluginInstaller(
            sp.GetRequiredService<PluginCatalog>(), sp.GetRequiredService<BunRuntime>(), sp.GetRequiredService<NpmTarballFetcher>(),
            sp.GetRequiredService<Astra.Plugins.Market.PluginMarket>(),
            () => sp.GetRequiredService<ClientEnvironment>().ToolSearchPath()));
        builder.Services.AddSingleton(sp =>
        {
            var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Astra.Plugins");
            return new Astra.Plugins.Middleware.MiddlewareEngine(sp.GetRequiredService<PluginCatalog>(), (level, line) =>
                log.Log(level switch { "error" => LogLevel.Warning, "warn" => LogLevel.Warning, "debug" => LogLevel.Debug, _ => LogLevel.Information }, "{Line}", line))
            {
                // v2 hook sets run in the same chain; ir hook sets get the codecs' protocol-free view (design/plugin-v2 02 §3)
                V2Host = sp.GetRequiredService<Astra.Plugins.V2.PluginV2Host>(),
                Views = new Astra.Gateway.Plugins.GatewayHookViews(sp.GetRequiredService<CodecRegistry>()),
            };
        });
        // Plugins v2 (design/plugin-v2): the host (main contexts, view sessions, events, jobs) and its admin side.
        builder.Services.AddSingleton<Astra.Server.PluginsV2.PluginV2HostServices>(sp =>
        {
            var settings = sp.GetRequiredService<SettingsService>();
            return new Astra.Server.PluginsV2.PluginV2HostServices(
                database, sp.GetRequiredService<Astra.Core.Clients.ISecretProtector>(), sp.GetRequiredService<ILoggerFactory>())
            {
                Zone = () => Astra.Core.Tokens.UsagePeriods.Zone(settings.Current.UsageTimeZone),
                Language = () => settings.Current.Locale,
            };
        });
        builder.Services.AddSingleton(sp =>
        {
            var host = new Astra.Plugins.V2.PluginV2Host(sp.GetRequiredService<PluginCatalog>(),
                sp.GetRequiredService<Astra.Server.PluginsV2.PluginV2HostServices>());
            sp.GetRequiredService<SettingsService>().Changed += _ => host.Publish("settings.changed", null);
            // provider.changed / account.changed / alert.fired (design/plugin-v2 09 §4.1); they live as long as the host
            _ = new Astra.Server.PluginsV2.PluginDataEvents(database, host);
            sp.GetRequiredService<AlertEngine>().Fired += alert => host.Publish("alert.fired", alert);
            return host;
        });
        builder.Services.AddSingleton<Astra.Server.PluginsV2.PluginV2Service>();
        builder.Services.AddSingleton(sp =>
        {
            var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Astra.Plugins");
            return new Astra.Plugins.Agents.AgentPluginCatalog(sp.GetRequiredService<PluginCatalog>(), (level, line) =>
                log.Log(level == "warn" ? LogLevel.Warning : LogLevel.Information, "{Line}", line));
        });
        // v1 agent plugins plus the clients v2 plugins declare (design/plugin-v2 08 §3)
        builder.Services.AddSingleton<Astra.Core.Plugins.IAgentPluginCatalog>(sp => new Astra.Plugins.V2.V2AgentCatalog(
            sp.GetRequiredService<Astra.Plugins.Agents.AgentPluginCatalog>(), sp.GetRequiredService<Astra.Plugins.V2.PluginV2Host>()));
        builder.Services.AddSingleton<PluginService>();
        // Provider plugins: the Bun host (magpie's host.js), its providers, the gateway's transport to them, and the sync
        // that mirrors them into providers / models / accounts.
        builder.Services.AddSingleton(sp =>
        {
            var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Astra.Plugins.Host");
            return new Astra.Plugins.Host.PluginHost(sp.GetRequiredService<PluginCatalog>(), sp.GetRequiredService<BunRuntime>(),
                sp.GetRequiredService<HostAssets>(), paths, () => sp.GetRequiredService<ClientEnvironment>().ToolSearchPath(),
                (level, line) => log.Log(level is "error" or "warn" ? LogLevel.Warning : LogLevel.Information, "{Line}", line),
                new ModelsDevCatalog(paths, () => sp.GetRequiredService<IHttpClientFactory>().CreateClient(PluginService.HttpClientName)));
        });
        builder.Services.AddSingleton<Astra.Plugins.Host.PluginProviders>();
        builder.Services.AddSingleton(sp => new Astra.Plugins.Host.PluginFetchHandler(sp.GetRequiredService<Astra.Plugins.Host.PluginProviders>())
        {
            V2 = new Astra.Plugins.V2.V2ProviderTransport(sp.GetRequiredService<Astra.Plugins.V2.PluginV2Host>()),
        });
        builder.Services.AddSingleton<PluginProviderSync>();
        builder.Services.AddSingleton<PluginSignInService>();
        builder.Services.AddSingleton<PluginCheckinService>();
        builder.Services.AddSingleton<MagpieImportService>();
        builder.Services.AddHostedService<PluginCheckinWorker>();
        builder.Services.AddHostedService<PluginProviderWorker>();
        // v2 providers (design/plugin-v2 08 §2): their rows, their accounts, and the transport that asks the plugin's prepare
        builder.Services.AddSingleton<Astra.Server.PluginsV2.PluginV2ProviderSync>();
        builder.Services.AddHostedService<Astra.Server.PluginsV2.PluginV2ProviderWorker>();
        builder.Services.AddSingleton<UpdateCheckService>();
        builder.Services.AddSingleton<ContainerUpdater>();
        builder.Services.AddHostedService<UpdateCheckWorker>();
        builder.Services.AddHostedService<DatabaseWatchdog>();
        builder.Services.AddSingleton<RuntimeFile>();
        // Remote access (Cloudflare Tunnel): cloudflared, downloaded on first use, run and supervised as a child process.
        builder.Services.AddSingleton(sp => new Astra.Server.Tunnel.CloudflaredRuntime(paths,
            () => sp.GetRequiredService<IHttpClientFactory>().CreateClient(Astra.Server.Tunnel.CloudflaredRuntime.HttpClientName),
            settings: () => sp.GetRequiredService<SettingsService>().Current.Tunnel,
            findInstalled: () => sp.GetRequiredService<ClientEnvironment>().FindTool("cloudflared")));
        builder.Services.AddSingleton<Astra.Server.Tunnel.TunnelService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<Astra.Server.Tunnel.TunnelService>());
        // Starting at login (the entries `astra autostart` writes); tests swap the host for a fake home.
        builder.Services.AddSingleton(_ => Astra.Server.Autostart.AutostartHost.Real());
        builder.Services.AddSingleton<Astra.Server.Autostart.AutostartService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<Astra.Server.Autostart.AutostartService>());
        // Keeping the machine awake while gateway requests are in flight (AppSettings.PreventSleep, issue #14): the OS's
        // inhibitor, and the count KeepAwakeMiddleware keeps; stopping the host lets go. Tests swap the inhibitor for a fake.
        builder.Services.AddSingleton(sp => Astra.Server.Power.SleepInhibitors.ForThisMachine(
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("Astra.Server.Power")));
        builder.Services.AddSingleton(sp => new Astra.Server.Power.KeepAwakeService(
            () => sp.GetRequiredService<SettingsService>().Current.PreventSleep, sp.GetRequiredService<Astra.Server.Power.ISleepInhibitor>(),
            TimeProvider.System, Astra.Server.Power.KeepAwakeService.DefaultGrace,
            sp.GetRequiredService<ILogger<Astra.Server.Power.KeepAwakeService>>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<Astra.Server.Power.KeepAwakeService>());
        builder.Services.AddSingleton<AdminSessions>();
        builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        builder.Services.AddHttpClient();
        // 订阅登录（OAuthClient 用默认客户端）、额度、模型列表、更新检查都走系统代理；
        // NO_PROXY 里的地址（回环）自动豁免。
        builder.Services.ConfigureHttpClientDefaults(b =>
            b.ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15))));
        builder.Services.AddHttpClient(ProviderProbe.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(130))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        builder.Services.AddHttpClient(ModelSyncService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        builder.Services.AddHttpClient(SubscriptionQuotaService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        // Per-query deadlines come from settings.quota.timeout_sec (≤ 60 s); this is only the outer bound.
        builder.Services.AddHttpClient(ProviderQuotaService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(90))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        builder.Services.AddHttpClient(UpdateCheckService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        // The container updater is a neighbour on the Docker network: never through the outbound proxy, never redirected.
        builder.Services.AddHttpClient(ContainerUpdater.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(10),
            })
            .RemoveAllLoggers();
        builder.Services.AddHttpClient(ClientInstallService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        builder.Services.AddHttpClient(Astra.Server.Tunnel.CloudflaredRuntime.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(10))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        // npm tarballs and Bun itself (~40 MB): a long outer bound.
        builder.Services.AddHttpClient(PluginService.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(5))
            .ConfigurePrimaryHttpMessageHandler(() => SystemProxy.CreateHandler(TimeSpan.FromSeconds(15)))
            .RemoveAllLoggers();
        builder.Services.AddOpenApi();
        builder.Services.ConfigureHttpJsonOptions(j =>
        {
            j.SerializerOptions.PropertyNamingPolicy = Json.Api.PropertyNamingPolicy;
            j.SerializerOptions.DefaultIgnoreCondition = Json.Api.DefaultIgnoreCondition;
            j.SerializerOptions.Encoder = Json.Api.Encoder;
            // Source-generated metadata for endpoint payloads; unregistered types fall back to reflection.
            j.SerializerOptions.TypeInfoResolver = JsonContexts.Resolver;
        });
        // Per-IP limit of the token self-service views, which are reachable by whoever a key was shared with.
        builder.Services.AddRateLimiter(KeyInfoEndpoints.AddKeyInfoRateLimit);
        // Per-IP limit of password attempts (remote visitors are told apart by Cloudflare's address).
        builder.Services.AddRateLimiter(SystemEndpoints.AddLoginRateLimit);
        // Per-IP limit of join-link exchanges: a code is a 256-bit secret, so this only caps noise.
        builder.Services.AddRateLimiter(JoinEndpoints.AddJoinRateLimit);
        builder.Services.AddCors(c => c.AddDefaultPolicy(p => p
            .WithOrigins(SecurityMiddleware.DesktopOrigin)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials()));

        o.ConfigureBuilder?.Invoke(builder);

        var app = builder.Build();
        app.Services.GetRequiredService<SettingsService>().LoadAsync().GetAwaiter().GetResult();
        app.Services.GetRequiredService<PrivacyGuardService>().LoadAsync().GetAwaiter().GetResult();
        app.Services.GetRequiredService<SmartRoutingService>().LoadAsync().GetAwaiter().GetResult();
        app.Services.GetRequiredService<Astra.Gateway.Tools.ToolsSettingsService>().LoadAsync().GetAwaiter().GetResult();
        Astra.Gateway.Mcp.McpBuiltIn.EnsureAsync(app.Services.GetRequiredService<AstraDatabase>()).GetAwaiter().GetResult();
        // Tokens: the 0006 migration inserts the default token without a key; generate it before the gateway serves.
        app.Services.GetRequiredService<TokenService>().EnsureDefaultAsync().GetAwaiter().GetResult();

        app.UseCors();
        app.UseMiddleware<SecurityMiddleware>();
        // The Responses WebSocket (GET /v1/responses): after the security middleware, so its Host and origin rules judge the upgrade.
        app.UseWebSockets();
        app.UseRateLimiter();
        app.UseMiddleware<Astra.Server.Power.KeepAwakeMiddleware>();
        if (app.Environment.WebRootPath is not null)
        {
            app.UseDefaultFiles();
            // Hashed bundles are immutable; everything else (index.html) must revalidate so upgrades show up immediately.
            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = c => c.Context.Response.Headers.CacheControl =
                    c.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
            });
        }

        app.MapOpenApi("/api/openapi.json");
        app.MapSystemEndpoints();
        app.MapModelEndpoints();
        app.MapModelSyncEndpoints();
        app.MapRequestEndpoints();
        app.MapTraceEndpoints();
        app.MapClientEndpoints();
        app.MapClientMcpEndpoints();
        app.MapLibraryEndpoints();
        app.MapResourceLibraryEndpoints();
        app.MapClaudeDirectEndpoints();
        app.MapTokenEndpoints();
        app.MapJoinEndpoints();
        app.MapMcpEndpoints();
        app.MapClaudeBridgeEndpoints();
        app.MapLocalMcpEndpoints();
        app.MapProfileEndpoints();
        app.MapMcpGatewayEndpoints();
        app.MapConnectEndpoints();
        app.MapProviderEndpoints();
        app.MapPrivacyEndpoints();
        app.MapSmartRoutingEndpoints();
        app.MapToolsEndpoints();
        app.MapRoutingGroupEndpoints();
        app.MapSubscriptionEndpoints();
        app.MapUpdateEndpoints();
        app.MapPluginEndpoints();
        Astra.Server.PluginsV2.PluginV2Endpoints.MapPluginV2Endpoints(app);
        app.MapGatewayEndpoints();
        // The Ollama face (/ollama/api/*): a gateway path beside /v1, not under the admin API's /api.
        app.MapOllamaEndpoints();
        app.MapKeyInfoEndpoints();
        app.MapAlertEndpoints();
        app.MapTunnelEndpoints();
        app.MapAutostartEndpoints();
        app.MapWebDavBackupEndpoints();
        app.MapBackupEndpoints();

        // SPA fallback for everything that is not an API / gateway route.
        app.MapFallback(async ctx =>
        {
            var p = ctx.Request.Path;
            var index = app.Environment.WebRootPath is { } root ? Path.Combine(root, "index.html") : null;
            if (p.StartsWithSegments("/api") || p.StartsWithSegments("/v1") || p.StartsWithSegments("/v1beta") || index is null || !File.Exists(index))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                await ctx.Response.WriteAsJsonAsync(new ErrorOnlyDto($"Not found: {ctx.Request.Method} {p}"), Api.ApiJson.Info<ErrorOnlyDto>());
                return;
            }
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            await ctx.Response.SendFileAsync(index);
        });

        if (o.WriteRuntimeFile)
        {
            var runtime = app.Services.GetRequiredService<RuntimeFile>();
            app.Lifetime.ApplicationStarted.Register(() => runtime.Write(server));
            app.Lifetime.ApplicationStopped.Register(runtime.Delete);
        }

        return app;
    }
}
