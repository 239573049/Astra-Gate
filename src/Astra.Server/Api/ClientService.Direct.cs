using System.Text.Json.Nodes;
using Astra.Clients.Adapters;
using Astra.Clients.Config;
using Astra.Core;
using Astra.Core.Clients;
using Astra.Core.Models;
using Astra.Gateway.Pipeline;

namespace Astra.Server.Api;

/// <summary>
/// Direct-provider mode helpers (GitHub issue #64): eligibility checks, direct credential resolution,
/// direct <see cref="EnableContext"/> construction, and preview secret redaction.
/// </summary>
public sealed partial class ClientService
{
    private sealed record ResolvedDirect(DirectResolution.Supported Support, string AuthScheme, string Secret, string MaskedSecret, string? AccountId);

    private async Task<ResolvedDirect> ResolveDirectAsync(string kind, Provider provider, string? accountId, CancellationToken ct)
    {
        var (secret, resolvedAccountId) = await ResolveDirectSecretAsync(kind, provider, accountId, ct);
        var resolution = ClientDirectSupport.Resolve(kind, provider, secret is not null);
        return resolution switch
        {
            DirectResolution.Supported supported => new ResolvedDirect(
                supported,
                provider.AuthScheme,
                secret ?? ClientDirectSupport.NoAuthPlaceholderKey,
                MaskDirectSecret(secret ?? ClientDirectSupport.NoAuthPlaceholderKey, provider.AuthScheme),
                resolvedAccountId),
            DirectResolution.Unsupported unsupported => throw new AdminApiException(
                409,
                unsupported.Message,
                new DirectUnsupportedDetailsDto(unsupported.Reason, provider.Id, provider.Name)),
        };
    }

    private async Task<ResolvedDirect?> TryResolveDirectAsync(string kind, Provider provider, string? accountId, CancellationToken ct)
    {
        if (!provider.Enabled) return null;
        var (secret, resolvedAccountId) = await ResolveDirectSecretAsync(kind, provider, accountId, ct);
        if (ClientDirectSupport.Resolve(kind, provider, secret is not null) is not DirectResolution.Supported supported)
            return null;
        var effectiveSecret = secret ?? ClientDirectSupport.NoAuthPlaceholderKey;
        return new ResolvedDirect(supported, provider.AuthScheme, effectiveSecret, MaskDirectSecret(effectiveSecret, provider.AuthScheme), resolvedAccountId);
    }

    /// <summary>
    /// Decrypts the static credential a client needs to call <paramref name="provider"/> directly. Returns null when
    /// the provider has no usable key (or its key pool has no enabled key serving a compatible protocol).
    /// </summary>
    private async Task<(string? Secret, string? AccountId)> ResolveDirectSecretAsync(
        string kind, Provider provider, string? accountId, CancellationToken ct)
    {
        if (provider.AuthScheme == AuthSchemes.None) return (ClientDirectSupport.NoAuthPlaceholderKey, null);
        if (!AuthSchemes.IsStaticKey(provider.AuthScheme)) return (null, null);

        if (provider.KeyPool)
        {
            var protocols = ClientProtocols.For(kind);
            var keyAccounts = (await db.Accounts.ListAsync(provider.Id, ct))
                .Where(a => a.Kind == AccountKinds.ApiKey && a.Enabled && a.AccessTokenEnc is not null)
                .ToList();
            bool ServesClient(ProviderAccount a) =>
                a.KeyProtocol is not { } only || (protocols.Contains(only) && provider.EndpointFor(only) is not null);

            ProviderAccount? chosen = null;
            if (!string.IsNullOrEmpty(accountId))
                chosen = keyAccounts.FirstOrDefault(a => a.Id == accountId && ServesClient(a));
            chosen ??= keyAccounts.FirstOrDefault(a => a.IsCurrent && ServesClient(a))
                ?? keyAccounts.FirstOrDefault(ServesClient);
            if (chosen?.AccessTokenEnc is not null)
                return (UnprotectOrNull(chosen.AccessTokenEnc), chosen.Id);
        }

        return (UnprotectOrNull(provider.ApiKeyEnc), null);
    }

