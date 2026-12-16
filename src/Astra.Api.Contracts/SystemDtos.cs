using System.Text.Json.Nodes;
using Astra.Core;

namespace Astra.Api.Contracts;

/// <summary>Body of <c>GET /api/health</c>.</summary>
public sealed record StatusDto(string Status);

/// <summary>Body of <c>GET /api/version</c>: the server build and the admin API protocol version.</summary>
public sealed record VersionDto(string Version, string ApiVersion);

/// <summary>
/// Payload of /api/update/status, /api/update/check and /api/update/apply (the UI caches it under one key).
/// <paramref name="ContainerUpdater"/>: a Docker deployment with an updater beside it (ASTRA_UPDATER_URL), so the server can
/// install an update itself; <paramref name="AutoApply"/> is the setting that does so on its own; <paramref name="ApplyVersion"/>,
/// <paramref name="ApplyRequestedAt"/> and <paramref name="ApplyError"/> describe the last request to the updater
/// (<c>updater-unreachable</c>, <c>updater-unauthorized</c>, <c>updater-http-&lt;status&gt;</c>).
/// </summary>
public sealed record UpdateStatusDto(
    string Current, string? Available, DateTimeOffset? LastCheckAt, string? Notes, string? Error,
    string Channel, bool AutoCheck, bool FeedConfigured,
    bool ContainerUpdater = false, bool AutoApply = true, string? ApplyVersion = null, DateTimeOffset? ApplyRequestedAt = null,
    string? ApplyError = null);

/// <summary>Error body of the admin API and the gateway: <c>{ "error", "details"? }</c>. <c>Details</c> is object-typed and written by its runtime type, so every details shape is a named record registered in <see cref="ContractsJsonContext"/> (an anonymous object has no generated metadata under Native AOT).</summary>
public sealed record ErrorBody(string Error, object? Details = null);

/// <summary><c>details</c> of an error caused by an upstream HTTP status.</summary>
public sealed record UpstreamStatusDetailsDto(int HttpStatus);

/// <summary><c>details</c> of a refusal because clients are still bound.</summary>
public sealed record BoundClientsDetailsDto(IReadOnlyList<string> BoundClients);

/// <summary>
/// <c>details</c> of a refusal because the provider a client would use is switched off: which one, and whether it is off
/// because the plugin it comes from is (a plugin provider stays out of service until its plugin is back).
/// </summary>
public sealed record DisabledProviderDetailsDto(string ProviderId, string ProviderName, bool PluginOff);

/// <summary><c>details</c> of a refusal when a client/provider pair cannot use direct-provider mode.</summary>
public sealed record DirectUnsupportedDetailsDto(string Reason, string? ProviderId, string? ProviderName);

/// <summary>The plain <c>{ "error" }</c> envelope shared by several endpoints.</summary>
public sealed record ErrorOnlyDto(string Error);

/// <summary><c>{ "error", "status" }</c> envelope.</summary>
public sealed record ErrorStatusDto(string Error, string Status);

/// <summary><c>{ "error", "needsVerification" }</c> envelope.</summary>
public sealed record ErrorVerificationDto(string Error, bool NeedsVerification);

/// <summary><c>{ "removed" }</c> envelope of a delete.</summary>
public sealed record RemovedDto(bool Removed);

/// <summary>Kinds whose client configs were re-applied.</summary>
public sealed record ReappliedDto(IReadOnlyList<string> Updated);

/// <summary><c>{ "signedIn" }</c> envelope of the login endpoints.</summary>
public sealed record SignedInDto(bool SignedIn);

/// <param name="Required">Whether this request needs a signed-in session (not from this machine: from the network, or through a tunnel).</param>
/// <param name="Remote">Whether this request came through Cloudflare (a tunnel) rather than from this machine or network.</param>
/// <param name="AdminBlocked">Remote, and the tunnel settings keep the admin UI local: signing in would not help.</param>
/// <summary>Body of <c>GET /api/auth/status</c>.</summary>
public sealed record AuthStatusDto(bool Required, bool SignedIn, bool Remote = false, bool AdminBlocked = false);

/// <summary>Body of <c>POST /api/auth/login</c>.</summary>
public sealed record LoginRequest(string Password);

/// <summary>Body of <c>POST /api/auth/password</c>.</summary>
public sealed record SetPasswordRequest(string Password);

/// <summary>
/// The listen address. <paramref name="Host"/> is what this process is bound to and <paramref name="ConfiguredHost"/>
/// what config.json asks for at the next start (they differ until a restart); with <paramref name="HostFromEnvironment"/>
/// ASTRA_HOST decides and config.json does not apply. <paramref name="NetworkUrls"/> are the base URLs other machines
/// can use while listening beyond loopback (one per network interface for a wildcard host).
/// </summary>
public sealed record ListenDto(string Host, int Port, string ConfiguredHost, bool HostFromEnvironment, bool PasswordSet, List<string> NetworkUrls);

