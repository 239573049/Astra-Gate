using System.Text.Json.Nodes;
using Astra.Gateway.Pipeline;
using Astra.Gateway.Protocol.Chat;

namespace Astra.Gateway.Tests;

public class CopilotChatCacheTests
{
    private static JsonObject Parse(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static int[] MarkedIndexes(JsonObject body) => body["messages"]!.AsArray()
        .Select((node, index) => (node, index))
        .Where(x => x.node is JsonObject o && o["copilot_cache_control"] is JsonObject cc && cc["type"]?.GetValue<string>() == "ephemeral")
        .Select(x => x.index)
        .ToArray();

    [Fact]
    public void Opaque_budget_counts_shared_payloads_once_and_evicts_least_recently_used()
    {
        var cache = new CopilotReasoningOpaqueCache(new FakeTime(DateTimeOffset.UnixEpoch));
        const int size = CopilotReasoningOpaqueCache.MaxOpaqueChars;
        const int slots = CopilotReasoningOpaqueCache.MaxCachedChars / size;
        var ids = Enumerable.Range(0, slots + 1).Select(i => $"call-{i}").ToArray();
        cache.Record("a", "m", ids, new string('s', size));
        Assert.NotNull(cache.TryGet("a", "m", ids[0]));
        for (var i = 1; i < slots - 1; i++)
            cache.Record("a", "m", [ids[i]], new string('p', size));
        // Touch every remaining shared reference, then exceed the text budget including keys.
        foreach (var i in new[] { 0, slots - 1, slots }) Assert.NotNull(cache.TryGet("a", "m", ids[i]));
        cache.Record("a", "m", ["new"], new string('q', size));
        Assert.Null(cache.TryGet("a", "m", ids[1]));
        Assert.NotNull(cache.TryGet("a", "m", ids[2]));
        Assert.NotNull(cache.TryGet("a", "m", ids[0]));
        Assert.NotNull(cache.TryGet("a", "m", "new"));
    }

    [Fact]
    public void Places_Up_To_Four_Breakpoints_Following_VsCode_Reverse_Then_Prefix_Order()
    {
        var body = Parse("""
            {
              "model": "gemini-4-argon",
              "messages": [
                { "role": "system", "content": "sys" },
                { "role": "user", "content": "turn 1" },
                { "role": "assistant", "content": "answer 1" },
                { "role": "user", "content": "turn 2" },
                { "role": "assistant", "content": null, "tool_calls": [{ "id": "c1", "type": "function", "function": { "name": "f", "arguments": "{}" } }] },
                { "role": "tool", "tool_call_id": "c1", "name": "f", "content": "r1" },
                { "role": "tool", "tool_call_id": "c2", "name": "f", "content": "r2" }
              ]
            }
            """);

        Assert.True(CopilotChatCacheControl.NeedsMarkers(body));
        Assert.True(CopilotChatCacheControl.Apply(body));

        // Reverse: index 6 (last tool in batch below current user), index 3 (current user), index 2 (assistant without tool_calls).
        // Forward prefix with 1 slot remaining: index 0 (leading system). Total = 4.
        Assert.Equal([0, 2, 3, 6], MarkedIndexes(body));

        // Idempotent: a second pass adds nothing.
        Assert.False(CopilotChatCacheControl.NeedsMarkers(body));
        Assert.False(CopilotChatCacheControl.Apply(body));
        Assert.Equal([0, 2, 3, 6], MarkedIndexes(body));
    }

    [Fact]
    public void Replay_With_Already_Marked_Current_User_Does_Not_Mark_Earlier_History_As_Current_Turn()
    {
        var body = Parse("""
            {
              "model": "gemini-4-argon",
              "messages": [
                { "role": "system", "content": "sys" },
                { "role": "user", "content": "old user" },
                { "role": "assistant", "content": null, "tool_calls": [{ "id": "c1", "type": "function", "function": { "name": "f", "arguments": "{}" } }] },
                { "role": "tool", "tool_call_id": "c1", "name": "f", "content": "old tool result" },
                { "role": "user", "content": "current user", "copilot_cache_control": { "type": "ephemeral" } }
              ]
            }
            """);

        Assert.True(CopilotChatCacheControl.Apply(body));

        // index 4 already had a marker and closed the "below current user" window, so index 3 (old tool) is NOT marked;
        // remaining budget fills prefix index 0 and index 1 (stops at assistant index 2).
        Assert.Equal([0, 1, 4], MarkedIndexes(body));
    }

    [Fact]
    public void Never_Exceeds_Four_Markers_When_Input_Already_Has_Four_Or_More()
    {
        var body = Parse("""
            {
              "model": "gemini-4-argon",
              "messages": [
                { "role": "system", "content": "s", "copilot_cache_control": { "type": "ephemeral" } },
                { "role": "user", "content": "u1", "copilot_cache_control": { "type": "ephemeral" } },
                { "role": "assistant", "content": "a1", "copilot_cache_control": { "type": "ephemeral" } },
                { "role": "user", "content": "u2", "copilot_cache_control": { "type": "ephemeral" } },
                { "role": "assistant", "content": "a2" },
                { "role": "user", "content": "u3" }
              ]
            }
            """);

        Assert.False(CopilotChatCacheControl.NeedsMarkers(body));
        Assert.False(CopilotChatCacheControl.Apply(body));
        Assert.Equal([0, 1, 2, 3], MarkedIndexes(body));
    }

    [Fact]
    public void Skips_Ineligible_Empty_Or_Null_Content_Messages()
    {
        var body = Parse("""
            {
              "model": "gemini-4-argon",
              "messages": [
                { "role": "system", "content": "" },
                { "role": "user", "content": [] },
                { "role": "assistant", "content": null },
                { "role": "user", "content": [{ "type": "text", "text": "real" }] }
              ]
            }
            """);

        Assert.True(CopilotChatCacheControl.Apply(body));
        Assert.Equal([3], MarkedIndexes(body));
    }

    [Fact]
    public void Opaque_Cache_Backfills_Per_Account_And_Shares_Gemini_4_Family()
    {
        var clock = new FakeTime(new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero));
        var cache = new CopilotReasoningOpaqueCache(clock);
        cache.Record("acc-a", "gemini-4-argon", ["call_1", "call_2"], "OPAQUE-G4");
        cache.Record("acc-a", "claude-sonnet-5", ["call_c"], "OPAQUE-CLAUDE");

        // Gemini 4 tiers share their family scope on the same account.
        var body = Parse("""
            {
              "model": "gemini-4-neon",
              "messages": [
                { "role": "user", "content": "hi" },
                { "role": "assistant", "content": null, "tool_calls": [{ "id": "call_2", "type": "function", "function": { "name": "f", "arguments": "{}" } }] },
                { "role": "tool", "tool_call_id": "call_2", "name": "f", "content": "ok" }
              ]
            }
            """);

        // Different account does not get acc-a's opaque.
        Assert.False(cache.NeedsBackfill(body, "acc-b", "gemini-4-neon"));
        Assert.False(cache.Backfill(body, "acc-b", "gemini-4-neon"));

        // Same account, sibling Gemini 4 tier gets it backfilled.
        Assert.True(cache.NeedsBackfill(body, "acc-a", "gemini-4-neon"));
        Assert.True(cache.Backfill(body, "acc-a", "gemini-4-neon"));
        Assert.Equal("OPAQUE-G4", body["messages"]![1]!["reasoning_opaque"]!.GetValue<string>());

        // Existing reasoning_opaque is never overwritten.
        Assert.False(cache.NeedsBackfill(body, "acc-a", "gemini-4-neon"));

        // Non-Gemini-4 models stay scoped to their exact model id.
        Assert.Null(cache.TryGet("acc-a", "claude-opus-5", "call_c"));
        Assert.Equal("OPAQUE-CLAUDE", cache.TryGet("acc-a", "claude-sonnet-5", "call_c"));

        // Expired entries are dropped after EntryTtl.
        clock.Advance(CopilotReasoningOpaqueCache.EntryTtl + TimeSpan.FromMinutes(1));
        Assert.Null(cache.TryGet("acc-a", "gemini-4-argon", "call_1"));
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}
