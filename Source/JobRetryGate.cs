using System;

namespace PrivateProperty
{
    // Only the optional injected work search is throttled, never the vanilla think tree.
    internal sealed class JobRetryGate
    {
        internal const int Window = 90;
        internal const int Cooldown = 250;
        private const int MaxAttempts = 3;
        private string lastKey;
        private int firstTick = -1, lastRunningSince = -1, attempts;
        internal int BlockedUntil { get; private set; } = -1;

        internal bool CanTry(int now) => now >= BlockedUntil;
        internal void Fail(int now)
        {
            BlockedUntil = now + Cooldown;
            lastKey = null;
            attempts = 0;
            firstTick = -1;
            lastRunningSince = -1;
        }
        internal bool Allow(string key, int now, int runningSince)
        {
            if (!CanTry(now)) return false;
            // Do not mistake a real ongoing job for repeated failed starts.
            if (runningSince >= 0 && now - runningSince > Window ||
                lastKey != key || firstTick < 0 || now - firstTick >= Window)
            {
                lastKey = key;
                firstTick = now;
                attempts = 1;
                lastRunningSince = runningSince;
                return true;
            }
            if (runningSince >= 0 && runningSince == lastRunningSince) return true;
            lastRunningSince = runningSince;
            if (++attempts < MaxAttempts) return true;
            Fail(now);
            return false;
        }
    }
}