/// <summary>Body of <c>PUT /api/server/listen</c>.</summary>
public sealed record ListenRequest(string Host);

/// <param name="Supported">False in a container, on Linux without systemd, or where Astra has no login entry.</param>
/// <param name="Enabled">An entry starts the server at login (written here or by <c>astra autostart enable</c>).</param>
/// <param name="Mechanism">launchd | systemd | registry | none.</param>
/// <param name="Unsupported">container | no-systemd | platform; null when supported.</param>
/// <param name="Location">Where the entry lives (plist, unit file, Run key value, or the CLI's old scheduled task).</param>
/// <param name="Program">The program the entry starts, when it can be read back.</param>
/// <param name="CanChange">The caller is on this machine: only it may add or remove the entry.</param>
public sealed record AutostartDto(
    bool Supported, bool Enabled, string Mechanism, string? Unsupported, string? Location, string? Program, bool CanChange);

/// <summary>Body of <c>PUT /api/server/autostart</c>.</summary>
public sealed record AutostartRequest(bool Enabled);

/// <param name="Supported">False inside a container (cloudflared runs as a sidecar there).</param>
/// <param name="Enabled">Whether remote access is switched on (and comes back after a restart).</param>
/// <param name="State">off | downloading | starting | connected | reconnecting.</param>
/// <param name="PublicUrl">The address remote clients use (the quick tunnel's once known, a named tunnel's hostname).</param>
/// <param name="OriginUrl">What a named tunnel's public hostname must point at in the Cloudflare dashboard.</param>
/// <param name="Checks">What starting needs; <see cref="TunnelChecksDto.Blocker"/> says why it cannot start now.</param>
public sealed record TunnelStatusDto(
    bool Supported, bool Enabled, string State, string? PublicUrl, string? Error, DateTimeOffset? ConnectedAt,
    string Mode, string? Hostname, bool HasToken, bool AllowAdmin, string OriginUrl,
    CloudflaredStatus Cloudflared, TunnelDownloadDto Download, TunnelChecksDto Checks, List<string> Log);

/// <param name="PasswordSet">An admin password exists (needed only when the admin UI is opened remotely).</param>
/// <param name="Blocker">Why the tunnel cannot start with the current settings; null when it can.</param>
public sealed record TunnelChecksDto(bool PasswordSet, string? Blocker);

/// <param name="DownloadSource">auto | github | astra | custom.</param>
/// <param name="DownloadBaseUrl">The custom source's base ({base}/{version}/{asset}); used with DownloadSource "custom".</param>
/// <param name="CloudflaredPath">An installed cloudflared to run; "" goes back to the downloaded one.</param>
public sealed record TunnelDownloadDto(string DownloadSource, string? DownloadBaseUrl, string? CloudflaredPath);

/// <summary>Partial update; a null field is left as it is. <c>Token</c> is write-only and "" clears it.</summary>
public sealed record TunnelConfigRequest(string? Mode, string? Hostname, string? Token, bool? AllowAdmin,
    string? DownloadSource = null, string? DownloadBaseUrl = null, string? CloudflaredPath = null);

/// <summary>A cloudflared found on PATH (POST /api/tunnel/cloudflared/detect); nothing is saved.</summary>
public sealed record DetectedCloudflaredDto(string? Path, string? Version);

/// <summary>cloudflared as the remote access page shows it.</summary>
/// <param name="Path">The cloudflared in use, null when none is at hand yet.</param>
/// <param name="Version">Its version: the pinned one for the downloaded copy, what an installed one reports (null if it doesn't).</param>
/// <param name="Downloading">Whether it is being downloaded now.</param>
/// <param name="Progress">0–1 while downloading with a known size.</param>
/// <param name="Error">Why the last download failed (every source tried, "host: reason; …").</param>
/// <param name="Asset">This machine's release asset; null when cloudflared has none.</param>
/// <param name="Source">The host being downloaded from right now.</param>
/// <param name="Installed">Whether <see cref="Path"/> is the user's own cloudflared rather than the downloaded copy.</param>
/// <param name="FromEnvironment">Whether ASTRA_CLOUDFLARED chose it (the setting then has no effect).</param>
public sealed record CloudflaredStatus(string? Path, string? Version, bool Downloading, double? Progress, string? Error, string? Asset,
    string? Source, bool Installed, bool FromEnvironment);

