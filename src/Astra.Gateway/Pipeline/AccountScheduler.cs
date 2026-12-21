using Astra.Core.Models;
using Astra.Core.Routing;

namespace Astra.Gateway.Pipeline;

/// <summary>
/// Spreads requests over a subscription provider's accounts (switch mode <see cref="SwitchModes.Balanced"/>, plan §5.4)
/// and keeps one conversation on one account.
/// <para>
/// A new conversation goes to the usable account with the fewest requests in flight, then the fewest assigned in the
/// last <see cref="Window"/>, then the lowest <see cref="ProviderAccount.SortOrder"/>. A conversation that carries a sticky
/// key (<see cref="StickyKeys"/>) is bound to the account it got and returns there while that account stays usable;
/// otherwise it is re-bound to a fresh pick. Bindings idle out after <see cref="BindingTtl"/>.
/// </para>
/// <para>State is in memory only: a restart loses the bindings, which costs one upstream cache miss, nothing more.</para>
/// </summary>
public sealed class AccountScheduler(TimeProvider? timeProvider = null)
{
    /// <summary>How long an unused binding survives.</summary>
    public static readonly TimeSpan BindingTtl = TimeSpan.FromHours(1);

    /// <summary>Look-back of the "recently assigned" tie-breaker.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>Upper bound of the binding table; the least recently used bindings go first.</summary>
    public const int MaxBindings = 10_000;

    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _inflight = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _recent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Binding> _bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _imageInflight = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _imageLastSeq = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _imageWeights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _imageCooldowns = new(StringComparer.Ordinal);
    private long _imageSeq;
    private DateTimeOffset _nextSweep;

    private sealed class Binding(string accountId, DateTimeOffset lastUsed)
    {
        public string AccountId { get; set; } = accountId;
        public DateTimeOffset LastUsed { get; set; } = lastUsed;

        /// <summary>What the conversation's last answer read from and wrote to the provider's prompt cache; null until one reported.</summary>
        public long? CachedTokens { get; set; }
    }

    /// <summary>One request's hold on an account; disposing releases its in-flight slot (idempotent).</summary>
    public sealed class Lease(AccountScheduler owner, string accountId, string? reason = null, bool images = false) : IDisposable
    {
        private int _released;

        public string AccountId { get; } = accountId;

