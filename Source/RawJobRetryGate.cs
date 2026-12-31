using System;
using System.Collections.Generic;
using System.Linq;

namespace PrivateProperty
{
    // Per worker, per cell. Not a scheduler, and never persisted. Only actual
    // failed raw jobs (or a raw driver denied by changed ownership) enter it.
    internal sealed class RawJobRetryGate
    {
        internal const int Cooldown = 120;
        internal const int MaxFailuresPerTick = 3;
        private const int MaxTargets = 32;
        private readonly Dictionary<string, int> until = new Dictionary<string, int>();
        private int lastTick = -1, failures;
        private int issueTick = -1, issueTotal;
        private readonly Dictionary<string, int> issued = new Dictionary<string, int>();
        internal static bool ImmediateFailure(int now, int start, bool succeeded)
            => !succeeded && start >= 0 && now >= start && now - start <= 2;

        internal bool Allows(string key, int now, bool forced)
        {
            if (forced) return true; // manual command may retry; rights checked separately
            if (lastTick == now && failures >= MaxFailuresPerTick) return false;
            if (issueTick == now && (issueTotal >= MaxFailuresPerTick ||
                issued.TryGetValue(key, out int times) && times >= 2)) return false;
            return !until.TryGetValue(key, out int end) || now >= end;
        }

        // Separate same-tick circuit breaker: even a modded driver that returns
        // success immediately or bypasses EndJobWith cannot issue ten raw jobs.
        internal bool TryIssue(string key, int now)
        {
            if (!Allows(key, now, false)) return false;
            if (issueTick != now) { issueTick = now; issueTotal = 0; issued.Clear(); }
            issued[key] = issued.TryGetValue(key, out int count) ? count + 1 : 1;
            issueTotal++;
            return true;
        }

        internal void Failed(string key, int now)
        {
            if (lastTick != now) { lastTick = now; failures = 0; }
            failures++;
            foreach (var old in until.Where(x => x.Value <= now).Select(x => x.Key).ToList()) until.Remove(old);
            // Bound memory even in a heavily modded farm.
            if (until.Count >= MaxTargets && !until.ContainsKey(key))
                until.Remove(until.OrderBy(x => x.Value).First().Key);
            until[key] = now + Cooldown;
        }
    }
}
