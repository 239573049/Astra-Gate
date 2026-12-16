using Astra.Core.Clients;
using Astra.Core.Models;
using Astra.Core.Routing;
using Astra.Data;

namespace Astra.Gateway.Pipeline;

/// <summary>One provider a request can go to, with the subscription account pinned for it (null = the provider's default).</summary>
public sealed record RouteTarget(Provider Provider, string? AccountId);

/// <summary>
/// A model id a client can use through its bindings: the id it asks for (<paramref name="Id"/>), the target that serves
/// it, and the provider model it reaches — the same model, or the one <see cref="Provider.ModelMap"/> maps it to.
/// </summary>
public sealed record RoutableModel(string Id, RouteTarget Target, ProviderModel Model, EffectiveModel Effective);

/// <summary>
/// Multi-provider routing over a client's ordered bindings (<see cref="ClientBinding.Priority"/>, drag order in the UI).
/// A request goes to the first usable provider that serves the requested model id — as one of its enabled models
/// (exact id match, no alias or system-model matching), or through its model mapping onto one of its enabled models —
/// else to the primary. A provider without a model and without a mapping for the id is skipped. The model list a client
/// sees (<c>/v1/models</c>, the list written into its config) is the union in the same order, de-duplicated by id.
/// </summary>
public sealed class ClientRouting(AstraDatabase db, EffectiveModelResolver models)
{
    /// <summary>Whether requests can be sent to the provider at all: enabled, with at least one endpoint.</summary>
    public static bool IsUsable(Provider provider) => provider.Enabled && provider.Endpoints.Count > 0;

    /// <summary>The usable providers of <paramref name="bindings"/>, in binding order; missing or unusable ones are skipped.</summary>
    public async Task<List<RouteTarget>> TargetsAsync(IReadOnlyList<ClientBinding> bindings, CancellationToken ct = default)
    {
        var result = new List<RouteTarget>();
        foreach (var binding in bindings)
            if (await db.Providers.GetAsync(binding.ProviderId, ct) is { } provider && IsUsable(provider))
                result.Add(new RouteTarget(provider, binding.AccountId));
        return result;
    }

    /// <summary>
    /// The first target that serves <paramref name="modelId"/> (after its model mapping) as an enabled model and
    /// accepts this caller (a Claude-Code-only subscription is skipped for other callers); null when none matches.
    /// </summary>
    public async Task<RouteTarget?> MatchAsync(IReadOnlyList<RouteTarget> targets, string modelId, bool isClaudeCode, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(modelId)) return null;
        foreach (var target in targets)
            if (await ServesAsync(target, modelId, isClaudeCode, ct)) return target;
        return null;
    }

    /// <summary>Every target that <see cref="MatchAsync"/> would accept, in target order (provider pools, issue #2).</summary>
    public async Task<List<RouteTarget>> MatchAllAsync(IReadOnlyList<RouteTarget> targets, string modelId, bool isClaudeCode, CancellationToken ct = default)
    {
        var result = new List<RouteTarget>();
        if (string.IsNullOrEmpty(modelId)) return result;
        foreach (var target in targets)
            if (await ServesAsync(target, modelId, isClaudeCode, ct)) result.Add(target);
        return result;
    }

    private async Task<bool> ServesAsync(RouteTarget target, string modelId, bool isClaudeCode, CancellationToken ct)
    {
        if (!isClaudeCode && SubscriptionSupport.ClientPolicyOf(target.Provider) == ClientPolicies.ClaudeCodeOnly) return false;
        var upstream = target.Provider.MapModel(modelId);
        if (await db.Providers.GetModelAsync(target.Provider.Id, upstream, ct) is not { Enabled: true } pm) return false;
        return (await models.ResolveAsync(target.Provider, pm, ct)).Enabled;
    }

    /// <summary>
    /// Model ids usable across <paramref name="targets"/>, in binding order: per provider its enabled models (in its
    /// model order), then its mapped ids whose target is one of those models. An id offered by several providers is
    /// listed once, for the first of them — the one <see cref="MatchAsync"/> picks. With a <paramref name="qualifier"/> (issue
    /// #21) every provider lists its own ids, each carrying the provider's alias, so nothing is merged and nothing is shadowed;
    /// a <see cref="ModelQualifier.SharedOnly"/> qualifier tags only the ids two or more providers serve and lists the rest bare.
    /// </summary>
    public async Task<List<RoutableModel>> ListModelsAsync(IReadOnlyList<RouteTarget> targets, ModelQualifier? qualifier = null, CancellationToken ct = default)
    {
        // Every (id, target) pair in listing order; the id is what the client asks for, before any qualification.
        var offered = new List<RoutableModel>();
        foreach (var target in targets)
        {
            var map = target.Provider.ModelMap();
            var enabled = new Dictionary<string, (ProviderModel Model, EffectiveModel Effective)>(StringComparer.Ordinal);
            foreach (var pm in await db.Providers.ListModelsAsync(target.Provider.Id, ct))
            {
                var effective = await models.ResolveAsync(target.Provider, pm, ct);
                if (effective.Enabled) enabled[pm.ModelId] = (pm, effective);
            }
            // A provider model whose id is itself mapped elsewhere is reached under that id only through the mapping.
            foreach (var (id, (pm, effective)) in enabled)
                if (!map.ContainsKey(id)) offered.Add(new RoutableModel(id, target, pm, effective));
            foreach (var (alias, upstream) in map)
                if (enabled.TryGetValue(upstream, out var hit)) offered.Add(new RoutableModel(alias, target, hit.Model, hit.Effective));
        }

        // Shared-only: which ids more than one provider serves.
        HashSet<string>? shared = null;
        if (qualifier is { SharedOnly: true })
            shared = offered.GroupBy(m => m.Id, StringComparer.Ordinal)
                .Where(g => g.Select(m => m.Target.Provider.Id).Distinct(StringComparer.Ordinal).Skip(1).Any())
                .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<RoutableModel>();
        foreach (var m in offered)
        {
            var listed = qualifier is null || (shared is not null && !shared.Contains(m.Id)) ? m.Id : qualifier.Qualify(m.Id, m.Target.Provider);
            if (seen.Add(listed)) result.Add(m with { Id = listed });
        }
        return result;
    }

    /// <summary>
    /// Raw enabled models of one provider for direct-provider mode: no model-map aliases and no provider-qualified names,
    /// because the client sends model ids directly to this provider without Astra's gateway.
    /// </summary>
    public async Task<List<RoutableModel>> ListDirectModelsAsync(Provider provider, string? accountId = null, CancellationToken ct = default)
    {
        var target = new RouteTarget(provider, accountId);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<RoutableModel>();
        foreach (var pm in await db.Providers.ListModelsAsync(provider.Id, ct))
        {
            var effective = await models.ResolveAsync(provider, pm, ct);
            if (effective.Enabled && seen.Add(pm.ModelId))
                result.Add(new RoutableModel(pm.ModelId, target, pm, effective));
        }
        return result;
    }
}
