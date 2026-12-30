using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    internal static class FoodPriority
    {
        // Use the vanilla preferability rather than defName lists. Baby-specific food
        // is filtered by the existing developmental-stage check.
        internal static FoodTier Tier(ThingDef def)
        {
            if (ShopConsumer.BabyFood(def)) return FoodTier.BasicMeal;
            var preference = def?.ingestible?.preferability ?? FoodPreferability.Undefined;
            if (preference >= FoodPreferability.MealFine) return FoodTier.PremiumMeal;
            if (preference >= FoodPreferability.MealAwful) return FoodTier.BasicMeal;
            return FoodTier.OtherFood;
        }
        internal static bool IsFood(ThingDef def) => def?.IsNutritionGivingIngestible == true && !def.IsDrug;
        internal static bool Basic(ThingDef def) => IsFood(def) && Tier(def) == FoodTier.BasicMeal;
        internal static bool Premium(ThingDef def) => IsFood(def) && Tier(def) == FoodTier.PremiumMeal;
        internal static int Rank(ThingDef def, bool basicsFirst) =>
            FoodSelection.ForecastPriority(basicsFirst, Tier(def));
    }
}
