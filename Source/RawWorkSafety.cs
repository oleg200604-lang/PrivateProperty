using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Candidate veto uses the same ownership rule as execution; retry protection
    // is per pawn and target and does not change player work priorities, designations,
    // food, sleep, delivery, production bills or emergency work.
    public sealed class RawWorkSafety : GameComponent
    {
        private sealed class Entry
        {
            internal readonly RawJobRetryGate gate = new RawJobRetryGate();
            internal string lastJob, lastReason, lastTarget;
            internal int count, tick;
            internal int rejected, rejectedTick;
            internal string rejectedJob, rejectedReason, sowSearch;
        }
        private readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        public RawWorkSafety(Game game) { }
        private static RawWorkSafety Instance => Current.Game?.GetComponent<RawWorkSafety>();
        private static string Key(Map map, IntVec3 cell) => map.uniqueID + ":" + cell;
        private static bool Applies(Pawn pawn) => pawn?.Map != null && pawn.Faction == Faction.OfPlayer;
        internal static bool IsRaw(Job job) => RawOwnership.Extracting(job) || job?.def?.defName == "Sow";

        internal static bool Allows(Pawn pawn, IntVec3 cell, Thing target, bool forced)
        {
            if (!Applies(pawn)) return true;
            if (!cell.InBounds(pawn.Map)) return false;
            var area = PrivateZoneUtility.GetAt(cell, pawn.Map);
            // Being already inside a property permits leaving, not harvesting.
            if (!RawSupply.Authorized(area, pawn) || !PrivateZoneUtility.CanAccess(area, pawn)) return false;
            if (target != null && (!target.Spawned || target.Map != pawn.Map ||
                RawSupply.PrivatePlot(area) && target.IsForbidden(pawn))) return false;
            if (Instance == null || !Instance.entries.TryGetValue(pawn.thingIDNumber, out var e)) return true;
            return e.gate.Allows(Key(pawn.Map, cell), Find.TickManager.TicksGame, forced);
        }

        // A scanner can return a non-null placeholder job even when it has
        // no plant. Reject it DURING search, not just at the final think result.
        internal static bool CandidateAllowed(Pawn pawn, Job job, bool forced = false)
        {
            if (!Applies(pawn) || !IsRaw(job)) return true;
            if (!RawJobTargetRules.Valid(job.def.defName,
                    job.targetA.IsValid && job.targetA.Cell.InBounds(pawn.Map),
                    job.targetA.Thing is Plant))
            {
                NoteRejected(pawn, job, "PP_RawInvalidTarget");
                return false;
            }
            if (!Allows(pawn, job.targetA.Cell, job.targetA.Thing, forced))
            {
                NoteRejected(pawn, job, "PP_RawCandidateBlocked");
                return false;
            }
            return true;
        }

        internal static bool TryIssue(Pawn pawn, Job job)
        {
            if (!Applies(pawn) || !IsRaw(job)) return true;
            if (!CandidateAllowed(pawn, job)) return false;
            if (Instance == null) return true;
            var e = ReadMemo.Get(Instance.entries, pawn.thingIDNumber, () => new Entry());
            if (e.gate.TryIssue(Key(pawn.Map, job.targetA.Cell), Find.TickManager.TicksGame)) return true;
            NoteRejected(pawn, job, "PP_RawCandidateBlocked");
            return false;
        }

        private static void NoteRejected(Pawn pawn, Job job, string reason)
        {
            if (Instance == null || pawn == null) return;
            var e = ReadMemo.Get(Instance.entries, pawn.thingIDNumber, () => new Entry());
            e.rejected++;
            e.rejectedTick = Find.TickManager.TicksGame;
            e.rejectedJob = job?.def?.defName ?? "?";
            e.rejectedReason = reason;
        }

        internal static void NoteSowSearch(Pawn pawn, PropertyArea area, bool skipped,
            int scoped, int allowed, int reachable, int available, bool chosen)
        {
            if (!Applies(pawn) || Instance == null) return;
            var e = ReadMemo.Get(Instance.entries, pawn.thingIDNumber, () => new Entry());
            e.sowSearch = "PP_SowSearchTrace".Translate(area.label,
                (skipped ? "PP_SowScannerSkipped" : chosen ? "PP_SowScannerChosen" : "PP_SowScannerNoJob").Translate(),
                scoped, allowed, reachable, available, Find.TickManager.TicksGame).ToString();
        }

        internal static void RecordFailure(Pawn pawn, Job job, string reason)
        {
            if (!Applies(pawn) || !IsRaw(job) || !job.targetA.Cell.InBounds(pawn.Map) || Instance == null) return;
            var e = ReadMemo.Get(Instance.entries, pawn.thingIDNumber, () => new Entry());
            e.tick = Find.TickManager.TicksGame;
            e.lastJob = job.def.defName;
            e.lastTarget = Key(pawn.Map, job.targetA.Cell);
            e.lastReason = reason;
            e.count++;
            e.gate.Failed(e.lastTarget, e.tick);
        }

        internal static string Describe(Pawn pawn)
        {
            if (Instance == null || !Instance.entries.TryGetValue(pawn.thingIDNumber, out var e)) return null;
            var details = new List<string>();
            if (e.count > 0) details.Add("PP_RawRetryTrace".Translate(e.count, e.lastJob, e.lastTarget,
                e.lastReason, e.tick, Math.Max(0, e.tick + RawJobRetryGate.Cooldown - Find.TickManager.TicksGame)).ToString());
            if (e.rejected > 0) details.Add("PP_RawRejectedTrace".Translate(e.rejected, e.rejectedJob,
                e.rejectedReason.Translate(), e.rejectedTick).ToString());
            if (!e.sowSearch.NullOrEmpty()) details.Add(e.sowSearch);
            return details.Count == 0 ? null : string.Join("\n", details);
        }
    }

    // WorkGiver_GrowerHarvest is cell-based. A scanner can otherwise offer a
    // plant the driver immediately considers forbidden. Patch both HasJob and
    // JobOn, including inherited implementations; type guard leaves others alone.
    internal static class RawScannerTargets
    {
        private static readonly string[] Names = { "WorkGiver_GrowerHarvest", "WorkGiver_GrowerSow",
            "WorkGiver_PlantsCut", "WorkGiver_PlantsHarvest", "WorkGiver_Miner" };
        private static readonly Type[] Types = Names.Select(n => AccessTools.TypeByName("RimWorld." + n))
            .Where(t => t != null && typeof(WorkGiver_Scanner).IsAssignableFrom(t)).ToArray();

        private static readonly Type GrowerHarvest = AccessTools.TypeByName("RimWorld.WorkGiver_GrowerHarvest");
        private static readonly Type GrowerSow = AccessTools.TypeByName("RimWorld.WorkGiver_GrowerSow");
        internal static bool IsGrowerSow(object scanner) => GrowerSow?.IsInstanceOfType(scanner) == true;
        private static bool IsGrowerHarvest(object scanner) => GrowerHarvest?.IsInstanceOfType(scanner) == true;
        internal static bool IsRawScanner(object scanner) => Types.Any(t => t.IsInstanceOfType(scanner));

        internal static IEnumerable<MethodBase> Methods(string name, Type result, Type target)
        {
            return Types.Select(t => AccessTools.Method(t, name, new[] { typeof(Pawn), target, typeof(bool) }))
                .Where(m => m != null && !m.IsAbstract && m.ReturnType == result).Distinct().Cast<MethodBase>();
        }

        internal static bool Allows(object scanner, Pawn pawn, IntVec3 cell, Thing thing, bool forced)
        {
            if (!IsRawScanner(scanner) || pawn?.Map == null || pawn.Faction != Faction.OfPlayer) return true;
            if (!cell.InBounds(pawn.Map)) return false;
            // For vanilla harvest-by-cell, resolve the real plant BEFORE job
            // construction; vanilla driver FailOnForbidden uses that target.
            if (IsGrowerHarvest(scanner))
            {
                if (thing == null) thing = pawn.Map.thingGrid.ThingsListAt(cell).OfType<Plant>().FirstOrDefault();
                // An EMPTY growing cell is not a harvest candidate. In v51
                // the null plant was passed through as if it were a valid cell.
                if (!(thing is Plant) || RawSupply.Product(thing) == null) return false;
            }
            return RawWorkSafety.Allows(pawn, cell, thing, forced);
        }
    }

    [HarmonyPatch]
    internal static class Patch_RawHasCell
    {
        public static bool Prepare() => RawScannerTargets.Methods("HasJobOnCell", typeof(bool), typeof(IntVec3)).Any();
        public static IEnumerable<MethodBase> TargetMethods() => RawScannerTargets.Methods("HasJobOnCell", typeof(bool), typeof(IntVec3));
        public static bool Prefix(object __instance, Pawn __0, IntVec3 __1, bool __2, ref bool __result)
        {
            if (RawScannerTargets.Allows(__instance, __0, __1, null, __2)) return true;
            __result = false;
            return false;
        }
    }
    [HarmonyPatch]
    internal static class Patch_RawJobCell
    {
        public static bool Prepare() => RawScannerTargets.Methods("JobOnCell", typeof(Job), typeof(IntVec3)).Any();
        public static IEnumerable<MethodBase> TargetMethods() => RawScannerTargets.Methods("JobOnCell", typeof(Job), typeof(IntVec3));
        public static bool Prefix(object __instance, Pawn __0, IntVec3 __1, bool __2, ref Job __result)
        {
            if (RawScannerTargets.Allows(__instance, __0, __1, null, __2)) return true;
            __result = null;
            return false;
        }
        public static void Postfix(object __instance, Pawn __0, bool __2, ref Job __result)
        {
            if (__result != null && RawScannerTargets.IsRawScanner(__instance) &&
                !RawWorkSafety.CandidateAllowed(__0, __result, __2)) __result = null;
        }
    }
    [HarmonyPatch]
    internal static class Patch_RawHasThing
    {
        public static bool Prepare() => RawScannerTargets.Methods("HasJobOnThing", typeof(bool), typeof(Thing)).Any();
        public static IEnumerable<MethodBase> TargetMethods() => RawScannerTargets.Methods("HasJobOnThing", typeof(bool), typeof(Thing));
        public static bool Prefix(object __instance, Pawn __0, Thing __1, bool __2, ref bool __result)
        {
            if (__1 == null || RawScannerTargets.Allows(__instance, __0, __1.Position, __1, __2)) return true;
            __result = false;
            return false;
        }
    }
    [HarmonyPatch]
    internal static class Patch_RawJobThing
    {
        public static bool Prepare() => RawScannerTargets.Methods("JobOnThing", typeof(Job), typeof(Thing)).Any();
        public static IEnumerable<MethodBase> TargetMethods() => RawScannerTargets.Methods("JobOnThing", typeof(Job), typeof(Thing));
        public static bool Prefix(object __instance, Pawn __0, Thing __1, bool __2, ref Job __result)
        {
            if (__1 == null || RawScannerTargets.Allows(__instance, __0, __1.Position, __1, __2)) return true;
            __result = null;
            return false;
        }
        public static void Postfix(object __instance, Pawn __0, bool __2, ref Job __result)
        {
            if (__result != null && RawScannerTargets.IsRawScanner(__instance) &&
                !RawWorkSafety.CandidateAllowed(__0, __result, __2)) __result = null;
        }
    }

    [HarmonyPatch]
    internal static class Patch_RawImmediateFailure
    {
        private static readonly MethodInfo Target = AccessTools.Method(typeof(JobDriver), "EndJobWith", new[] { typeof(JobCondition) });
        public static bool Prepare() => Target != null && RawOwnership.PawnField != null;
        public static MethodBase TargetMethod() => Target;
        public static void Prefix(JobDriver __instance, JobCondition __0)
        {
            var pawn = RawOwnership.PawnField.GetValue(__instance) as Pawn;
            Job job = pawn?.CurJob;
            if (!RawWorkSafety.IsRaw(job) || !RawJobRetryGate.ImmediateFailure(Find.TickManager.TicksGame,
                job.startTick, __0 == JobCondition.Succeeded)) return;
            // Called before vanilla synchronously searches and starts another job.
            RawWorkSafety.RecordFailure(pawn, job, __0.ToString());
        }
    }
}
