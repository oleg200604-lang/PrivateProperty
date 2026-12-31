using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Provenance is part of the existing physical asset record, not another stock ledger.
    internal static class ProductionRouting
    {
        private static bool SignedManufacturing(ProductionOrder o) =>
            o != null && o.status == OrderStatus.Accepted &&
            !o.rawProduction && !o.stockOnly && o.sourceStoreKey == null;

        // When a compatibility overload omits the bill, do not divert possible
        // contract output. This does not attribute or tag a guessed order.
        internal static bool HasContractOnBench(Thing bench, RecipeDef recipe)
        {
            if (bench == null || !bench.Spawned || recipe == null) return false;
            return GameComponent_Orders.Instance?.Orders.Any(o => SignedManufacturing(o) &&
                o.supplierMapId == bench.Map.uniqueID && o.benchIds.Contains(bench.thingIDNumber) &&
                recipe.products?.Any(p => p.thingDef == o.def) == true) == true;
        }

        internal static ProductionOrder ForBill(Thing bench, Bill bill, RecipeDef recipe)
        {
            if (bench == null || !bench.Spawned || bill == null || recipe == null ||
                bill.recipe != recipe || !(bench is Building_WorkTable)) return null;
            var area = PrivateZoneUtility.GetAt(bench.Position, bench.Map);
            var seller = AssetOwnership.OwnerOf(bench);
            if (area == null || seller == null || area.Owner != seller) return null;
            string billId = bill.GetUniqueLoadID();
            return GameComponent_Orders.Instance?.Orders.FirstOrDefault(o =>
                SignedManufacturing(o) && (o.automatic ? o.supplierPawn == seller : OrderUtility.Seller(o) == seller) &&
                o.supplierMapId == bench.Map.uniqueID && o.supplierAreaId == area.id &&
                recipe.products?.Any(p => p.thingDef == o.def) == true &&
                o.billIds.Select((id, i) => new { id, i }).Any(p =>
                    p.id == billId && p.i < o.benchIds.Count && o.benchIds[p.i] == bench.thingIDNumber));
        }

        internal static ProductionOrder ForOutput(Thing t)
        {
            if (t == null || t.Destroyed) return null;
            int id = AssetOwnership.OutputOrderId(t);
            if (id < 0) return null;
            return GameComponent_Orders.Instance?.Orders.FirstOrDefault(o => o.id == id &&
                ProductionRecovery.Manufacturing(o) && o.def == t.def &&
                o.supplierPawn == AssetOwnership.OwnerOf(t) && OrderUtility.SourceValid(o));
        }

        internal static bool CanStack(Thing a, Thing b) =>
            (ForOutput(a)?.id ?? -1) == (ForOutput(b)?.id ?? -1);

        internal static bool Matches(ProductionOrder o, Thing t)
        {
            var tagged = ForOutput(t);
            return tagged == null || tagged == o;
        }

        internal static bool IsExport(ProductionOrder o, IntVec3 cell, Map map, Thing t)
        {
            var area = o.Supplier();
            var store = cell.GetSlotGroup(map)?.parent;
            return area?.map == map && PrivateZoneUtility.GetAt(cell, map) == area &&
                store != null && StorageRoles.RoleOf(store) == StorageRole.Export &&
                store.GetSlotGroup()?.CellsList.All(c => PrivateZoneUtility.GetAt(c, map) == area) == true &&
                store.GetStoreSettings()?.AllowedToAccept(t) == true;
        }

        // Called even for a not-yet-spawned product / a carried stack. A full export
        // does not turn a signed batch into public stock: vanilla may drop it locally.
        internal static bool AllowsStore(Thing t, IntVec3 destination, Map map)
        {
            var order = ForOutput(t);
            return order == null || IsExport(order, destination, map, t);
        }

        internal static void RecordOutput(Thing t, ProductionOrder o)
        {
            if (!ProductionRecovery.Manufacturing(o) || t == null || t.def != o.def || AssetOwnership.OwnerOf(t) != o.supplierPawn ||
                AssetOwnership.OutputOrderId(t) == o.id) return;
            AssetOwnership.SetOutputOrderId(t, o.id);
            o.producedOutputUnits += t.stackCount;
            o.lastOutputTick = Find.TickManager.TicksGame;
        }

        // Explicit recovery for a real, tagged output that vanilla dropped or stored in
        // the wrong slot. No appropriation of old public food and no synthetic stock.
        internal static Job TryHaulOutput(Pawn pawn)
        {
            if (pawn?.Map == null || pawn.carryTracker == null ||
                pawn.carryTracker.CarriedThing != null || pawn.workSettings?.EverWork != true ||
                !pawn.workSettings.WorkIsActive(WorkTypeDefOf.Hauling) ||
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;
            var orders = GameComponent_Orders.Instance?.Orders;
            if (orders == null) return null;
            foreach (var o in orders.Where(ProductionRecovery.Manufacturing).OrderBy(o => o.id))
            {
                var area = o.Supplier();
                if (area?.map != pawn.Map || !OrderUtility.SourceValid(o) ||
                    (area.Owner != pawn && !area.IsEmployee(pawn))) continue;
                foreach (Thing t in pawn.Map.listerThings.ThingsOfDef(o.def))
                {
                    if (!t.Spawned || ForOutput(t) != o || IsExport(o, t.Position, pawn.Map, t) ||
                        t.IsForbidden(pawn) || !pawn.CanReserve(t) ||
                        !pawn.CanReach(t, PathEndMode.Touch, Danger.Some)) continue;
                    foreach (var store in OrderUtility.StoresIn(area, StorageRole.Export))
                    {
                        if (store.GetStoreSettings()?.AllowedToAccept(t) != true) continue;
                        foreach (var cell in store.GetSlotGroup().CellsList)
                        {
                            if (!IsExport(o, cell, pawn.Map, t) || !pawn.CanReserve(cell) ||
                                !pawn.CanReach(cell, PathEndMode.ClosestTouch, Danger.Some) ||
                                !StoreUtility.IsGoodStoreCell(cell, pawn.Map, t, pawn, pawn.Faction)) continue;
                            return HaulAIUtility.HaulToCellStorageJob(pawn, t, cell, false);
                        }
                    }
                }
            }
            return null;
        }

        internal static IEnumerable<Thing> TaggedOnMap(ProductionOrder o)
        {
            var map = o.Supplier()?.map;
            if (map == null) return Enumerable.Empty<Thing>();
            return map.listerThings.ThingsOfDef(o.def).Where(t => t.Spawned && ForOutput(t) == o);
        }
    }
}
