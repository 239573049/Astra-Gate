using Astra.Core.Models;
using Astra.Gateway.Pipeline;

namespace Astra.Gateway.Tests;

public class AccountSchedulerTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static ProviderAccount Account(string id, int order, Action<ProviderAccount>? tweak = null)
    {
        var account = new ProviderAccount { Id = id, ProviderId = "p", DisplayName = id, SortOrder = order, Status = AccountStatus.Active };
        tweak?.Invoke(account);
        return account;
    }

    private static List<ProviderAccount> Three() => [Account("a", 0), Account("b", 1), Account("c", 2)];

    [Fact]
    public void Recent_Assignments_Older_Than_The_Window_Are_Dropped_With_A_Single_Account()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        // One account: the pick never reaches the recent-use tie-break that used to be the only pruning.
        List<ProviderAccount> accounts = [Account("a", 0)];
        for (var i = 0; i < 100; i++)
        {
            scheduler.Pick("p", accounts, null)!.Dispose();
            clock.Now += TimeSpan.FromMinutes(1);
        }
        Assert.Equal(6, scheduler.RecentKept("a"));
    }

    [Fact]
    public void A_Heavier_Key_Takes_Proportionally_More_Of_The_New_Conversations()
    {
        var scheduler = new AccountScheduler(new Clock());
        List<ProviderAccount> keys =
        [
            Account("light", 0), Account("heavy", 1, a => a.Extra["weight"] = 3),
        ];
        var picked = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            using var lease = scheduler.Pick("p", keys, null)!;
            picked.Add(lease.AccountId);
        }
        Assert.Equal(2, picked.Count(id => id == "light"));
        Assert.Equal(6, picked.Count(id => id == "heavy"));
    }

    [Fact]
    public void A_Key_Weight_And_Protocol_Come_From_Extra_And_Are_Clamped()
    {
        var plain = Account("plain", 0);
        Assert.Equal(1, plain.KeyWeight);
        Assert.Null(plain.KeyProtocol);
        Assert.True(plain.KeyServes(Astra.Core.ApiProtocol.Gemini));

        var tuned = Account("tuned", 0, a =>
        {
            a.Extra["weight"] = 99999;
            a.Extra["protocol"] = "anthropic";
        });
        Assert.Equal(ProviderAccount.MaxKeyWeight, tuned.KeyWeight);
        Assert.True(tuned.KeyServes(Astra.Core.ApiProtocol.Anthropic));
        Assert.False(tuned.KeyServes(Astra.Core.ApiProtocol.OpenAIChat));
    }

    [Fact]
    public void Least_In_Flight_Wins_Then_Least_Recent_Then_Order()
    {
        var scheduler = new AccountScheduler(new Clock());
        var accounts = Three();

        // Nothing in flight, nothing recent: sort order decides.
        using var first = scheduler.Pick("p", accounts, null)!;
        Assert.Equal("a", first.AccountId);
        // a is busy: b, then c.
        using var second = scheduler.Pick("p", accounts, null)!;
        using var third = scheduler.Pick("p", accounts, null)!;
        Assert.Equal(["b", "c"], [second.AccountId, third.AccountId]);

        // Everyone busy once: ties fall to the least recently assigned, then order → a again.
        using var fourth = scheduler.Pick("p", accounts, null)!;
        Assert.Equal("a", fourth.AccountId);
        Assert.Equal(2, scheduler.InFlight("a"));

        // Release b: it is now the least busy.
        second.Dispose();
        second.Dispose(); // idempotent
        Assert.Equal(0, scheduler.InFlight("b"));
        using var fifth = scheduler.Pick("p", accounts, null)!;
        Assert.Equal("b", fifth.AccountId);
    }

    [Fact]
    public void Sequential_Requests_Rotate_Through_Recent_Assignments()
    {
        var scheduler = new AccountScheduler(new Clock());
        var accounts = Three();
        var picked = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            using var lease = scheduler.Pick("p", accounts, null)!; // released straight away: only "recent" differs
            picked.Add(lease.AccountId);
        }
        Assert.Equal(["a", "b", "c", "a", "b", "c"], picked);
    }

    [Fact]
    public void Recent_Assignments_Age_Out_Of_The_Window()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        scheduler.Pick("p", accounts, null)!.Dispose(); // a
        scheduler.Pick("p", accounts, null)!.Dispose(); // b
        clock.Now += AccountScheduler.Window + TimeSpan.FromSeconds(1);
        using var lease = scheduler.Pick("p", accounts, null)!;
        Assert.Equal("a", lease.AccountId); // the earlier assignments no longer count
    }

    [Fact]
    public void Unusable_Accounts_Are_Skipped_And_None_Usable_Returns_Null()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = new List<ProviderAccount>
        {
            Account("a", 0, a => a.Enabled = false),
            Account("b", 1, a => a.CooldownUntilUtc = clock.Now.AddMinutes(10)),
            Account("c", 2, a => a.Status = AccountStatus.Revoked),
            Account("d", 3),
        };
        using var lease = scheduler.Pick("p", accounts, null)!;
        Assert.Equal("d", lease.AccountId);

        // Excluded (already tried) accounts too.
        Assert.Null(scheduler.Pick("p", accounts, null, exclude: ["d"]));

        // A cooldown that has passed makes the account usable again.
        clock.Now += TimeSpan.FromMinutes(11);
        using var later = scheduler.Pick("p", accounts, null, exclude: ["d"])!;
        Assert.Equal("b", later.AccountId);
    }

    [Fact]
    public void A_Sticky_Key_Stays_On_Its_Account_Even_When_Another_Is_Idler()
    {
        var scheduler = new AccountScheduler(new Clock());
        var accounts = Three();
        using var held = scheduler.Pick("p", accounts, "pck:one")!;
        Assert.Equal("a", held.AccountId);
        using var other = scheduler.Pick("p", accounts, "pck:two")!;
        Assert.Equal("b", other.AccountId);

        // a is busiest-tied, but the binding wins over the load order.
        using var again = scheduler.Pick("p", accounts, "pck:one")!;
        Assert.Equal("a", again.AccountId);
        Assert.Equal(2, scheduler.InFlight("a"));
        Assert.Equal("a", scheduler.BoundAccount("p", "pck:one"));

        // Keys are scoped by provider.
        using var elsewhere = scheduler.Pick("q", accounts, "pck:one")!;
        Assert.Equal("c", elsewhere.AccountId); // fresh binding under provider q: a and b are busy
    }

    [Fact]
    public void A_Binding_Moves_When_Its_Account_Stops_Being_Usable()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        scheduler.Pick("p", accounts, "k")!.Dispose();
        Assert.Equal("a", scheduler.BoundAccount("p", "k"));

        accounts[0].CooldownUntilUtc = clock.Now.AddMinutes(30);
        using var moved = scheduler.Pick("p", accounts, "k")!;
        Assert.NotEqual("a", moved.AccountId);
        Assert.Equal(moved.AccountId, scheduler.BoundAccount("p", "k"));

        // Once a recovers the key does not bounce back: the new binding holds.
        clock.Now += TimeSpan.FromHours(1) - TimeSpan.FromMinutes(1);
        accounts[0].CooldownUntilUtc = null;
        using var stay = scheduler.Pick("p", accounts, "k")!;
        Assert.Equal(moved.AccountId, stay.AccountId);
    }

    [Fact]
    public void Excluding_The_Bound_Account_Rebinds_To_Another()
    {
        var scheduler = new AccountScheduler(new Clock());
        var accounts = Three();
        scheduler.Pick("p", accounts, "k")!.Dispose();
        using var retry = scheduler.Pick("p", accounts, "k", exclude: ["a"])!;
        Assert.NotEqual("a", retry.AccountId);
        Assert.Equal(retry.AccountId, scheduler.BoundAccount("p", "k"));
    }

    [Fact]
    public void Idle_Bindings_Expire_After_The_Ttl()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        scheduler.Pick("p", accounts, "k")!.Dispose(); // bound to a
        Assert.Equal("a", scheduler.BoundAccount("p", "k"));
        clock.Now += AccountScheduler.BindingTtl + TimeSpan.FromSeconds(1);
        // Any later sticky pick sweeps the idle binding away.
        scheduler.Pick("p", accounts, "other")!.Dispose();
        Assert.Null(scheduler.BoundAccount("p", "k"));
        using var lease = scheduler.Pick("p", accounts, "k")!;
        Assert.Equal(lease.AccountId, scheduler.BoundAccount("p", "k"));
    }

    [Fact]
    public void A_Touched_Binding_Does_Not_Expire()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        scheduler.Pick("p", accounts, "k")!.Dispose(); // a
        for (var i = 0; i < 5; i++)
        {
            clock.Now += TimeSpan.FromMinutes(50); // each touch lands inside the TTL of the previous one
            using var lease = scheduler.Pick("p", accounts, "k")!;
            Assert.Equal("a", lease.AccountId);
        }
    }

    [Fact]
    public async Task Concurrent_New_Sessions_Spread_Over_The_Accounts()
    {
        var scheduler = new AccountScheduler();
        var accounts = Three();
        var leases = await Task.WhenAll(Enumerable.Range(0, 30)
            .Select(i => Task.Run(() => scheduler.Pick("p", accounts, "key-" + i)!)));
        try
        {
            Assert.Equal([10, 10, 10], accounts.Select(a => scheduler.InFlight(a.Id)));
        }
        finally
        {
            foreach (var lease in leases) lease.Dispose();
        }
        Assert.All(accounts, a => Assert.Equal(0, scheduler.InFlight(a.Id)));
    }

    [Fact]
    public void Rebinding_To_A_New_Account_Clears_The_Previous_Accounts_Cached_Tokens()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        void SetQuota(ProviderAccount a, double used) => a.Extra["quota"] = new System.Text.Json.Nodes.JsonObject
        {
            ["fetchedAtUtc"] = clock.Now.AddMinutes(-1).ToString("O"),
            ["weekly"] = new System.Text.Json.Nodes.JsonObject { ["usedPercent"] = used, ["resetsAtUtc"] = clock.Now.AddHours(24).ToString("O") },
        };
        SetQuota(accounts[0], 50);
        SetQuota(accounts[1], 10);
        SetQuota(accounts[2], 80);

        // Bind to account b (most room) and record a sub-threshold cache count that wouldn't hold in smart mode.
        using (var first = scheduler.Pick("p", accounts, "k", mode: SwitchModes.Smart)!)
            Assert.Equal("b", first.AccountId);
        scheduler.NoteCache("p", "k", 100);

        // b is excluded so the conversation moves to a.
        SetQuota(accounts[0], 5);
        using (var moved = scheduler.Pick("p", accounts, "k", exclude: ["b"], mode: SwitchModes.Smart)!)
            Assert.Equal("a", moved.AccountId);

        // Make b look better again before a has reported any cache count: because switching to a cleared b's
        // stale 100-token count (back to null), the next turn stays on a to read what turn 1 just wrote.
        SetQuota(accounts[0], 40);
        SetQuota(accounts[1], 1);
        using var followUp = scheduler.Pick("p", accounts, "k", mode: SwitchModes.Smart)!;
        Assert.Equal("a", followUp.AccountId);
    }

    [Fact]
    public void The_Binding_Table_Is_Bounded()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        for (var i = 0; i < AccountScheduler.MaxBindings + 50; i++)
        {
            clock.Now += TimeSpan.FromMilliseconds(1); // distinct "last used" times: eviction is by age
            scheduler.Pick("p", accounts, "k" + i)!.Dispose();
        }
        // The oldest keys were evicted, the newest are still bound.
        Assert.Null(scheduler.BoundAccount("p", "k0"));
        Assert.NotNull(scheduler.BoundAccount("p", "k" + (AccountScheduler.MaxBindings + 49)));
    }

    [Fact]
    public void Images_Rotate_Evenly_Across_Accounts_Even_Beyond_The_Chat_Window()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        var picked = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            using var lease = scheduler.PickForImages("p", accounts)!;
            Assert.Equal(Astra.Core.Routing.RankReasons.Rotate, lease.Reason);
            picked.Add(lease.AccountId);
            // Much longer than the 5-minute chat window: rotation still advances rather than resetting to "a".
            clock.Now += TimeSpan.FromMinutes(30);
        }
        Assert.Equal(["a", "b", "c", "a", "b", "c"], picked);
    }

    [Fact]
    public void Images_Distribution_Is_Isolated_From_Chat_Traffic()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();
        // Heavy chat activity on a and b must not push all image calls onto c.
        using var chatA = scheduler.Pick("p", accounts, "chat-a")!;
        using var chatB = scheduler.Pick("p", accounts, "chat-b")!;
        for (var i = 0; i < 10; i++)
        {
            scheduler.Pick("p", accounts, "chat-a")!.Dispose();
            scheduler.Pick("p", accounts, "chat-b")!.Dispose();
        }
        Assert.Equal(1, scheduler.InFlight("a"));
        Assert.Equal(0, scheduler.ImageInFlight("a"));

        var picked = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            using var lease = scheduler.PickForImages("p", accounts)!;
            Assert.Equal(1, scheduler.ImageInFlight(lease.AccountId));
            picked.Add(lease.AccountId);
        }
        Assert.Equal(["a", "b", "c", "a", "b", "c"], picked);
        Assert.All(accounts, a => Assert.Equal(0, scheduler.ImageInFlight(a.Id)));
    }

    [Fact]
    public async Task Images_Spread_Concurrent_Requests_And_Handle_New_Accounts_Without_Burst()
    {
        var scheduler = new AccountScheduler(new Clock());
        var accounts = Three();
        var leases = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => scheduler.PickForImages("p", accounts)!)));
        try
        {
            Assert.Equal([2, 2, 2], accounts.Select(a => scheduler.ImageInFlight(a.Id)));
        }
        finally
        {
            foreach (var lease in leases) lease.Dispose();
        }
        Assert.All(accounts, a => Assert.Equal(0, scheduler.ImageInFlight(a.Id)));

        // A newly added 4th account gets one turn immediately, then joins the normal cycle without a burst.
        var expanded = new List<ProviderAccount>(accounts) { Account("d", 3) };
        var next = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            using var lease = scheduler.PickForImages("p", expanded)!;
            next.Add(lease.AccountId);
        }
        Assert.Equal("d", next[0]);
        Assert.Equal(4, next.Take(4).Distinct().Count());
        Assert.Equal("d", next[4]);
    }

    [Fact]
    public void Images_Weighted_Keys_Distribute_Proportionally_And_Interleaved()
    {
        var scheduler = new AccountScheduler(new Clock());
        List<ProviderAccount> keys =
        [
            Account("light", 0),
            Account("heavy", 1, a => a.Extra["weight"] = 3),
        ];
        var picked = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            using var lease = scheduler.PickForImages("p", keys)!;
            Assert.Equal(Astra.Core.Routing.RankReasons.Weight, lease.Reason);
            picked.Add(lease.AccountId);
        }
        Assert.Equal(2, picked.Count(id => id == "light"));
        Assert.Equal(6, picked.Count(id => id == "heavy"));
        Assert.DoesNotContain("heavy,heavy,heavy,heavy", string.Join(",", picked));
    }

    [Fact]
    public void Images_Cooldown_Skips_Rate_Limited_Account_Without_Affecting_Chat_And_Probes_Soonest_When_All_Cooling()
    {
        var clock = new Clock();
        var scheduler = new AccountScheduler(clock);
        var accounts = Three();

        scheduler.CooldownImages("a", clock.Now.AddMinutes(10));
        Assert.True(scheduler.IsImageCooling("a"));
        Assert.True(scheduler.HasImageCandidate(accounts));

        // Image calls skip a and alternate between b and c.
        var picked = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            using var lease = scheduler.PickForImages("p", accounts)!;
            picked.Add(lease.AccountId);
        }
        Assert.Equal(["b", "c", "b", "c"], picked);

        // Chat Pick is untouched by the image cooldown and still uses a.
        using (var chat = scheduler.Pick("p", accounts, null)!)
            Assert.Equal("a", chat.AccountId);

        // When every account is cooling on images, HasImageCandidate is false and PickForImages probes the soonest to recover.
        scheduler.CooldownImages("b", clock.Now.AddMinutes(3));
        scheduler.CooldownImages("c", clock.Now.AddMinutes(7));
        Assert.False(scheduler.HasImageCandidate(accounts));
        using (var probe = scheduler.PickForImages("p", accounts)!)
            Assert.Equal("b", probe.AccountId);

        // Clearing the cooldown (e.g. a probe succeeded) brings it back immediately.
        scheduler.ClearImageCooldown("b");
        Assert.False(scheduler.IsImageCooling("b"));
        Assert.True(scheduler.HasImageCandidate(accounts));

        // Once all cooldowns expire, a rejoins smoothly.
        clock.Now += TimeSpan.FromMinutes(11);
        Assert.False(scheduler.IsImageCooling("a"));
        using (var resumed = scheduler.PickForImages("p", accounts)!)
            Assert.Equal("a", resumed.AccountId);
    }
}
