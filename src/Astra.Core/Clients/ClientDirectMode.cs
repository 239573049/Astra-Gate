using System.Text.Json.Nodes;
using Astra.Core.Models;

namespace Astra.Core.Clients;

/// <summary>
/// How a managed client connects: through Astra's local gateway (<see cref="Gateway"/>) or directly to one configured
/// Astra provider (<see cref="Direct"/>). Stored in <c>clients.extra_json</c> under <see cref="ExtrasKey"/> (only when
/// <see cref="Direct"/>; omitted in gateway mode so existing rows and profiles stay unchanged).
/// </summary>
public static class ClientConnectionModes
{
    public const string Gateway = "gateway";
    public const string Direct = "direct";
    public const string ExtrasKey = "connectionMode";

    /// <summary>Reads the connection mode from serialized <c>clients.extra_json</c>; defaults to <see cref="Gateway"/>.</summary>
    public static string Of(string? extraJson) => Of(Json.Deserialize<JsonObject>(extraJson));

    /// <summary>Reads the connection mode from an extras object; defaults to <see cref="Gateway"/>.</summary>
    public static string Of(JsonObject? extras) =>
        extras?[ExtrasKey] is JsonValue v && v.TryGetValue<string>(out var mode) && string.Equals(mode, Direct, StringComparison.Ordinal)
            ? Direct
            : Gateway;

    /// <summary>Writes the connection mode into <paramref name="extras"/> (removed for <see cref="Gateway"/>).</summary>
    public static void Set(JsonObject extras, string mode)
    {
        if (string.Equals(mode, Direct, StringComparison.Ordinal)) extras[ExtrasKey] = Direct;
        else extras.Remove(ExtrasKey);
    }

    public static bool IsValid(string? mode) => mode is Gateway or Direct;
}

/// <summary>Machine-readable reason codes why a client/provider pair cannot use direct-provider mode.</summary>
public static class DirectRejectReasons
{
    public const string ClientRequiresGateway = "client_requires_gateway";
    public const string ClientNoApiKey = "client_no_api_key";
    public const string AuthOAuthSubscription = "auth_oauth_subscription";
    public const string AuthPlugin = "auth_plugin";
    public const string AuthAwsSigV4 = "auth_aws_sigv4";
    public const string AuthGcpServiceAccount = "auth_gcp_service_account";
    public const string AuthApiKeyHeader = "auth_api_key_header";
    public const string MissingApiKey = "missing_api_key";
    public const string FullUrlUnsupported = "full_url_unsupported";
    public const string AuthProtocolMismatch = "auth_protocol_mismatch";
    public const string ProtocolIncompatible = "protocol_incompatible";
}

/// <summary>Outcome of evaluating whether a client can connect directly to a configured provider.</summary>
public closed record DirectResolution
{
    /// <summary>Direct mode is supported using <see cref="Endpoints"/> (primary: <see cref="PrimaryProtocol"/>).</summary>
    public sealed record Supported(
        ApiProtocol PrimaryProtocol,
        IReadOnlyDictionary<ApiProtocol, string> Endpoints,
        IReadOnlyList<string> Warnings) : DirectResolution;

    /// <summary>Direct mode is not supported for this client/provider combination.</summary>
    public sealed record Unsupported(string Reason, string Message) : DirectResolution;
}

/// <summary>
/// Eligibility, protocol matching and URL normalization for direct-provider mode (GitHub issue #64).
/// Shared by the server (<c>ClientService</c>), client adapters (<c>EnableContext</c>) and the Avalonia desktop client.
/// </summary>
public static class ClientDirectSupport
{
    /// <summary>Placeholder key written when a provider has <see cref="AuthSchemes.None"/> (local servers like Ollama).</summary>
    public const string NoAuthPlaceholderKey = "none";

    private static readonly HashSet<string> KeylessClients = [with(StringComparer.Ordinal),
        ClientKinds.Zed, ClientKinds.Fx, ClientKinds.Ante, ClientKinds.CommandCode,
        ClientKinds.CraftAgents, ClientKinds.Empryo, ClientKinds.Obsidian, ClientKinds.OpenBot,
    ];

    private static readonly HashSet<string> SingleBaseUrlClients = [with(StringComparer.Ordinal),
        ClientKinds.OpenCode, ClientKinds.MiMoCode, ClientKinds.DevEcoCode, ClientKinds.OpenChamber,
        ClientKinds.NextCoWork, ClientKinds.KimiCode, ClientKinds.Zed, ClientKinds.GrokBuild,
        ClientKinds.HermesAgent, ClientKinds.TKCode,
    ];

