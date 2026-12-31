using System;

namespace PrivateProperty
{
    internal static class ProductionRecoveryMath
    {
        // Remaining is unpaid product, not recipe iterations. Physical allocation and
        // output already awaiting routing must not be manufactured a second time.
        internal static int MissingRuns(int remaining, int allocated, long pendingOutput, int outputPerRun, int maxRuns)
        {
            if (remaining <= 0 || outputPerRun <= 0 || maxRuns <= 0) return 0;
            long missing = Math.Max(0L, (long)remaining - Math.Max(0, allocated) - Math.Max(0L, pendingOutput));
            return (int)Math.Min(maxRuns, (missing + outputPerRun - 1L) / outputPerRun);
        }
    }
}
