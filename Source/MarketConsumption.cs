using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // Observe physical depletion, NOT hauling, sale, split or generic destruction.
    internal sealed class ConsumptionEvent
    {
        public Map map;
        public Thing thing;
        public int before;
        public void Record()
        {
            if (thing == null || map == null) return;
            int after = thing.Destroyed ? 0 : thing.stackCount;
            GameComponent_Market.Instance?.ObserveConsumption(map, thing.def, Math.Max(0, before - after));
        }
    }

    [HarmonyPatch]
    internal static class Patch_Demand_Ingested
    {
        private static MethodBase Target() => AccessTools.Method(typeof(Thing), "Ingested", new[] { typeof(Pawn), typeof(float) });
        public static bool Prepare()
        {
            if (Target() != null) return true;
            Log.Warning("[PrivateProperty] v22 ingestion observation unavailable.");
            return false;
        }
        public static MethodBase TargetMethod() => Target();
        public static void Prefix(Thing __instance, Pawn __0, out ConsumptionEvent __state)
        {
            __state = __0 != null && __0.Faction == Faction.OfPlayer && __0.RaceProps.Humanlike && !__0.IsPrisoner
                ? new ConsumptionEvent { map = __0.MapHeld, thing = __instance, before = __instance.stackCount } : null;
        }
        public static void Postfix(ConsumptionEvent __state) => __state?.Record();
    }

    [HarmonyPatch]
    internal static class Patch_Demand_RecipeConsumption
    {
        private static MethodBase Target() => AccessTools.Method(typeof(RecipeWorker), "ConsumeIngredient",
            new[] { typeof(Thing), typeof(RecipeDef), typeof(Map) });
        public static bool Prepare()
        {
            if (Target() != null) return true;
            Log.Warning("[PrivateProperty] v22 recipe consumption observation unavailable.");
            return false;
        }
        public static MethodBase TargetMethod() => Target();
        public static void Prefix(Thing __0, Map __2, out ConsumptionEvent __state)
        {
            __state = __0 == null ? null : new ConsumptionEvent { map = __2, thing = __0, before = __0.stackCount };
        }
        public static void Postfix(ConsumptionEvent __state) => __state?.Record();
    }

    [HarmonyPatch]
    internal static class Patch_Demand_Construction
    {
        private static readonly FieldInfo Materials = AccessTools.Field(typeof(Frame), "resourceContainer");
        private static MethodBase Target() => AccessTools.Method(typeof(Frame), "CompleteConstruction", new[] { typeof(Pawn) });
        public static bool Prepare()
        {
            if (Target() != null && Materials != null) return true;
            Log.Warning("[PrivateProperty] v22 construction consumption observation unavailable.");
            return false;
        }
        public static MethodBase TargetMethod() => Target();
        public static void Prefix(Frame __instance, Pawn __0, out List<ConsumptionEvent> __state)
        {
            __state = null;
            if (__0?.Faction != Faction.OfPlayer || !(Materials.GetValue(__instance) is IEnumerable container)) return;
            __state = container.Cast<object>().OfType<Thing>().Select(t => new ConsumptionEvent
                { map = __instance.Map, thing = t, before = t.stackCount }).ToList();
        }
        public static void Postfix(Frame __instance, List<ConsumptionEvent> __state)
        {
            if (!__instance.Destroyed || __state == null) return;
            foreach (ConsumptionEvent entry in __state) entry.Record();
        }
    }
}
