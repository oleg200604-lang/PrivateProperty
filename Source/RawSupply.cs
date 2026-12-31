using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Only designations created by the automation are recorded; manual marks are never adopted.
    public sealed class RawDesignation : IExposable
    {
        public Thing target;
        public DesignationDef def;
        public IntVec3 cell = IntVec3.Invalid;
        public bool cellTarget;
        internal Designation runtime;
        public void ExposeData()
        {
            Scribe_References.Look(ref target, "target");
            Scribe_Defs.Look(ref def, "def");
            Scribe_Values.Look(ref cell, "cell", IntVec3.Invalid);
            Scribe_Values.Look(ref cellTarget, "cellTarget");
        }
    }

    internal static class RawSupply
    {
        internal const int Timeout = GenDate.TicksPerDay * 20;
        private const int TargetLimit = 64;
        // Existing vanilla growing zones are explicit consent to grow crops.
        // Mining, wood cutting and wild harvesting remain behind the separate extraction switch.
        internal static bool Enabled(PropertyArea area) => AutoProduction.Enabled(area) && RawOwnership.Available &&
            (area.autoRawSupply || CropFarm(area));
        // A dedicated growing plot is already a production enterprise. Ordinary storage
        // does not prevent its own harvest from being sold; mixed workshops remain excluded.
        internal static bool CropFarm(PropertyArea area) => area?.map != null && AutoProduction.Enabled(area) &&
            Growing(area).Any() && !OrderUtility.BenchesIn(area).Any();
        private static object Member(object instance, string name)
        {
            if (instance == null) return null;
            var t = instance.GetType();
            return AccessTools.Field(t, name)?.GetValue(instance) ?? AccessTools.Property(t, name)?.GetValue(instance, null);
        }
        private static int Yield(ThingDef raw, bool plant)
        {
            object p = plant ? (object)raw?.plant : raw?.building;
            try { return Math.Max(0, Mathf.FloorToInt(Convert.ToSingle(Member(p, plant ? "harvestYield" : "mineableYield")))); }
            catch (Exception) { return 0; }
        }
        internal static ThingDef Product(Thing target)
        {
            if (target is Plant) return target.def.plant?.harvestedThingDef;
            // Do not transform constructed walls, furniture or buildings into "mines".
            if (target is Mineable && target.def.building?.isNaturalRock == true)
                return Member(target.def.building, "mineableThing") as ThingDef;
            return null;
        }
        private static bool Ripe(Plant plant)
        {
            return Member(plant, "HarvestableNow") is bool ripe && ripe;
        }
        internal static bool PrivatePlot(PropertyArea area) => area != null && area.type != PrivateZoneType.Public && AssetOwnership.ValidOwner(area.Owner);
        internal static bool Authorized(PropertyArea area, Pawn pawn)
        {
            if (!PrivatePlot(area)) return true;
            return pawn != null && pawn.Faction == Faction.OfPlayer && pawn.RaceProps.Humanlike &&
                !pawn.IsPrisoner && (area.Owner == pawn || area.IsEmployee(pawn) ||
                (!area.autoRawSupply && area.IsResident(pawn)));
        }
        internal static bool AllowsNaturalWork(Thing target, Pawn pawn)
        {
            if (target == null || !target.Spawned || Product(target) == null || pawn?.Faction != Faction.OfPlayer ||
                !pawn.RaceProps.Humanlike || pawn.IsPrisoner) return true;
            return Authorized(PrivateZoneUtility.GetAt(target.Position, target.Map), pawn);
        }
        private static readonly MethodInfo CropMethod = AccessTools.Method(typeof(Zone_Growing), "GetPlantDefToGrow", Type.EmptyTypes);
        private static ThingDef Crop(Zone_Growing zone)
        {
            try { return CropMethod?.Invoke(zone, null) as ThingDef ?? Member(zone, "plantDefToGrow") as ThingDef; }
            catch (Exception) { return null; }
        }
        private static IEnumerable<IntVec3> Cells(Zone_Growing zone)
        {
            return Member(zone, "Cells") as IEnumerable<IntVec3> ?? Member(zone, "cells") as IEnumerable<IntVec3> ?? Enumerable.Empty<IntVec3>();
        }
        private static IEnumerable<KeyValuePair<IntVec3, ThingDef>> Growing(PropertyArea area, bool includeDisabled = false)
        {
            foreach (Zone_Growing zone in area.map.zoneManager.AllZones.OfType<Zone_Growing>())
            {
                ThingDef crop = Crop(zone);
                if (crop?.plant?.harvestedThingDef == null) continue;
                // Reflection is per zone, not per cell. Existing vanilla settings are unchanged.
                bool allowed = !(Member(zone, "allowSow") is bool sow) || sow;
                // Require a visible existing vanilla growing zone; never assign/change a crop.
                foreach (IntVec3 c in Cells(zone))
                    if (c.InBounds(area.map) && !c.Fogged(area.map) && PrivateZoneUtility.GetAt(c, area.map) == area &&
                        (includeDisabled || allowed || area.map.thingGrid.ThingsListAt(c).OfType<Plant>().Any()))
                        yield return new KeyValuePair<IntVec3, ThingDef>(c, crop);
            }
        }
        private static IEnumerable<Thing> Natural(PropertyArea area)
        {
            return area.cells.Where(c => c.InBounds(area.map) && !c.Fogged(area.map)).SelectMany(c => area.map.thingGrid.ThingsListAt(c))
                .Where(t => t.Spawned && Product(t) != null && !t.IsForbidden(Faction.OfPlayer)).Distinct();
        }
        internal static IEnumerable<ThingDef> PotentialProducts(PropertyArea area)
        {
            if (!Enabled(area)) return Enumerable.Empty<ThingDef>();
            bool explicitExport = OrderUtility.StoresIn(area, StorageRole.Export).Count > 0;
            if (!explicitExport && !CropFarm(area)) return Enumerable.Empty<ThingDef>();
            return (area.autoRawSupply && explicitExport ? Natural(area).Where(t => SafeUnmarked(t) && (!(t is Plant p) || Ripe(p))).Select(Product) : Enumerable.Empty<ThingDef>())
                .Concat(Growing(area).Select(g => g.Value.plant.harvestedThingDef)).Where(d => d != null && d.BaseMarketValue > 0).Distinct();
        }
        internal static HashSet<ThingDef> FarmCropDefs(PropertyArea area, bool noBenches)
        {
            if (!AutoProduction.Enabled(area) || !noBenches) return new HashSet<ThingDef>();
            return new HashSet<ThingDef>(Growing(area).Select(g => g.Value.plant.harvestedThingDef));
        }
        internal static bool FarmStock(Thing item, PropertyArea area, ISet<ThingDef> cropDefs = null)
        {
            if (item == null || !item.Spawned || item.def.category != ThingCategory.Item ||
                area == null || !AutoProduction.Enabled(area) || item.Map != area.map || AssetOwnership.OwnerOf(item) != area.Owner ||
                item.IsForbidden(Faction.OfPlayer) || BankUtility.IsInVault(item) ||
                StorageRoles.RoleOf(item.Position.GetSlotGroup(area.map)?.parent) != StorageRole.None ||
                PrivateZoneUtility.GetAt(item.Position, area.map) != area) return false;
            // Never expose manufacturing inputs. Match the crop first, then check
            // that the plot is a dedicated farm (not an unrelated workshop).
            return cropDefs != null ? cropDefs.Contains(item.def) :
                Growing(area).Any(g => g.Value.plant.harvestedThingDef == item.def) && !OrderUtility.BenchesIn(area).Any();
        }
        internal static bool CanSupply(PropertyArea area, ThingDef def) => PotentialProducts(area).Contains(def);
        private static DesignationDef Mark(Thing target)
        {
            if (target is Mineable) return DesignationDefOf.Mine;
            // Trees for wood are cut, food/other crops harvested. No automatic clear-cut of unrelated plants.
            return Product(target) == ThingDefOf.WoodLog ? DesignationDefOf.CutPlant : DesignationDefOf.HarvestPlant;
        }
        private static bool IsCellMark(DesignationDef def) => Member(def, "targetType")?.ToString() == "Cell";
        private static Designation Existing(Thing target, DesignationDef def)
        {
            if (target == null || !target.Spawned || def == null) return null;
            return IsCellMark(def) ? target.Map.designationManager.DesignationAt(target.Position, def) :
                target.Map.designationManager.DesignationOn(target, def);
        }
        private static bool SafeUnmarked(Thing target)
        {
            // Mining under a roof can cause collapse; a player's existing mine designation is intentional.
            return !(target is Mineable) || !target.Position.Roofed(target.Map) || Existing(target, DesignationDefOf.Mine) != null;
        }
        internal static bool TryAccept(GameComponent_Orders comp, ProductionOrder o, PropertyArea area, int maxUnits, int quote, Action<int> preview = null, int ceiling = -1)
        {
            if (!Enabled(area) || (!o.internalTransfer && quote > (ceiling >= 0 ? ceiling : o.maxPerUnit)) ||
                comp.Orders.Any(x => AutoProduction.Active(x) && x.status == OrderStatus.Accepted && !x.stockOnly && x.Supplier() == area)) return false;
            var export = OrderUtility.StoresIn(area, StorageRole.Export).FirstOrDefault(p => AutoProduction.HasRoom(p, o.def));
            var growing = Growing(area).Where(g => g.Value.plant.harvestedThingDef == o.def)
                .GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.First().Value);
            // No export role is required for a dedicated farm's grown crop; it may
            // be collected directly from its ordinary stores or freshly harvested field.
            if (export == null && (growing.Count == 0 || !CropFarm(area))) return false;
            // Plan once, based on forecast yield. Actual physical export is the only deliverable stock.
            var marks = new List<KeyValuePair<Thing, DesignationDef>>();
            var grow = new List<IntVec3>();
            var targets = new HashSet<int>();
            long planned = 0;
            foreach (Thing t in Natural(area).Where(t => area.autoRawSupply && export != null && Product(t) == o.def &&
                (!(t is Plant p) || Ripe(p)) && SafeUnmarked(t) && !growing.ContainsKey(t.Position)).OrderBy(t => t.thingIDNumber))
            {
                if (planned >= maxUnits || targets.Count + grow.Count >= TargetLimit) break;
                int yield = Yield(t.def, t is Plant);
                if (yield <= 0) continue;
                DesignationDef mark = Mark(t);
                if (new[] { DesignationDefOf.Mine, DesignationDefOf.CutPlant, DesignationDefOf.HarvestPlant }
                    .Any(d => d != mark && Existing(t, d) != null)) continue;
                targets.Add(t.thingIDNumber);
                if (Existing(t, mark) == null) marks.Add(new KeyValuePair<Thing, DesignationDef>(t, mark));
                planned += yield;
            }
            // Forecast a bounded portion of the growing zone. The recorded empty
            // cells are an order forecast, never a permission to sow or a field quota.
            foreach (var g in growing.OrderBy(x => x.Key.x).ThenBy(x => x.Key.z))
            {
                if (planned >= maxUnits || targets.Count + grow.Count >= TargetLimit) break;
                int yield = Yield(g.Value, true);
                if (yield <= 0) continue;
                Plant p = area.map.thingGrid.ThingsListAt(g.Key).OfType<Plant>().FirstOrDefault();
                if (p != null)
                {
                    if (p.def != g.Value || !targets.Add(p.thingIDNumber)) continue;
                }
                else grow.Add(g.Key);
                planned += yield;
            }
            if (planned <= 0) return false;
            int units = (int)Math.Min(planned, maxUnits);
            if (preview != null) { preview(units); return true; }
            // Record the source before side effects so failed acceptance can clean up its specific marks.
            AutoProduction.Accept(o, area.map, area, area.Owner, units, o.internalTransfer ? 0 : quote, false);
            o.rawProduction = true;
            o.rawTargets.AddRange(targets);
            o.rawGrowCells.AddRange(grow);
            export?.GetStoreSettings()?.filter.SetAllow(o.def, true);
            foreach (var m in marks)
            {
                if (!m.Key.Spawned || Existing(m.Key, m.Value) != null) continue;
                bool cellTarget = IsCellMark(m.Value);
                var d = cellTarget ? new Designation(m.Key.Position, m.Value) : new Designation(m.Key, m.Value);
                var record = new RawDesignation { target = m.Key, def = m.Value, runtime = d, cell = m.Key.Position, cellTarget = cellTarget };
                o.rawMarks.Add(record);
                area.map.designationManager.AddDesignation(d);
            }
            return true;
        }

        internal static void ClearMarks(ProductionOrder o)
        {
            if (o == null || !o.rawProduction) return;
            foreach (RawDesignation record in o.rawMarks)
            {
                if (record?.target == null || !record.target.Spawned || record.def == null ||
                    record.target.Map.uniqueID != o.supplierMapId) continue;
                var manager = record.target.Map.designationManager;
                Designation d = Existing(record.target, record.def);
                // At runtime only remove the exact designation instance we created. On reload
                // the saved target+def identifies the restored vanilla designation.
                if (d != null && (record.runtime == null || ReferenceEquals(d, record.runtime))) manager.RemoveDesignation(d);
            }
            o.rawMarks.Clear();
            o.rawGrowCells.Clear();
            o.rawTargets.Clear();
        }
        internal static void Tick(GameComponent_Orders comp)
        {
            foreach (ProductionOrder o in comp.Orders.Where(x => x.rawProduction && x.status == OrderStatus.Accepted).ToList())
            {
                try
                {
                if (o.InTransit) continue;
                PropertyArea area = o.Supplier();
                if (!Enabled(area)) { OrderUtility.Cancel(o); continue; }
                if (o.ready >= o.Remaining) { ClearMarks(o); continue; }
                if (o.ready == 0 && AutoProduction.TryReplaceStalledRaw(comp, o)) continue;
                var grow = Growing(area).Where(g => g.Value.plant.harvestedThingDef == o.def).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.First().Value);
                // Once the forecast cell is planted, remove it from this contract's
                // outstanding forecast. The vanilla growing zone remains active.
                o.rawGrowCells.RemoveAll(c => !grow.ContainsKey(c) || area.map.thingGrid.ThingsListAt(c).OfType<Plant>().Any());
                foreach (RawDesignation record in o.rawMarks.ToList())
                {
                    if (record.target == null || !record.target.Spawned) { o.rawMarks.Remove(record); continue; }
                    var manager = record.target.Map.designationManager;
                    Designation d = Existing(record.target, record.def);
                    if (d == null || (record.runtime != null && !ReferenceEquals(d, record.runtime))) { o.rawMarks.Remove(record); continue; }
                    if (record.runtime == null) record.runtime = d;
                    // If the plot changed, remove only our designation.
                    if (record.target.Map != area.map || PrivateZoneUtility.GetAt(record.target.Position, area.map) != area)
                    { manager.RemoveDesignation(d); o.rawMarks.Remove(record); }
                }
                }
                catch (Exception e)
                {
                    Log.Warning("[PrivateProperty] v24 raw contract scan failed: " + e.GetBaseException().Message);
                    OrderUtility.Cancel(o);
                }
            }
        }

        // Raw goods loose on the managed plot prefer its explicit output store while a contract
        // is unfilled. Never requisition ingredients already stored or items of a foreign owner.
        internal static bool AllowsExportRouting(Thing item, IntVec3 destination, Map map)
        {
            if (item == null || !item.Spawned || item.Map != map || item.def.category != ThingCategory.Item ||
                item.IsInAnyStorage() || AssetOwnership.OwnerOf(item) == null) return true;
            PropertyArea area = PrivateZoneUtility.GetAt(item.Position, map);
            if (!Enabled(area) || area.Owner != AssetOwnership.OwnerOf(item)) return true;
            var orders = GameComponent_Orders.Instance?.Orders;
            bool crop = FarmStock(item, area);
            bool pending = orders?.Any(o => o.rawProduction && o.status == OrderStatus.Accepted &&
                AutoProduction.Active(o) && o.Supplier() == area && o.def == item.def && o.ready < o.Remaining) == true;
            if (!crop && !pending) return true;
            var exports = OrderUtility.StoresIn(area, StorageRole.Export).Where(p =>
                p.GetStoreSettings()?.AllowedToAccept(item) == true && AutoProduction.HasRoom(p, item.def)).ToList();
            if (exports.Count > 0) return exports.Contains(destination.GetSlotGroup(map)?.parent);
            // Normal dedicated farm storage is a valid alternative; never commandeer a
            // workshop input store, public goods, or change the player's ordinary filters.
            var normal = crop ? OrderUtility.StoresIn(area, StorageRole.None).Where(p =>
                p.GetStoreSettings()?.AllowedToAccept(item) == true && AutoProduction.HasRoom(p, item.def)).ToList() :
                new List<ISlotGroupParent>();
            return normal.Count == 0 || normal.Contains(destination.GetSlotGroup(map)?.parent);
        }
        private static bool CropWork(IntVec3 cell, ThingDef crop, Map map)
        {
            var plant = map.thingGrid.ThingsListAt(cell).OfType<Plant>().FirstOrDefault();
            if (plant != null) return plant.def == crop && Ripe(plant);
            // Diagnostics may include entirely disabled zones; no sowing
            // work is forecast for them. The real scanner remains authoritative.
            var zone = map.zoneManager.ZoneAt(cell) as Zone_Growing;
            if (zone == null || Member(zone, "allowSow") is bool sow && !sow) return false;
            return map.fertilityGrid.FertilityAt(cell) >= crop.plant.fertilityMin &&
                PlantUtility.GrowthSeasonNow(cell, map, crop);
        }

        internal static string DescribeFarm(PropertyArea area)
        {
            if (area?.map == null || !PrivatePlot(area)) return null;
            var plots = Growing(area, includeDisabled: true).ToList();
            if (plots.Count == 0) return null;
            var plants = plots.Select(g => area.map.thingGrid.ThingsListAt(g.Key).OfType<Plant>()
                .FirstOrDefault(p => p.def == g.Value)).ToList();
            int planted = plants.Count(p => p != null);
            int ripe = plants.Count(p => p != null && Ripe(p));
            int todo = plots.Count(g => CropWork(g.Key, g.Value, area.map));
            int sowEnabled = plots.Count(g => !(Member(area.map.zoneManager.ZoneAt(g.Key), "allowSow") is bool sow) || sow);
            var growingWork = DefDatabase<WorkTypeDef>.GetNamedSilentFail("Growing");
            int growers = new[] { area.Owner }.Concat(area.Employees.Select(e => e.pawn)).Distinct().Count(p =>
                p != null && !p.Dead && !p.Downed && p.Spawned && p.Map == area.map &&
                growingWork != null && p.workSettings?.EverWork == true && p.workSettings.WorkIsActive(growingWork) &&
                !p.WorkTypeIsDisabled(growingWork));
            int orders = GameComponent_Orders.Instance?.Orders.Count(o => o.rawProduction &&
                AutoProduction.Active(o) && o.Supplier() == area) ?? 0;
            return "PP_FarmDiagnostics".Translate(area.label, area.Owner.LabelShort,
                string.Join(", ", plots.Select(g => g.Value.plant.harvestedThingDef.LabelCap.ToString()).Distinct()),
                plots.Count, sowEnabled, planted, ripe, todo, growers, orders).ToString();
        }

        internal static IEnumerable<(string workType, int tasks)> RecruitmentWork(PropertyArea area)
        {
            if (!Enabled(area)) yield break;
            var orders = GameComponent_Orders.Instance?.Orders.Where(o => o.rawProduction &&
                o.status == OrderStatus.Accepted && o.Supplier() == area && o.ready < o.Remaining).ToList();
            var crops = new HashSet<IntVec3>();
            var cutting = new HashSet<IntVec3>();
            var mining = new HashSet<IntVec3>();
            // Count standing crop work independently of contracts; avoid hiring
            // for empty frozen or infertile soil and don't count growing plants.
            // These are estimates: actual jobs require the vanilla work giver.
            foreach (var g in Growing(area))
                if (CropWork(g.Key, g.Value, area.map)) crops.Add(g.Key);
            foreach (var o in orders ?? new List<ProductionOrder>())
            {
                foreach (var mark in o.rawMarks)
                {
                    var t = mark.target;
                    if (t == null || !t.Spawned || t.Map != area.map || PrivateZoneUtility.GetAt(t.Position, area.map) != area) continue;
                    if (t is Mineable) mining.Add(t.Position);
                    else if (t is Plant && mark.def == DesignationDefOf.CutPlant) cutting.Add(t.Position);
                    else if (t is Plant p && Ripe(p)) crops.Add(t.Position);
                }
            }
            if (crops.Count > 0) yield return ("Growing", crops.Count);
            if (cutting.Count > 0) yield return ("PlantCutting", cutting.Count);
            if (mining.Count > 0) yield return ("Mining", mining.Count);
        }

        internal static float Backlog(PropertyArea area)
        {
            if (!Enabled(area)) return 0f;
            // A standing vanilla field can have real work even when no customer
            // has placed a raw contract. This also lets its owner enter FindJob.
            if (Growing(area).Any(g => CropWork(g.Key, g.Value, area.map))) return 3f;
            var orders = GameComponent_Orders.Instance?.Orders;
            if (orders == null) return 0f;
            return orders.Any(o => o.rawProduction && o.status == OrderStatus.Accepted && AutoProduction.Active(o) &&
                o.Supplier() == area && o.ready < o.Remaining &&
                (o.rawGrowCells.Count > 0 || o.rawMarks.Any(m => m.target != null && m.target.Spawned) ||
                 area.cells.Any(c => c.InBounds(area.map) && area.map.thingGrid.ThingsListAt(c).Any(t => Product(t) == o.def &&
                     (t is Plant p && Ripe(p) || t is Mineable && Existing(t, DesignationDefOf.Mine) != null))))) ? 3f : 0f;
        }
        internal static bool CanSow(Pawn pawn, IntVec3 cell, bool forced)
        {
            if (pawn?.Map == null || pawn.Faction != Faction.OfPlayer) return true;
            if (!cell.InBounds(pawn.Map)) return false;
            PropertyArea area = PrivateZoneUtility.GetAt(cell, pawn.Map);
            // A vanilla growing zone is a standing instruction, not a just-in-time
            // manufacturing bill. Neither an accepted order nor the extraction
            // switch may veto sowing. Vanilla still decides crop, season, soil,
            // sow toggle, work priorities, skill, path and reservation. Force
            // cannot bypass private property rights.
            return Authorized(area, pawn) && PrivateZoneUtility.CanAccess(area, pawn);
        }
        internal static void NoteSown(Pawn pawn, IntVec3 cell, ThingDef crop)
        {
            if (pawn?.Map == null || crop?.plant?.harvestedThingDef == null) return;
            PropertyArea area = PrivateZoneUtility.GetAt(cell, pawn.Map);
            var orders = GameComponent_Orders.Instance?.Orders;
            if (orders == null) return;
            foreach (ProductionOrder o in orders.Where(o => o.rawProduction && AutoProduction.Active(o) && o.Supplier() == area &&
                o.def == crop.plant.harvestedThingDef))
                o.rawGrowCells.Remove(cell);
        }
    }

    // Guard the existing vanilla sowing job; the game still checks season, fertility, work priority and permissions.
    [HarmonyPatch]
    internal static class RawSow
    {
        private static readonly Type SowType = AccessTools.TypeByName("RimWorld.WorkGiver_GrowerSow");
        private static readonly MethodInfo Target = SowType == null ? null : AccessTools.Method(SowType, "JobOnCell",
            new[] { typeof(Pawn), typeof(IntVec3), typeof(bool) });
        public static bool Prepare() => Target != null;
        public static MethodBase TargetMethod() => Target;
        public static void Postfix(object __instance, Pawn __0, IntVec3 __1, bool __2, ref Job __result)
        {
            if (__result != null && SowType.IsInstanceOfType(__instance) && !RawSupply.CanSow(__0, __1, __2)) __result = null;
        }
    }
}
