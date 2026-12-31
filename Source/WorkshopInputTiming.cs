namespace PrivateProperty
{
    // One fast lane within the existing order scheduler. No new demand/stock ledger.
    internal static class WorkshopInputTiming
    {
        internal const int ScanInterval = 500;
        internal const int RetryInterval = 1000;

        internal static bool ScanDue(int now) => now % ScanInterval == 0;
        internal static bool AttemptDue(int now, int lastAttempt) =>
            lastAttempt < 0 || (long)now - lastAttempt >= RetryInterval;

        internal static bool CancelCooldown(int now, int cancelledAt, int slowDelay,
            bool signedInput, bool playerCancelled, bool sameParent)
        {
            // A cancellation from an earlier contract is not a reason to block a NEW
            // confirmed contract; explicit player cancellation retains its cooldown.
            if (signedInput && !playerCancelled && !sameParent) return false;
            long age = (long)now - cancelledAt;
            return age < (signedInput && !playerCancelled ? RetryInterval : slowDelay);
        }

        internal static long Missing(long required, long onHand, long incoming)
        {
            long afterStock = System.Math.Max(0L, required - System.Math.Max(0L, onHand));
            return System.Math.Max(0L, afterStock - System.Math.Max(0L, incoming));
        }
    }
}
