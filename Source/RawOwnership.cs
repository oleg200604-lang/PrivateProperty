using System;
using System.Reflection;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Context is restricted to the vanilla natural-resource job's actual execution, not generic spawning.
    // Products are labelled before placement/stacking, so they cannot merge with colony goods.
    internal static class RawOwnership
    {
        internal sealed class Context
        {
            public Pawn pawn, owner;
            public PropertyArea area;
            public ThingDef product;
            public IntVec3 sowCell = IntVec3.Invalid;
        }
        [ThreadStatic] internal static Context Current;
        internal static readonly MethodInfo Driver = AccessTools.Method(typeof(JobDriver), "DriverTick", Type.EmptyTypes);
        internal static readonly MethodInfo Make = AccessTools.Method(typeof(ThingMaker), "MakeThing", new[] { typeof(ThingDef), typeof(ThingDef) });
        internal static readonly FieldInfo PawnField = AccessTools.Field(typeof(JobDriver), "pawn");
        internal static bool Available => Driver != null && Make != null && PawnField != null;
        internal static bool Extracting(Job job)
        {
            string name = job?.def?.defName;
            return name == "Mine" || name == "Harvest" || name == "HarvestDesignated" || name == "CutPlant";
        }
    }

    [HarmonyPatch]
    internal static class Patch_RawDriver
    {
        public static bool Prepare()
        {
            if (RawOwnership.Available) return true;
            Log.Warning("[PrivateProperty] v24 natural resource ownership adapter unavailable; automatic extraction disabled.");
            return false;
        }
        public static MethodBase TargetMethod() => RawOwnership.Driver;
        public static bool Prefix(JobDriver __instance, out RawOwnership.Context __state)
        {
            __state = RawOwnership.Current;
            RawOwnership.Current = null;
            Pawn pawn = RawOwnership.PawnField.GetValue(__instance) as Pawn;
            Job job = pawn?.CurJob;
            if (pawn?.Faction != Faction.OfPlayer || pawn.Map == null || job == null) return true;
            string driverName = __instance.GetType().Name;
            bool sow = job.def?.defName == "Sow" || driverName == "JobDriver_PlantSow";
            if (!sow && !RawOwnership.Extracting(job) && driverName != "JobDriver_PlantHarvest" &&
                driverName != "JobDriver_PlantCut" && driverName != "JobDriver_Mine") return true;
            Thing target = job.targetA.Thing;
            IntVec3 cell = job.targetA.Cell;
            if (!cell.InBounds(pawn.Map)) return true;
            if (!sow && target == null && (job.def?.defName == "Mine" || driverName == "JobDriver_Mine"))
                target = pawn.Map.thingGrid.ThingsListAt(cell).FirstOrDefault(t => t is Mineable && RawSupply.Product(t) != null);
            PropertyArea area = PrivateZoneUtility.GetAt(cell, pawn.Map);
            if (!RawSupply.PrivatePlot(area)) return true;
            if (!RawSupply.Authorized(area, pawn))
            {
                RawWorkSafety.RecordFailure(pawn, job, "PP_RawAccessDenied".Translate().ToString());
                // Access changed after issue. Let the tracker find work on the next
                // tick instead of recursively issuing another denied job now.
                pawn.jobs.EndCurrentJob(JobCondition.Incompletable, false);
                return false;
            }
            // Do not stop a previously issued valid sow just because the next snapshot changed.
            // New sow jobs are guarded when issued. Harvest and mine use the physical target.
            ThingDef product = sow ? null : RawSupply.Product(target);
            if (sow || product != null)
                RawOwnership.Current = new RawOwnership.Context { pawn = pawn, owner = area.Owner, area = area,
                    product = product, sowCell = sow ? cell : IntVec3.Invalid };
            return true;
        }
        public static Exception Finalizer(Exception __exception, RawOwnership.Context __state)
        {
            RawOwnership.Current = __state;
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class Patch_RawProduct
    {
        public static bool Prepare() => RawOwnership.Available;
        public static MethodBase TargetMethod() => RawOwnership.Make;
        public static void Postfix(Thing __result)
        {
            var c = RawOwnership.Current;
            if (c == null || __result == null || c.area?.Owner != c.owner || !AssetOwnership.ValidOwner(c.owner)) return;
            if (c.sowCell.IsValid && __result is Plant)
            {
                RawSupply.NoteSown(c.pawn, c.sowCell, __result.def);
                return;
            }
            if (c.product != null && __result.def == c.product && __result.def.category == ThingCategory.Item)
                AssetOwnership.SetOwner(__result, c.owner);
        }
    }
}
