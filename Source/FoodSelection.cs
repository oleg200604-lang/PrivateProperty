using System;
using System.Collections.Generic;

namespace PrivateProperty
{
    // One unmet food need: preserve original preference ranking unless an affordable
    // and feasible alternative exists. If none exists, retain the unmet desire.
    internal static class FoodSelection
    {
        internal static T PreferFeasible<T>(IEnumerable<T> ranked, Func<T, bool> affordable,
            Func<T, bool> feasible) where T : class
        {
            T first = null;
            foreach (T candidate in ranked)
            {
                if (first == null) first = candidate;
                if (affordable(candidate) && feasible(candidate)) return candidate;
            }
            return first;
        }
    }
}
