using System;
using System.Collections.Generic;

namespace PrivateProperty
{
    internal enum FoodTier { BasicMeal, PremiumMeal, OtherFood }

    // One unmet food need: preserve original preference ranking unless an affordable
    // and feasible alternative exists. If none exists, retain the unmet desire.
    internal static class FoodSelection
    {
        // Conservative cold start: an actual shared buffer of one food bar per
        // eligible colonist, and no critically hungry colonist, before luxury forecasts.
        internal static bool BasicsFirst(float nutrition, float reserve, bool criticalHunger) =>
            criticalHunger || reserve > 0f && nutrition < reserve;

        internal static int ForecastPriority(bool basicsFirst, FoodTier tier) =>
            basicsFirst ? (int)tier : 0;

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
