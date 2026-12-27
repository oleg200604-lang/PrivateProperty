using System;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    internal static class TransactionBudget
    {
        // Open automatic orders may be released for very hungry colonists; accepted and manual
        // commitments are protected. Internal transfers do not consume money.
        internal static bool EmergencyFood(Pawn pawn, Thing thing) =>
            pawn?.needs?.food != null && pawn.needs.food.CurLevelPercentage <= .30f &&
            thing?.def.IsNutritionGivingIngestible == true && !thing.def.IsDrug;

        private static bool Reserved(ProductionOrder o, Pawn payer, ProductionOrder except) =>
            o != except && AutoProduction.Active(o) && !o.internalTransfer && o.buyerPawn == payer;

        private static bool Releasable(ProductionOrder o) =>
            o.automatic && o.status == OrderStatus.Open && o.parentOrderId < 0;

        internal static long Available(Pawn payer, ProductionOrder except = null, bool emergencyFood = false)
        {
            var bank = GameComponent_Bank.Instance;
            if (bank == null || payer != null && !AssetOwnership.ValidOwner(payer)) return 0;
            long left = payer == null ? bank.ColonySilver : bank.Balance(payer, ThingDefOf.Silver);
            var comp = GameComponent_Orders.Instance;
            if (comp == null) return left;
            foreach (var o in comp.Orders)
            {
                if (!Reserved(o, payer, except) || emergencyFood && Releasable(o)) continue;
                int price = o.status == OrderStatus.Accepted ? o.agreedPerUnit : o.maxPerUnit;
                left = Math.Max(0, left - (long)Math.Max(0, price) * o.Remaining);
            }
            return left;
        }

        // Called only after successful emergency checkout. No cancellation on a failed purchase.
        internal static void ReleaseOpenAfterFood(Pawn payer)
        {
            var comp = GameComponent_Orders.Instance;
            var bank = GameComponent_Bank.Instance;
            if (payer == null || comp == null || bank == null) return;
            long reserved = comp.Orders.Where(o => Reserved(o, payer, null))
                .Sum(o => (long)Math.Max(0, o.status == OrderStatus.Accepted ? o.agreedPerUnit : o.maxPerUnit) * o.Remaining);
            foreach (var o in comp.Orders.Where(o => Reserved(o, payer, null) && Releasable(o)).OrderByDescending(o => o.id).ToList())
            {
                if (reserved <= bank.Balance(payer, ThingDefOf.Silver)) break;
                long cost = (long)Math.Max(0, o.maxPerUnit) * o.Remaining;
                try { OrderUtility.Cancel(o); }
                catch (Exception e) { Log.Error("[PrivateProperty] Emergency order release failed: " + e.GetBaseException().Message); continue; }
                reserved -= cost;
            }
        }
    }
}