/// <summary>Admin API payload: settings.</summary>
public sealed record SettingsDto(
    string Locale, bool DebugBodies, int BodyRetentionDays, int? RequestRetentionDays, EffortBudgets EffortBudgets,
    int StreamIdleTimeoutSec, string UpdateChannel, bool UpdateAutoCheck,
    int Port, string Host, string DataDir, string GatewayBaseUrl, int QuotaAutoIntervalMinutes, int SubscriptionQuotaIntervalMinutes,
    string ProxyMode, string? ProxyUrl, string? ProxyUsername, bool HasProxyPassword, string? ProxyBypass,
    bool RequireGatewayKey, string? PluginMarketUrl, string PluginMarketDefaultUrl, string? UsageTimeZone,
    string EffectiveUsageTimeZone, string RequestCompression, bool TraceContent = false, bool PreventSleep = false,
    bool ProviderQualifiedModels = false, string ModelProviderSeparator = "@", List<string>? HiddenNav = null,
    string ModelQualifyScope = "shared", bool ClientProviderFailover = true, int MaxRequestBodyMb = 64,
    bool StripStaleReasoning = true, string DisplayCurrency = "USD", Dictionary<string, string>? CurrencyRates = null);

/// <summary>
/// Body of <c>POST /api/settings/proxy/test</c>. Null proxy fields mean the saved settings; a non-null password replaces
/// the saved one for this test only and is never echoed back. <paramref name="UseSavedPassword"/> can be false while
/// clearing a credential in the form. <paramref name="Target"/> is the http(s) URL the connectivity probe calls.
/// </summary>
public sealed record ProxyTestRequest(string? Mode = null, string? Url = null, string? Username = null, string? Password = null,
    bool? UseSavedPassword = null, string? Bypass = null, string? Target = null);

/// <summary>
/// Result of <c>POST /api/settings/proxy/test</c>. <paramref name="Source"/> is custom / environment / system / direct,
/// <paramref name="Proxy"/> is credential-free, <paramref name="Bypassed"/> means this target stays direct although a
/// proxy exists, <paramref name="LatencyMs"/> measures the target probe only (not the egress-IP lookup), and
/// <paramref name="EgressIp"/> is the public address seen through the same proxy path when it can be learned.
/// </summary>
public sealed record ProxyTestResultDto(bool Success, string Mode, string Source, string? Proxy, bool Bypassed,
    string Target, int? StatusCode, long LatencyMs, string? ErrorStage, string? Error, string? EgressIp);

/// <summary>
/// <c>POST /api/connect/join</c> body: connect this machine to a unified gateway (a company's Astra server) as a provider. Either a
/// one-time <paramref name="Token"/> from a join link or the employee's own <paramref name="Key"/>; the key never leaves the server.
/// </summary>
/// <param name="GatewayUrl">The gateway's address.</param>
/// <param name="Token">The link's one-time code, exchanged for the key by this server.</param>
/// <param name="Key">The employee's API key, when there is no link.</param>
public sealed record ConnectJoinRequest(string GatewayUrl, string? Token = null, string? Key = null);

/// <summary>Result of joining a unified gateway: the provider that now holds its key, and what the key can call.</summary>
/// <param name="ProviderId">The local provider "unified gateway".</param>
/// <param name="TokenName">The employee token's name on the gateway.</param>
/// <param name="GatewayUrl">The normalised gateway address.</param>
/// <param name="Models">Model ids the key can call.</param>
/// <param name="Insecure">The address is plain http to a non-loopback host.</param>
public sealed record ConnectJoinResultDto(string ProviderId, string TokenName, string GatewayUrl, List<string> Models, bool Insecure);

/// <summary><c>GET /api/connect/status</c>: whether a unified gateway is connected, which clients use it, and the key's limits.</summary>
/// <param name="Clients">Client kinds whose bindings include the gateway provider.</param>
/// <param name="KeyInfo">The gateway's <c>/v1/astra/key</c> answer (limits and usage); null when it cannot be reached.</param>
/// <param name="Error">Why <paramref name="KeyInfo"/> is missing.</param>
public sealed record ConnectStatusDto(bool Connected, string? ProviderId, string? GatewayUrl, string? TokenName, List<string> Clients,
    JsonObject? KeyInfo, string? Error);

/// <summary><c>POST /api/connect/apply</c> body: client kinds to send through the unified gateway.</summary>
public sealed record ConnectApplyRequest(List<string> Clients);

/// <summary>One client's outcome of <c>POST /api/connect/apply</c>.</summary>
public sealed record ConnectClientResultDto(string Kind, bool Ok, string? Error);

/// <summary>Result of <c>POST /api/connect/apply</c>.</summary>
public sealed record ConnectApplyResultDto(List<ConnectClientResultDto> Results);

/// <summary>Result of <c>POST /api/connect/leave</c>: clients that stopped using the gateway, and those that had nothing else and were disabled.</summary>
public sealed record ConnectLeaveResultDto(List<string> Unbound, List<string> Disabled);
