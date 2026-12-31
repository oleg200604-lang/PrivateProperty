using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // One physical order remains the source of truth. No new contract, payment or virtual stock.
    internal static class ProductionRecovery
    {
        internal static bool Manufacturing(ProductionOrder o) =>
            o != null && o.automatic && o.status == OrderStatus.Accepted && o.Remaining > 0 &&
            !o.rawProduction && !o.stockOnly && o.sourceStoreKey == null;

        private static bool OutputMatches(ProductionOrder o, Thing t, Pawn seller) =>
            t != null && !t.Destroyed && t.def == o.def && AssetOwnership.OwnerOf(t) == seller &&
            SupplierCompetition.Matches(o, t) && OrderUtility.AcceptsActual(o, t);

        // Finished goods outside export are real, but not yet available to the buyer.
        // Never count personal inventory as contract stock.
        internal static long PendingOutput(ProductionOrder o)
        {
            var area = o.Supplier();
            var seller = OrderUtility.Seller(o);
            if (area?.map == null || seller == null) return 0;
            var map = area.map;
            long loose = map.listerThings.ThingsOfDef(o.def).Where(t => t.Spawned &&
                (PrivateZoneUtility.GetAt(t.Position, map) == area || ProductionRouting.ForOutput(t) == o) &&
                !ProductionRouting.IsExport(o, t.Position, map, t) &&
                !BankUtility.IsInVault(t) && OutputMatches(o, t, seller)).Sum(t => (long)t.stackCount);
            long carried = map.mapPawns.FreeColonistsSpawned.Where(p => p == seller || area.IsEmployee(p))
                .Select(p => p.carryTracker?.CarriedThing).Where(t => OutputMatches(o, t, seller))
                .Distinct().Sum(t => (long)t.stackCount);
            return loose + carried;
        }

        // Called only after the normal FIFO allocation computed this order's ready count.
        // Re-enable an exhausted generated count-mode bill, not an arbitrary player bill.
        internal static void Reconcile(ProductionOrder o, int now)
        {
            if (!Manufacturing(o) || o.InTransit || o.ready >= o.Remaining ||
                !OrderUtility.BuyerStoreValid(o) || !OrderUtility.SourceValid(o)) return;
            var area = o.Supplier();
            if (!AutoProduction.Enabled(area)) return;
            var bills = ProductionWorkforce.ContractBills(o).ToList();
            if (bills.Count == 0) return; // deletion is not consent to recreate a bill
            if (bills.Any(b => b.bill.repeatMode != BillRepeatModeDefOf.RepeatCount ||
                b.bill.suspended || b.bill.repeatCount > 0)) return;
            // DoBill may still be depositing its final output after decrementing repeatCount.
            if (area.map.mapPawns.FreeColonistsSpawned.Any(p => p.CurJob?.def?.defName == "DoBill" &&
                bills.Any(b => p.CurJob.targetA.Thing == b.bench))) return;
            long pending = PendingOutput(o);
            if ((long)o.ready + pending >= o.Remaining)
            {
                o.planningReason = "PP_OrderWaitingOutputRouting";
                return;
            }
            // Only choose a usable, original generated bill. Keep signed price, ingredients,
            // allocated product and all previous payments unchanged.
            foreach (var b in bills)
            {
                var recipe = b.bill.recipe;
                if (recipe == null || !recipe.AvailableNow || recipe.products == null || recipe.products.Count != 1 ||
                    recipe.products[0].thingDef != o.def || recipe.products[0].count <= 0 ||
                    !ProductionWorkforce.CanMake(area, b.bench, recipe, out _)) continue;
                if (!OrderUtility.StoresIn(area, StorageRole.Export).Any(p =>
                    p.GetStoreSettings()?.filter.Allows(o.def) == true && AutoProduction.HasRoom(p, o.def)))
                {
                    o.planningReason = "PP_OrderBlockedExport";
                    return;
                }
                int runs = ProductionRecoveryMath.MissingRuns(o.Remaining, o.ready, pending, recipe.products[0].count, AutoProduction.MaxRuns);
                if (runs <= 0) return;
                b.bill.repeatCount = runs;
                o.rearmCount++;
                o.lastRearmTick = now;
                o.planningReason = "PP_OrderRearmedProduction";
                o.planningDetail = null;
                // Do not advance lastProgressTick merely for scheduling again. Timeout still
                // releases a permanently unproductive contract. Ingredient demand uses this bill.
                return;
            }
            o.planningReason = "PP_OrderBlockedWorkforce";
        }

        // Loose, matching workshop output should be hauled to the export pile, not back
        // into an input store, only while an actual pending manufacturing contract exists.
        private static bool PendingLoose(Thing item, PropertyArea area)
        {
            if (area?.map == null || !AutoProduction.Enabled(area) || item == null ||
                !item.Spawned || item.IsInAnyStorage() || AssetOwnership.OwnerOf(item) != area.Owner) return false;
            return GameComponent_Orders.Instance?.Orders.Any(o => Manufacturing(o) && o.Supplier() == area &&
                o.ready < o.Remaining && OutputMatches(o, item, area.Owner)) == true;
        }

        internal static bool AllowsExportRouting(Thing item, IntVec3 destination, Map map)
        {
            if (item == null || !item.Spawned || item.Map != map || item.def.category != ThingCategory.Item ||
                item.IsInAnyStorage()) return true;
            var area = PrivateZoneUtility.GetAt(item.Position, map);
            if (!PendingLoose(item, area)) return true;
            var exports = OrderUtility.StoresIn(area, StorageRole.Export).Where(p =>
                p.GetStoreSettings()?.AllowedToAccept(item) == true && AutoProduction.HasRoom(p, item.def)).ToList();
            return exports.Count == 0 || exports.Contains(destination.GetSlotGroup(map)?.parent);
        }

        // A signed sale is distinct from the seller's personal pantry. A hungry seller
        // can still eat its own food in an emergency; any loss will be reconciled above.
        internal static bool ReservedFood(Thing item, Pawn pawn)
        {
            if (pawn?.needs?.food == null || pawn.Faction != Faction.OfPlayer ||
                pawn.needs.food.CurLevelPercentage <= .30f || item == null || !item.Spawned ||
                !FoodPriority.IsFood(item.def) || !AssetOwnership.CanUse(item, pawn)) return false;
            if (ProductionRouting.ForOutput(item) != null) return true;
            var area = PrivateZoneUtility.GetAt(item.Position, item.Map);
            if (area?.Owner == null || area.Owner != AssetOwnership.OwnerOf(item) || !AutoProduction.Enabled(area)) return false;
            if (PendingLoose(item, area)) return true;
            if (StorageRoles.RoleOf(item.Position.GetSlotGroup(item.Map)?.parent) != StorageRole.Export) return false;
            var orders = GameComponent_Orders.Instance?.Orders;
            if (orders == null) return false;
            // Reuse live FIFO allocation. Do not rely on stale ready or introduce new ownership.
            return orders.Any(o => Manufacturing(o) && o.Supplier() == area && o.def == item.def &&
                OrderUtility.AllocatedFor(o, item) > 0);
        }
    }

    // Scoped to the vanilla food job search only. Never forbids order delivery,
    // manual hauling, or bill ingredient access. Restored even if another patch throws.
    internal static class ContractFoodSearch
    {
        [ThreadStatic] private static Pawn current;
        internal static Pawn Enter(Pawn pawn)
        {
            Pawn old = current;
            current = pawn;
            return old;
        }
        internal static void Restore(Pawn old) => current = old;
        internal static bool Blocks(Thing t, Pawn pawn) =>
            current != null && current == pawn && ProductionRecovery.ReservedFood(t, pawn);
    }
}
