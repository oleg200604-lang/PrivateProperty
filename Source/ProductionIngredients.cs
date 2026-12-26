using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Private worktable must never turn colony or another owner's ingredients into private products.
    // Scope the vanilla ingredient search, then independently validate its chosen physical Things.
    [HarmonyPatch]
    internal static class ProductionIngredients
    {
        internal sealed class Search
        {
            public Pawn pawn, owner;
            public PropertyArea area;
        }
        [ThreadStatic] private static Search current;
        private static readonly MethodInfo Target = typeof(WorkGiver_DoBill).GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "TryFindBestBillIngredients" && m.ReturnType == typeof(bool) &&
                m.GetParameters().Any(p => p.ParameterType == typeof(Pawn)) &&
                m.GetParameters().Any(p => typeof(Thing).IsAssignableFrom(p.ParameterType) || typeof(IBillGiver).IsAssignableFrom(p.ParameterType)) &&
                m.GetParameters().Any(p => typeof(IList).IsAssignableFrom(p.ParameterType) && p.ParameterType.IsGenericType &&
                    p.ParameterType.GetGenericArguments()[0].Name == "ThingCount"));
        private static bool applied;
        internal static bool Available => applied;
        public static bool Prepare()
        {
            if (Target != null) { applied = true; return true; }
            Log.Warning("[PrivateProperty] v23 private ingredient search adapter unavailable; automatic manufacturing disabled.");
            return false;
        }
        public static MethodBase TargetMethod() => Target;
        public static void Prefix(object[] __args, out Search __state)
        {
            __state = current;
            current = null;
            Building_WorkTable table = __args.OfType<Building_WorkTable>().FirstOrDefault();
            Pawn pawn = __args.OfType<Pawn>().FirstOrDefault();
            Pawn owner = AssetOwnership.OwnerOf(table);
            if (table != null && pawn?.Faction == Faction.OfPlayer && owner != null)
                current = new Search { pawn = pawn, owner = owner, area = PrivateZoneUtility.GetAt(table.Position, table.Map) };
        }
        internal static bool Allows(Thing t, Pawn pawn)
        {
            if (current == null || current.pawn != pawn || t?.def.category != ThingCategory.Item) return true;
            return Allowed(current, t);
        }
        private static bool Allowed(Search search, Thing thing)
        {
            if (thing == null || !thing.Spawned || AssetOwnership.OwnerOf(thing) != search.owner ||
                BankUtility.IsInVault(thing) || search.area == null || PrivateZoneUtility.GetAt(thing.Position, thing.Map) != search.area) return false;
            return StorageRoles.RoleOf(thing.Position.GetSlotGroup(thing.Map)?.parent) == StorageRole.None;
        }
        public static void Postfix(object[] __args, ref bool __result)
        {
            if (!__result || current == null) return;
            var chosen = __args.OfType<IList>().FirstOrDefault(l => l.GetType().IsGenericType &&
                l.GetType().GetGenericArguments()[0].Name == "ThingCount");
            if (chosen == null) { __result = false; return; }
            foreach (object entry in chosen)
            {
                if (entry == null) { __result = false; break; }
                var type = entry.GetType();
                Thing thing = (AccessTools.Property(type, "Thing")?.GetValue(entry, null) ??
                    AccessTools.Field(type, "thing")?.GetValue(entry)) as Thing;
                if (thing == null) applied = false;
                if (!Allowed(current, thing)) { __result = false; break; }
            }
            if (!__result) chosen.Clear();
        }
        public static Exception Finalizer(Exception __exception, Search __state)
        {
            current = __state;
            return __exception;
        }

        // Second guard for paths that do not use the ingredient finder.
        internal static bool JobAllowed(Job job, Pawn pawn)
        {
            if (job?.def?.defName != "DoBill") return true;
            Building_WorkTable table = job.targetA.Thing as Building_WorkTable;
            if (table == null || pawn?.Faction != Faction.OfPlayer) return true;
            Pawn owner = AssetOwnership.OwnerOf(table);
            if (owner == null || job.targetQueueB == null) return true;
            var search = new Search { owner = owner, pawn = pawn, area = PrivateZoneUtility.GetAt(table.Position, table.Map) };
            return job.targetQueueB.All(t => Allowed(search, t.Thing));
        }
    }

    [HarmonyPatch]
    internal static class Patch_ProductionBillJob
    {
        private static MethodBase Target() => AccessTools.Method(typeof(WorkGiver_DoBill), "JobOnThing", new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
        public static bool Prepare() => Target() != null;
        public static MethodBase TargetMethod() => Target();
        public static void Postfix(Pawn __0, ref Job __result)
        {
            if (!ProductionIngredients.JobAllowed(__result, __0)) __result = null;
        }
    }
}