        /// <summary>Why this account stood first (<see cref="RankReasons"/>; <c>astra.account.pick</c> on the attempt span); null for the plain least-busy pick.</summary>
        public string? Reason { get; } = reason;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) owner.Release(AccountId, images);
        }
    }

    /// <summary>
    /// Picks the account for one request and takes an in-flight slot on it. Accounts in <paramref name="exclude"/>
    /// (already tried by this request) are skipped. Null when no account is usable — the caller then falls back to
    /// <see cref="SubscriptionSupport.SelectAccount"/>, which still hands out an expired account for a clear error.
    /// </summary>
    /// <param name="mode">
    /// A quota-aware switch mode (<see cref="QuotaModes"/>: smart, pace, usage) orders the new conversation's candidates by what the
    /// accounts have left (<see cref="QuotaRanking"/>; missing quota degrades to the failover order) and lets a bound conversation
    /// move once the provider's prompt cache is no longer worth keeping (<see cref="ConversationStays"/>). Any other value is
    /// balanced scheduling (least in flight).
    /// </param>
    public Lease? Pick(
        string providerId, IReadOnlyList<ProviderAccount> accounts, string? stickyKey,
        IReadOnlyCollection<string>? exclude = null, string? mode = null)
    {
        var now = _clock.GetUtcNow();
        var candidates = accounts
            .Where(a => SubscriptionSupport.IsUsable(a, now) && exclude?.Contains(a.Id) != true)
            .ToList();
        if (candidates.Count == 0) return null;

        lock (_gate)
        {
            var bindingKey = stickyKey is null ? null : providerId + "\n" + stickyKey;
            Binding? binding = null;
            if (bindingKey is not null)
            {
                SweepBindings(now);
                // A binding idle past its TTL is dead even when the periodic sweep has not reached it yet.
                if (_bindings.TryGetValue(bindingKey, out binding) && now - binding.LastUsed > BindingTtl)
                {
                    _bindings.Remove(bindingKey);
                    binding = null;
                }
            }

            var quotaMode = QuotaModes.IsQuotaAware(mode);
            var bound = binding is null ? null : candidates.FirstOrDefault(a => a.Id == binding.AccountId);
            if (bound is not null && quotaMode)
            {
                // Quota-aware modes keep a conversation on its account only while its cache is worth it and the account has room.
                var standing = QuotaStanding.Of(bound, now);
                var entry = new StayEntry(binding!.LastUsed, binding.CachedTokens, null);
                if (!ConversationStays.Holds(Stays.Auto, entry, now, null, spent: standing.Known && standing.Band == 2)) bound = null;
            }
            string? reason = bound is null ? null : RankReasons.Affinity;
            ProviderAccount chosen;
            if (bound is null && quotaMode)
            {
                var ranked = QuotaRanking.Rank(mode!, candidates.Select((a, i) =>
                    new RankInput(a.Id, QuotaStanding.Of(a, now), RecentCount(a.Id, now) / (double)a.KeyWeight, i)).ToList(), now);
                chosen = candidates.First(a => a.Id == ranked[0].Key);
                reason = ranked[0].Reason;
            }
            else chosen = bound
                         ?? candidates
                             // Load per weight: API keys carry a weight (ProviderAccount.KeyWeight, 1 for every other account),
                             // so a weight-3 key takes about three times the traffic of a weight-1 one (weighting per magpie, MIT).
                             .OrderBy(a => _inflight.GetValueOrDefault(a.Id) / (double)a.KeyWeight)
                             .ThenBy(a => RecentCount(a.Id, now) / (double)a.KeyWeight)
                             .ThenBy(a => a.SortOrder)
                             .ThenBy(a => a.CreatedAt)
                             .ThenBy(a => a.Id, StringComparer.Ordinal)
                             .First();

            if (bindingKey is not null)
            {
                if (binding is null) _bindings[bindingKey] = new Binding(chosen.Id, now);
                else
                {
                    if (binding.AccountId != chosen.Id) binding.CachedTokens = null;
                    binding.AccountId = chosen.Id;
                    binding.LastUsed = now;
                }
            }

            _inflight[chosen.Id] = _inflight.GetValueOrDefault(chosen.Id) + 1;
            if (!_recent.TryGetValue(chosen.Id, out var queue))
                _recent[chosen.Id] = queue = new Queue<DateTimeOffset>();
            queue.Enqueue(now);
            // Pruned here too: the pick only counts (and prunes) on a tie, so a sticky or single-account provider would
            // otherwise keep every assignment for the life of the process.
            RecentCount(chosen.Id, now);
            return new Lease(this, chosen.Id, reason);
        }
    }

    /// <summary>
    /// Picks the account for one Images API request (<c>/v1/images/generations</c>, <c>/v1/images/edits</c>) by spreading
    /// calls evenly across every usable account: fewest image requests in flight (per weight), then strict LRU rotation
    /// (or smooth weighted round-robin for weighted key pools), isolated from chat traffic, chat quota snapshots, and the
    /// short 5-minute window so per-account image allowances are spent evenly over time.
    /// </summary>
    public Lease? PickForImages(
        string providerId, IReadOnlyList<ProviderAccount> accounts,
        IReadOnlyCollection<string>? exclude = null)
    {
        var now = _clock.GetUtcNow();
        var usable = accounts
            .Where(a => SubscriptionSupport.IsUsable(a, now) && exclude?.Contains(a.Id) != true)
            .ToList();
        if (usable.Count == 0) return null;

        lock (_gate)
        {
            var candidates = usable.Where(a => !IsImageCoolingLocked(a.Id, now)).ToList();
            ProviderAccount chosen;
            string reason;
            if (candidates.Count == 0)
            {
                // Every usable account is cooling on images: try the one whose image cooldown lifts soonest.
                chosen = usable
                    .OrderBy(a => _imageCooldowns.GetValueOrDefault(a.Id, DateTimeOffset.MinValue))
                    .ThenBy(a => _imageInflight.GetValueOrDefault(a.Id) / (double)a.KeyWeight)
                    .ThenBy(a => _imageLastSeq.GetValueOrDefault(a.Id))
                    .ThenBy(a => a.SortOrder)
                    .ThenBy(a => a.CreatedAt)
                    .ThenBy(a => a.Id, StringComparer.Ordinal)
                    .First();
                reason = usable.Count == 1 ? RankReasons.OnlyOne : RankReasons.Rotate;
            }
            else if (candidates.Count == 1)
            {
                chosen = candidates[0];
                reason = RankReasons.OnlyOne;
            }
            else if (candidates.Any(a => a.KeyWeight > 1))
            {
                var minLoad = candidates.Min(a => _imageInflight.GetValueOrDefault(a.Id) / (double)a.KeyWeight);
                var tier = candidates
                    .Where(a => Math.Abs(_imageInflight.GetValueOrDefault(a.Id) / (double)a.KeyWeight - minLoad) < 1e-9)
                    .OrderBy(a => a.SortOrder)
                    .ThenBy(a => a.CreatedAt)
                    .ThenBy(a => a.Id, StringComparer.Ordinal)
                    .ToList();
                chosen = PickWeightedImageLocked(providerId, tier);
                reason = RankReasons.Weight;
            }
            else
            {
                chosen = candidates
                    .OrderBy(a => _imageInflight.GetValueOrDefault(a.Id))
                    .ThenBy(a => _imageLastSeq.GetValueOrDefault(a.Id))
                    .ThenBy(a => a.SortOrder)
                    .ThenBy(a => a.CreatedAt)
                    .ThenBy(a => a.Id, StringComparer.Ordinal)
                    .First();
                reason = RankReasons.Rotate;
            }

            _imageLastSeq[chosen.Id] = ++_imageSeq;
            _imageInflight[chosen.Id] = _imageInflight.GetValueOrDefault(chosen.Id) + 1;
            return new Lease(this, chosen.Id, reason, images: true);
        }
    }

    /// <summary>Puts an account on image-only cooldown after an Images API 429, leaving its chat traffic untouched.</summary>
    public void CooldownImages(string accountId, DateTimeOffset until)
    {
        lock (_gate)
        {
            if (!_imageCooldowns.TryGetValue(accountId, out var existing) || until > existing)
                _imageCooldowns[accountId] = until;
        }
    }

    /// <summary>Clears an account's image-only cooldown (e.g. a probe succeeded before it elapsed).</summary>
    public void ClearImageCooldown(string accountId)
    {
        lock (_gate) _imageCooldowns.Remove(accountId);
    }

    /// <summary>Whether any usable account outside <paramref name="exclude"/> is free of image cooldown right now.</summary>
    public bool HasImageCandidate(IReadOnlyList<ProviderAccount> accounts, IReadOnlyCollection<string>? exclude = null)
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            return accounts.Any(a =>
                SubscriptionSupport.IsUsable(a, now)
                && exclude?.Contains(a.Id) != true
                && !IsImageCoolingLocked(a.Id, now));
        }
    }

    /// <summary>Image requests currently in flight on the account (diagnostics / tests).</summary>
    public int ImageInFlight(string accountId)
    {
        lock (_gate) return _imageInflight.GetValueOrDefault(accountId);
    }

    /// <summary>Whether the account is currently in image-only cooldown (diagnostics / tests).</summary>
    public bool IsImageCooling(string accountId)
    {
        var now = _clock.GetUtcNow();
        lock (_gate) return IsImageCoolingLocked(accountId, now);
    }

    /// <summary>
    /// Records what a finished request read from and wrote to the provider's prompt cache, so a quota-aware pick can tell whether the
    /// conversation's cache is still worth keeping. A conversation without a binding is ignored.
    /// </summary>
    public void NoteCache(string providerId, string stickyKey, long cachedTokens)
    {
        lock (_gate)
        {
            if (!_bindings.TryGetValue(providerId + "\n" + stickyKey, out var binding)) return;
            binding.CachedTokens = cachedTokens;
            binding.LastUsed = _clock.GetUtcNow();
        }
    }

    /// <summary>Requests currently in flight on the account (diagnostics / tests).</summary>
    public int InFlight(string accountId)
    {
        lock (_gate) return _inflight.GetValueOrDefault(accountId);
    }

    /// <summary>Assignments the account still keeps for the recent-use tie-break, as stored (diagnostics / tests).</summary>
    public int RecentKept(string accountId)
    {
        lock (_gate) return _recent.TryGetValue(accountId, out var queue) ? queue.Count : 0;
    }

    /// <summary>The account a sticky key is bound to right now, if any (diagnostics / tests).</summary>
    public string? BoundAccount(string providerId, string stickyKey)
    {
        lock (_gate) return _bindings.TryGetValue(providerId + "\n" + stickyKey, out var b) ? b.AccountId : null;
    }

    private void Release(string accountId, bool images)
    {
        lock (_gate)
        {
            var map = images ? _imageInflight : _inflight;
            var left = map.GetValueOrDefault(accountId) - 1;
            if (left > 0) map[accountId] = left;
            else map.Remove(accountId);
        }
    }

    private bool IsImageCoolingLocked(string accountId, DateTimeOffset now)
    {
        if (!_imageCooldowns.TryGetValue(accountId, out var until)) return false;
        if (until > now) return true;
        _imageCooldowns.Remove(accountId);
        return false;
    }

    private ProviderAccount PickWeightedImageLocked(string providerId, List<ProviderAccount> tier)
    {
        if (tier.Count == 1) return tier[0];
        if (!_imageWeights.TryGetValue(providerId, out var state))
            _imageWeights[providerId] = state = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var stale in state.Keys.Where(k => tier.All(a => a.Id != k)).ToList()) state.Remove(stale);
        var total = tier.Sum(a => a.KeyWeight);
        var best = tier[0];
        var bestWeight = int.MinValue;
        var current = new int[tier.Count];
        for (var i = 0; i < tier.Count; i++)
        {
            var account = tier[i];
            current[i] = state.GetValueOrDefault(account.Id) + account.KeyWeight;
            if (current[i] > bestWeight)
            {
                bestWeight = current[i];
                best = account;
            }
        }
        for (var i = 0; i < tier.Count; i++)
            state[tier[i].Id] = ReferenceEquals(tier[i], best) ? current[i] - total : current[i];
        return best;
    }

    /// <summary>Assignments within <see cref="Window"/>; prunes older entries. Call under the lock.</summary>
    private int RecentCount(string accountId, DateTimeOffset now)
    {
        if (!_recent.TryGetValue(accountId, out var queue)) return 0;
        while (queue.Count > 0 && now - queue.Peek() > Window) queue.Dequeue();
        return queue.Count;
    }

    /// <summary>Drops idle bindings and, past <see cref="MaxBindings"/>, the least recently used. Call under the lock.</summary>
    private void SweepBindings(DateTimeOffset now)
    {
        if (_bindings.Count == 0) return;
        // The idle scan is linear, so it runs at most once per interval.
        if (now >= _nextSweep)
        {
            _nextSweep = now + SweepInterval;
            List<string>? stale = null;
            foreach (var (key, binding) in _bindings)
                if (now - binding.LastUsed > BindingTtl) (stale ??= []).Add(key);
            if (stale is not null)
                foreach (var key in stale) _bindings.Remove(key);
        }

        if (_bindings.Count < MaxBindings) return;
        foreach (var key in _bindings.OrderBy(kv => kv.Value.LastUsed).Take(_bindings.Count - MaxBindings + 1).Select(kv => kv.Key).ToList())
            _bindings.Remove(key);
    }
}
