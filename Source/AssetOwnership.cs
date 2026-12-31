using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // One entry per physical Thing (a stack has exactly one owner). Null owner = colony.
    // The record is independent of the map, zone, carrier and stack's position.
    public sealed class AssetRecord : IExposable
    {
        public Thing thing;
        public Pawn owner;
        public int outputOrderId = -1;
        public OutputOwnerMode benchOutputMode = OutputOwnerMode.Workbench;
        public Pawn benchOutputRecipient;
        public List<BillOutputOwner> billOutputOwners;
        public void ExposeData()
        {
            Scribe_References.Look(ref thing, "thing");
            Scribe_References.Look(ref owner, "owner");
            Scribe_Values.Look(ref outputOrderId, "outputOrderIdV44", -1);
            // Only worktables need these settings. Existing v44 entries load with
            // Workbench mode and no override, including old public worktables.
            Scribe_Values.Look(ref benchOutputMode, "benchOutputModeV45", OutputOwnerMode.Workbench);
            Scribe_References.Look(ref benchOutputRecipient, "benchOutputRecipientV45");
            Scribe_Collections.Look(ref billOutputOwners, "billOutputOwnersV45", LookMode.Deep);
        }
    }

    public sealed class GameComponent_Assets : GameComponent
    {
        private List<AssetRecord> saved = new List<AssetRecord>();
        // Thing identity must remain stable across PostMake, SpawnSetup and carrying.
        private sealed class ThingReferenceComparer : IEqualityComparer<Thing>
        {
            public bool Equals(Thing a, Thing b) => ReferenceEquals(a, b);
            public int GetHashCode(Thing t) => RuntimeHelpers.GetHashCode(t);
        }
        private readonly Dictionary<Thing, AssetRecord> records =
            new Dictionary<Thing, AssetRecord>(new ThingReferenceComparer());
        private bool migrated;
        public GameComponent_Assets(Game game) { }
        public static GameComponent_Assets Instance => Current.Game?.GetComponent<GameComponent_Assets>();
        internal bool Migrated => migrated;
        internal bool TryGet(Thing t, out AssetRecord record)
        {
            t = AssetOwnership.Canonical(t);
            record = null;
            return t != null && records.TryGetValue(t, out record);
        }

        internal void Set(Thing t, Pawn owner)
        {
            t = AssetOwnership.Canonical(t);
            if (!AssetOwnership.Trackable(t) || t.Destroyed) return;
            if (!records.TryGetValue(t, out AssetRecord record))
                records[t] = record = new AssetRecord { thing = t };
            Pawn previous = record.owner;
            record.owner = AssetOwnership.ValidOwner(owner) ? owner : null;
            if (previous != record.owner)
            {
                LedgerUtility.Invalidate(previous);
                LedgerUtility.Invalidate(record.owner);
            }
        }

        public IEnumerable<Thing> OwnedBy(Pawn pawn)
        {
            if (pawn == null) yield break;
            foreach (AssetRecord r in records.Values)
                if (r.owner == pawn && r.thing != null && !r.thing.Destroyed)
                    yield return r.thing;
        }

        // v18 migration: freeze the old territorial ownership, once; never infer it again
        // for existing objects. A fresh game follows the same initialization.
        public void EnsureMigrated()
        {
            if (migrated || Scribe.mode != LoadSaveMode.Inactive) return;
            foreach (Map map in Find.Maps)
            {
                foreach (PropertyArea area in MapComponent_Properties.Of(map)?.properties ?? new List<PropertyArea>())
                    foreach (Thing t in AssetOwnership.InArea(area))
                        if (!TryGet(t, out _)) Set(t, AssetOwnership.LegacyOwner(t));
                foreach (Pawn p in map.mapPawns.FreeColonists)
                {
                    if (p.inventory != null)
                        foreach (Thing t in p.inventory.innerContainer)
                            if (!TryGet(t, out _)) Set(t, p);
                    if (p.equipment != null)
                        foreach (Thing t in p.equipment.AllEquipmentListForReading)
                            if (!TryGet(t, out _)) Set(t, p);
                    if (p.apparel != null)
                        foreach (Thing t in p.apparel.WornApparel)
                            if (!TryGet(t, out _)) Set(t, p);
                }
            }
            migrated = true;
        }

        public override void LoadedGame()
        {
            EnsureMigrated();
        }

        public override void GameComponentTick()
        {
            EnsureMigrated();
            if (Find.TickManager.TicksGame % 2500 != 0) return;
            foreach (var pair in records.ToList())
            {
                if (pair.Key.Destroyed) { LedgerUtility.Invalidate(pair.Value.owner); records.Remove(pair.Key); continue; }
                if (pair.Value.owner != null && !AssetOwnership.ValidOwner(pair.Value.owner))
                    Set(pair.Key, null);
            }
        }

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                foreach (AssetRecord record in records.Values)
                    if (record.billOutputOwners != null) OutputOwnership.Prune(record);
                saved = records.Values.Where(r => r.thing != null && !r.thing.Destroyed &&
                    (r.thing.Spawned || r.thing.holdingOwner != null)).ToList();
            }
            Scribe_Values.Look(ref migrated, "assetOwnershipMigrated", false);
            Scribe_Collections.Look(ref saved, "assetOwnershipRecords", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                records.Clear();
                foreach (AssetRecord r in saved ?? new List<AssetRecord>())
                    if (r?.thing != null && !r.thing.Destroyed && AssetOwnership.Trackable(r.thing))
                        records[r.thing] = r;
                saved = new List<AssetRecord>();
            }
        }
    }

    public static class AssetOwnership
    {
        public static bool ValidOwner(Pawn p) => p != null && !p.Dead && !p.Destroyed;
        // Minification is a wrapper around the same physical building, not a transfer.
        public static Thing Canonical(Thing t) => t is MinifiedThing m && m.InnerThing != null ? m.InnerThing : t;
        public static bool Trackable(Thing t) => t != null && (t.def.category == ThingCategory.Item ||
            (t.def.category == ThingCategory.Building && t.def.building != null &&
            !t.def.building.isNaturalRock && t.Faction == Faction.OfPlayer));

        public static Pawn LegacyOwner(Thing t)
        {
            if (!Trackable(t) || !t.Spawned || BankUtility.IsInVault(t)) return null;
            Pawn p = PrivateZoneUtility.GetAt(t.Position, t.Map)?.Owner;
            return ValidOwner(p) ? p : null;
        }

        public static Pawn OwnerOf(Thing t)
        {
            if (!Trackable(t)) return null;
            var registry = GameComponent_Assets.Instance;
            if (registry != null && registry.TryGet(t, out AssetRecord r))
                return ValidOwner(r.owner) ? r.owner : null;
            return registry != null && !registry.Migrated ? LegacyOwner(t) : null;
        }

        public static void SetOwner(Thing t, Pawn owner) => GameComponent_Assets.Instance?.Set(t, owner);

        internal static int OutputOrderId(Thing t)
        {
            var registry = GameComponent_Assets.Instance;
            return registry != null && registry.TryGet(t, out var r) ? r.outputOrderId : -1;
        }

        internal static void SetOutputOrderId(Thing t, int id)
        {
            var registry = GameComponent_Assets.Instance;
            if (registry != null && registry.TryGet(t, out var r)) r.outputOrderId = id;
        }

        public static void Remember(Thing t)
        {
            var registry = GameComponent_Assets.Instance;
            if (registry == null || !Trackable(t) || Scribe.mode != LoadSaveMode.Inactive) return;
            if (!registry.TryGet(t, out _)) registry.Set(t, OwnerOf(t));
        }

        public static IEnumerable<Thing> InArea(PropertyArea area)
        {
            var seen = new HashSet<Thing>();
            if (area?.map == null) yield break;
            foreach (IntVec3 c in area.cells)
                if (c.InBounds(area.map))
                    foreach (Thing t in area.map.thingGrid.ThingsListAt(c))
                        if (t.Position == c && Trackable(t) && seen.Add(t) && !BankUtility.IsInVault(t))
                            yield return t;
        }

        // Reassign only assets of the former owner physically anchored in the transferred land.
        // Foreign assets and bank reserves never change hands with the land.
        public static void TransferArea(PropertyArea area, Pawn previous, Pawn next)
        {
            foreach (Thing t in InArea(area))
                if (OwnerOf(t) == previous) SetOwner(t, next);
        }

        public static bool SameOwner(Thing a, Thing b) => OwnerOf(a) == OwnerOf(b);

        public static bool CanUse(Thing t, Pawn pawn)
        {
            if (!Trackable(t) || pawn == null || pawn.Faction != Faction.OfPlayer || !pawn.RaceProps.Humanlike || pawn.IsPrisoner)
                return true;
            if (BankUtility.IsInVault(t)) return false;
            Pawn owner = OwnerOf(t);
            if (owner == null || owner == pawn) return true;
            if (t.Spawned)
            {
                PropertyArea a = PrivateZoneUtility.GetAt(t.Position, t.Map);
                if (a?.Owner == owner)
                {
                    if (a.IsResident(pawn) || a.IsEmployee(pawn)) return true;
                    // Guests may use furnishings, but may not take merchandise or resources.
                    if (t.def.category == ThingCategory.Building && a.HasValidPass(pawn)) return true;
                }
                if (t.def.category == ThingCategory.Building && EmergencyUtility.IsActive(t.Map)) return true;
            }
            return false;
        }
    }

    // Patch the vanilla base implementation and declared ThingWithComps overrides.
    // Signatures are discovered, rather than relying on argument names.
    internal static class AssetPatchTargets
    {
        public static IEnumerable<MethodBase> Methods(string name, Type result, Type first)
        {
            foreach (Type type in new[] { typeof(Thing), typeof(ThingWithComps) })
                foreach (MethodInfo m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var p = m.GetParameters();
                    if (m.Name == name && !m.IsAbstract && m.ReturnType == result && p.Length > 0 && p[0].ParameterType == first)
                        yield return m;
                }
        }
    }

    [HarmonyPatch]
    public static class Patch_AssetSplit
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (AssetPatchTargets.Methods("SplitOff", typeof(Thing), typeof(int)).Any()) return true;
            Log.Error("[PrivateProperty] Missing SplitOff ownership patch; stack ownership cannot be guaranteed.");
            return false;
        }
        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => AssetPatchTargets.Methods("SplitOff", typeof(Thing), typeof(int));
        public static void Prefix(Thing __instance, out (Pawn owner, int outputOrderId) __state)
        {
            AssetOwnership.Remember(__instance);
            __state = (AssetOwnership.OwnerOf(__instance), AssetOwnership.OutputOrderId(__instance));
        }
        public static void Postfix(Thing __result, (Pawn owner, int outputOrderId) __state)
        {
            if (Scribe.mode != LoadSaveMode.Inactive) return;
            AssetOwnership.SetOwner(__result, __state.owner);
            AssetOwnership.SetOutputOrderId(__result, __state.outputOrderId);
        }
    }

    [HarmonyPatch]
    public static class Patch_AssetCanStack
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (AssetPatchTargets.Methods("CanStackWith", typeof(bool), typeof(Thing)).Any()) return true;
            Log.Error("[PrivateProperty] Missing CanStackWith ownership patch; stack ownership cannot be guaranteed.");
            return false;
        }
        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => AssetPatchTargets.Methods("CanStackWith", typeof(bool), typeof(Thing));
        public static void Postfix(Thing __instance, Thing __0, ref bool __result)
        {
            if (__result && (!AssetOwnership.SameOwner(__instance, __0) || !ProductionRouting.CanStack(__instance, __0))) __result = false;
        }
    }

    [HarmonyPatch]
    public static class Patch_AssetAbsorb
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (AssetPatchTargets.Methods("TryAbsorbStack", typeof(bool), typeof(Thing)).Any()) return true;
            Log.Error("[PrivateProperty] Missing TryAbsorbStack ownership patch; stack ownership cannot be guaranteed.");
            return false;
        }
        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => AssetPatchTargets.Methods("TryAbsorbStack", typeof(bool), typeof(Thing));
        public static bool Prefix(Thing __instance, Thing __0, ref bool __result)
        {
            if (AssetOwnership.SameOwner(__instance, __0) && ProductionRouting.CanStack(__instance, __0)) return true;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.DeSpawn))]
    public static class Patch_AssetDespawn
    {
        public static void Prefix(Thing __instance) => AssetOwnership.Remember(__instance);
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.SpawnSetup))]
    public static class Patch_AssetSpawn
    {
        public static void Postfix(Thing __instance, bool respawningAfterLoad)
        {
            var r = GameComponent_Assets.Instance;
            if (r == null || respawningAfterLoad || Scribe.mode != LoadSaveMode.Inactive || !AssetOwnership.Trackable(__instance)) return;
            // Unknown items fail closed to colony ownership; only actual new buildings
            // inherit the plot owner. Recipe products are assigned before placement.
            if (!r.TryGet(__instance, out _))
                r.Set(__instance, __instance.def.category == ThingCategory.Building ? AssetOwnership.LegacyOwner(__instance) : null);
        }
    }

    // Production outputs belong to the owner of the actual workbench, even when placed outside its territory.
    [HarmonyPatch]
    public static class Patch_AssetRecipe
    {
        private static IEnumerable<MethodBase> Targets() => typeof(GenRecipe)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(m => m.Name == "MakeRecipeProducts" && m.ReturnType == typeof(IEnumerable<Thing>));
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (Targets().Any()) return true;
            Log.Warning("[PrivateProperty] Recipe ownership hook unavailable.");
            return false;
        }
        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => Targets();
        public static void Postfix(object[] __args, ref IEnumerable<Thing> __result)
        {
            if (__result == null || Scribe.mode != LoadSaveMode.Inactive) return;
            RecipeDef recipe = __args.OfType<RecipeDef>().FirstOrDefault();
            Pawn worker = __args.OfType<Pawn>().FirstOrDefault(p => p.CurJob?.def?.defName == "DoBill" &&
                p.CurJob.bill != null && p.CurJob.bill.recipe == recipe);
            Thing bench = __args.OfType<Thing>().FirstOrDefault(t => t is IBillGiver);
            Thing jobBench = worker?.CurJob?.targetA.Thing;
            // Some 1.7 recipe calls no longer pass a physical IBillGiver.
            // Use the executing bill and its actual worktable, never the drop cell.
            if (bench == null && jobBench is Building_WorkTable) bench = jobBench;
            if (bench == null || !AssetOwnership.Trackable(bench)) return;
            Bill bill = __args.OfType<Bill>().FirstOrDefault() ??
                (bench == jobBench ? worker?.CurJob?.bill : null);
            var order = ProductionRouting.ForBill(bench, bill, recipe);
            // Use the provided worker when the actual recipe call has no DoBill job
            // (compatibility with modded worktables). Never use a worker to guess the bench.
            Pawn actualWorker = worker ?? __args.OfType<Pawn>().FirstOrDefault();
            Pawn outputOwner = OutputOwnership.Resolve(bench, bill, recipe, actualWorker, order);
            __result = Assign(__result, outputOwner, order);
        }
        private static IEnumerable<Thing> Assign(IEnumerable<Thing> products, Pawn owner, ProductionOrder order)
        {
            foreach (Thing t in products)
            {
                AssetOwnership.SetOwner(t, owner);
                ProductionRouting.RecordOutput(t, order);
                yield return t;
            }
        }
    }
}