    private string? UnprotectOrNull(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return null;
        try
        {
            var plain = secrets.Unprotect(protectedValue);
            return string.IsNullOrEmpty(plain) ? null : plain;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private async Task<EnableContext> DirectContextAsync(
        string kind, Provider provider, DirectResolution.Supported direct, string key, ClientRecord record, CancellationToken ct)
    {
        var extras = Json.Deserialize<JsonObject>(record.ExtraJson) ?? new JsonObject();
        ClientConnectionModes.Set(extras, ClientConnectionModes.Direct);
        if (_registry.Get(kind) is PluginClientAdapter plugin)
            extras[PluginExtrasKey] = JsonNode.Parse(Json.Serialize(plugin.Agent));

        var directModels = await routing.ListDirectModelsAsync(provider, ct: ct);
        if (ClientKinds.HasModelList(kind))
        {
            var list = new JsonObject();
            var shortlist = ModelShortlist.Of(extras);
            foreach (var (id, _, pm, effective) in directModels)
            {
                if (!ModelShortlist.Allows(shortlist, id)) continue;
                var entry = new JsonObject { ["id"] = id, ["name"] = effective.DisplayName };
                if (effective.ContextWindow is { } context) entry["contextWindow"] = context;
                if (effective.MaxOutputTokens is { } maxOut) entry["maxOutputTokens"] = maxOut;
                if (effective.Capabilities.Vision is { } vision) entry["vision"] = vision;
                if (effective.Capabilities.Reasoning is { } reasoning) entry["reasoning"] = reasoning;
                if (effective.Capabilities.Pdf is { } pdf) entry["pdf"] = pdf;
                var protocols = GatewayRouter.PassthroughProtocols(provider, pm.UpstreamProtocols)
                    .Where(direct.Endpoints.ContainsKey)
                    .ToList();
                if (protocols.Count > 0) entry["protocols"] = new JsonArray([.. protocols.Select(p => (JsonNode)p.ToId())]);
                list[id] = entry;
            }
            extras["models"] = list;
        }

        if (_registry.Get(kind) is IClientProtocolChoices choices && choices.ChangedProtocolChoices() is { Count: > 0 } changed)
        {
            if (extras[ClientProtocols.ExtrasKey] is not JsonObject overrides)
                extras[ClientProtocols.ExtrasKey] = overrides = new JsonObject();
            foreach (var (model, protocol) in changed)
                if (direct.Endpoints.ContainsKey(protocol)) overrides[model] = protocol.ToId();
        }

        HashSet<string>? without1M = null;
        if (kind == ClientKinds.ClaudeCode && ClientOptions.GetBool(extras, ClientOptions.Context1M))
        {
            without1M = [];
            foreach (var (id, _, _, effective) in directModels)
                if (effective.ContextWindow is { } window && window < 1_000_000) without1M.Add(id);
        }

        return new EnableContext
        {
            GatewayBaseUrl = server.GatewayBaseUrl,
            LocalKey = key,
            Model = record.SelectedModel,
            Extras = extras,
            ModelsWithoutContext1M = without1M,
            Direct = new DirectConnection
            {
                ProviderId = provider.Id,
                ProviderName = provider.Name,
                AuthScheme = provider.AuthScheme,
                PrimaryProtocol = direct.PrimaryProtocol,
                Endpoints = direct.Endpoints,
            },
        };
    }

    /// <summary>
    /// Builds the <see cref="EnableContext"/> for a client's stored state (gateway or direct mode), or null when the
    /// client's backing token/provider is currently unusable.
    /// </summary>
    private async Task<EnableContext?> TryBuildStoredContextAsync(
        string kind, ClientRecord record, IReadOnlyList<ClientBinding> bindings, CancellationToken ct)
    {
        if (ClientConnectionModes.Of(record.ExtraJson) == ClientConnectionModes.Direct)
        {
            if (bindings.Count == 0) return null;
            var primary = bindings[0];
            if (await db.Providers.GetAsync(primary.ProviderId, ct) is not { Enabled: true } provider) return null;
            if (await TryResolveDirectAsync(kind, provider, primary.AccountId, ct) is not { } resolved) return null;
            return await DirectContextAsync(kind, provider, resolved.Support, resolved.Secret, record, ct);
        }

        var targets = await routing.TargetsAsync(bindings, ct);
        if (targets.Count == 0) return null;
        if (await ClientKeyAsync(record, ct) is not { } key) return null;
        return await ContextAsync(kind, targets, record, key, ct);
    }

    /// <summary>
    /// Collects the plaintext secret currently on disk if this client is enabled in direct mode, so previews never echo
    /// the old direct provider API key in <c>before</c> or unified diffs.
    /// </summary>
    private async Task<List<(string Secret, string Masked)>> CollectPreviewSecretsToRedactAsync(
        string kind, ClientRecord record, IReadOnlyList<ClientBinding> bindings, ResolvedDirect? targetDirect, CancellationToken ct)
    {
        var list = new List<(string Secret, string Masked)>();
        void Add(string? secret, string? masked, string authScheme)
        {
            if (authScheme == AuthSchemes.None || string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(masked)) return;
            if (secret.Length < 4 || string.Equals(secret, masked, StringComparison.Ordinal)) return;
            if (list.All(x => !string.Equals(x.Secret, secret, StringComparison.Ordinal))) list.Add((secret, masked));
        }

        if (targetDirect is not null)
            Add(targetDirect.Secret, targetDirect.MaskedSecret, targetDirect.AuthScheme);

        if (record.Enabled && ClientConnectionModes.Of(record.ExtraJson) == ClientConnectionModes.Direct && bindings.Count > 0)
        {
            var currentBinding = bindings[0];
            if (await db.Providers.GetAsync(currentBinding.ProviderId, ct) is { } currentProvider)
            {
                var (secret, _) = await ResolveDirectSecretAsync(kind, currentProvider, currentBinding.AccountId, ct);
                if (secret is not null)
                    Add(secret, MaskDirectSecret(secret, currentProvider.AuthScheme), currentProvider.AuthScheme);
            }
        }
        return list;
    }

    private static ClientPreviewDto BuildPreviewDto(
        ConfigChangePlan plan, List<string> warnings, IReadOnlyList<(string Secret, string Masked)> redact) =>
        new(
            plan.Changes.Select(c => new ConfigChangeDto(
                c.File,
                c.Format.ToString().ToLowerInvariant(),
                c.KeyPath,
                RedactText(c.Before, redact),
                RedactText(c.After, redact))).ToList(),
            plan.Diffs.Select(d => new FileDiffDto(d.File, RedactText(d.UnifiedDiff, redact)!)).ToList(),
            warnings);

    private static string? RedactText(string? text, IReadOnlyList<(string Secret, string Masked)> redact)
    {
        if (string.IsNullOrEmpty(text) || redact.Count == 0) return text;
        var result = text;
        foreach (var (secret, masked) in redact)
            result = result.Replace(secret, masked, StringComparison.Ordinal);
        return result;
    }

    internal static string MaskDirectSecret(string secret, string authScheme)
    {
        if (authScheme == AuthSchemes.None) return ClientDirectSupport.NoAuthPlaceholderKey;
        return CloudSecrets.Mask(authScheme, secret)
            ?? (secret.Length >= 12 ? secret[..3] + "…" + secret[^4..] : "••••");
    }

    private static DirectConnection? CloneDirect(DirectConnection? direct) => direct is null ? null : new DirectConnection
    {
        ProviderId = direct.ProviderId,
        ProviderName = direct.ProviderName,
        AuthScheme = direct.AuthScheme,
        PrimaryProtocol = direct.PrimaryProtocol,
        Endpoints = new Dictionary<ApiProtocol, string>(direct.Endpoints),
    };

    private static bool SameDirect(DirectConnection? a, DirectConnection? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.ProviderId != b.ProviderId || a.AuthScheme != b.AuthScheme || a.PrimaryProtocol != b.PrimaryProtocol
            || a.Endpoints.Count != b.Endpoints.Count)
            return false;
        foreach (var (k, v) in a.Endpoints)
            if (!b.Endpoints.TryGetValue(k, out var other) || !string.Equals(v, other, StringComparison.Ordinal))
                return false;
        return true;
    }
}