    /// <summary>Whether this client kind can ever use direct-provider mode.</summary>
    public static bool SupportsClient(string kind) => kind != ClientKinds.ClaudeDesktop;

    /// <summary>Whether this client never writes an API key into its configuration file.</summary>
    public static bool IsKeylessClient(string kind) => KeylessClients.Contains(kind);

    /// <summary>Whether a multi-protocol client writes a single shared base URL for all its models.</summary>
    public static bool IsSingleBaseUrlClient(string kind) => SingleBaseUrlClients.Contains(kind);

    /// <summary>Whether <paramref name="authScheme"/> can be sent directly by a client speaking <paramref name="protocol"/>.</summary>
    public static bool IsAuthCompatible(string authScheme, ApiProtocol protocol) => protocol switch
    {
        ApiProtocol.OpenAIChat or ApiProtocol.OpenAIResponses => authScheme is AuthSchemes.Bearer or AuthSchemes.None,
        ApiProtocol.Anthropic => authScheme is AuthSchemes.Bearer or AuthSchemes.XApiKey or AuthSchemes.None,
        ApiProtocol.Gemini => authScheme is AuthSchemes.XGoogApiKey or AuthSchemes.QueryKey or AuthSchemes.None,
        _ => false,
    };

    /// <summary>
    /// Evaluates whether <paramref name="clientKind"/> can connect directly to <paramref name="provider"/> and returns
    /// the matched direct endpoint URLs or a clear rejection reason.
    /// </summary>
    public static DirectResolution Resolve(string clientKind, Provider provider, bool hasUsableKey) =>
        Resolve(clientKind, provider.Name, provider.AuthScheme, hasUsableKey, provider.Endpoints,
            provider.PreferredUpstreamProtocols, provider.ExtraHeaders.Count > 0,
            !string.IsNullOrWhiteSpace(provider.HttpProxy), provider.ModelMap().Count > 0);

    /// <summary>DTO-friendly overload of <see cref="Resolve(string, Provider, bool)"/>.</summary>
    public static DirectResolution Resolve(
        string clientKind,
        string providerName,
        string authScheme,
        bool hasUsableKey,
        IReadOnlyList<ProviderEndpoint> endpoints,
        IReadOnlyList<ApiProtocol> preferredProtocols,
        bool hasExtraHeaders = false,
        bool hasHttpProxy = false,
        bool hasModelMap = false)
    {
        if (!SupportsClient(clientKind))
            return new DirectResolution.Unsupported(DirectRejectReasons.ClientRequiresGateway,
                "Claude Desktop relies on Astra gateway role mapping and only supports Astra Gateway mode.");

        switch (authScheme)
        {
            case AuthSchemes.OAuthSubscription:
                return new DirectResolution.Unsupported(DirectRejectReasons.AuthOAuthSubscription,
                    $"Provider \"{providerName}\" uses OAuth subscription authentication, which requires Astra gateway to manage token refresh and headers.");
            case AuthSchemes.Plugin:
                return new DirectResolution.Unsupported(DirectRejectReasons.AuthPlugin,
                    $"Provider \"{providerName}\" is served by a plugin and requires Astra gateway.");
            case AuthSchemes.AwsSigV4:
                return new DirectResolution.Unsupported(DirectRejectReasons.AuthAwsSigV4,
                    $"Provider \"{providerName}\" uses AWS SigV4 request signing and requires Astra gateway.");
            case AuthSchemes.GcpServiceAccount:
                return new DirectResolution.Unsupported(DirectRejectReasons.AuthGcpServiceAccount,
                    $"Provider \"{providerName}\" uses a Google service account and requires Astra gateway.");
            case AuthSchemes.ApiKeyHeader:
                return new DirectResolution.Unsupported(DirectRejectReasons.AuthApiKeyHeader,
                    $"Provider \"{providerName}\" uses Azure api-key header authentication, which is not supported in direct mode.");
        }

        if (IsKeylessClient(clientKind) && authScheme != AuthSchemes.None)
            return new DirectResolution.Unsupported(DirectRejectReasons.ClientNoApiKey,
                "This client does not store API keys in its config file; direct mode only works with providers that require no authentication.");

        if (authScheme != AuthSchemes.None && !hasUsableKey)
            return new DirectResolution.Unsupported(DirectRejectReasons.MissingApiKey,
                $"Provider \"{providerName}\" has no usable API key configured for direct mode.");

        var clientProtocols = ClientProtocols.For(clientKind);
        var matchedByProtocol = new List<ProviderEndpoint>();
        foreach (var ep in endpoints)
            if (clientProtocols.Contains(ep.Protocol) && IsHttpUrl(ep.BaseUrl))
                matchedByProtocol.Add(ep);

        if (matchedByProtocol.Count == 0)
        {
            var expected = string.Join(", ", clientProtocols.Select(p => p.ToId()));
            var actual = endpoints.Count == 0 ? "none" : string.Join(", ", endpoints.Select(e => e.Protocol.ToId()).Distinct());
            return new DirectResolution.Unsupported(DirectRejectReasons.ProtocolIncompatible,
                $"Provider \"{providerName}\" has no compatible endpoint for this client (client supports: {expected}; provider has: {actual}).");
        }

        var nonFull = matchedByProtocol.Where(e => !e.FullUrl).ToList();
        if (nonFull.Count == 0)
            return new DirectResolution.Unsupported(DirectRejectReasons.FullUrlUnsupported,
                $"Provider \"{providerName}\" only defines full-URL endpoints, which cannot be written as client base URLs in direct mode.");

        var authMatched = nonFull.Where(e => IsAuthCompatible(authScheme, e.Protocol)).ToList();
        if (authMatched.Count == 0)
            return new DirectResolution.Unsupported(DirectRejectReasons.AuthProtocolMismatch,
                $"Provider \"{providerName}\" uses auth scheme \"{authScheme}\", which this client cannot send directly for its protocol.");

        // Order: provider's preferred upstream protocols first, then the client's protocol order (default first), then any remaining.
        var ordered = new List<ProviderEndpoint>();
        void AddProtocol(ApiProtocol p)
        {
            if (ordered.Any(e => e.Protocol == p)) return;
            if (authMatched.FirstOrDefault(e => e.Protocol == p) is { } found) ordered.Add(found);
        }
        foreach (var p in preferredProtocols) AddProtocol(p);
        foreach (var p in clientProtocols) AddProtocol(p);
        foreach (var ep in authMatched) AddProtocol(ep.Protocol);

        var primary = ordered[0].Protocol;
        var resolved = new Dictionary<ApiProtocol, string>();
        if (IsSingleBaseUrlClient(clientKind))
        {
            var primaryBase = BaseUrlFor(primary, ordered[0].BaseUrl);
            resolved[primary] = ordered[0].BaseUrl.Trim().TrimEnd('/');
            foreach (var ep in ordered.Skip(1))
            {
                if (string.Equals(BaseUrlFor(ep.Protocol, ep.BaseUrl), primaryBase, StringComparison.OrdinalIgnoreCase))
                    resolved[ep.Protocol] = ep.BaseUrl.Trim().TrimEnd('/');
            }
        }
        else
        {
            foreach (var ep in ordered)
                resolved[ep.Protocol] = ep.BaseUrl.Trim().TrimEnd('/');
        }

        var warnings = new List<string>();
        var skipped = new List<string>();
        if (hasExtraHeaders) skipped.Add("custom headers");
        if (hasHttpProxy) skipped.Add("provider proxy");
        if (hasModelMap) skipped.Add("model mappings");
        if (skipped.Count > 0)
            warnings.Add($"Direct mode bypasses Astra gateway: this provider's {string.Join(", ", skipped)} will not be applied.");

        return new DirectResolution.Supported(primary, resolved, warnings);
    }

    /// <summary>Versioned base URL for a protocol in direct mode (ensures Anthropic <c>/v1</c> when the SDK appends <c>/messages</c>).</summary>
    public static string BaseUrlFor(ApiProtocol protocol, string endpointBaseUrl)
    {
        var trimmed = endpointBaseUrl.Trim().TrimEnd('/');
        return protocol == ApiProtocol.Anthropic ? EnsureAnthropicV1(trimmed) : trimmed;
    }

    /// <summary>SDK root URL for a protocol in direct mode (strips trailing <c>/v1</c> or <c>/v1beta</c> when the SDK appends it).</summary>
    public static string RootUrlFor(ApiProtocol protocol, string endpointBaseUrl)
    {
        var trimmed = endpointBaseUrl.Trim().TrimEnd('/');
        return protocol switch
        {
            ApiProtocol.Gemini => StripTrailingSegment(trimmed, "/v1beta"),
            _ => StripTrailingSegment(trimmed, "/v1"),
        };
    }

    /// <summary>Ensures an Anthropic base URL ends with <c>/v1</c> for SDKs that append <c>/messages</c>.</summary>
    public static string EnsureAnthropicV1(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        return trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + "/v1";
    }

    /// <summary>Removes <paramref name="segment"/> (e.g. <c>"/v1"</c> or <c>"/v1beta"</c>) if it is the trailing path segment.</summary>
    public static string StripTrailingSegment(string baseUrl, string segment)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        return trimmed.EndsWith(segment, StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^segment.Length].TrimEnd('/')
            : trimmed;
    }

    private static bool IsHttpUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}
