using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // A read-only hiring snapshot derived from existing contracts, real active bills
    // and owned stock. No invented orders, shifts, wages or second payroll.
    internal sealed class RecruitmentPlan
    {
        private readonly PropertyArea area;
        private readonly List<Func<Pawn, bool>> slots = new List<Func<Pawn, bool>>();
        internal int cooks, raw, deliveries, hauling;
        internal int Count => slots.Count;
        private RecruitmentPlan(PropertyArea area) { this.area = area; }

        private bool Available(Pawn p) => p != null && !p.Dead && !p.Downed && p.Spawned && p.Map == area.map &&
            p.Faction == Faction.OfPlayer && p.RaceProps.Humanlike && !p.IsPrisoner && p.workSettings?.EverWork == true;
        private static bool Work(Pawn p, WorkTypeDef type) => type != null && !p.WorkTypeIsDisabled(type) &&
            p.workSettings?.WorkIsActive(type) == true;
        private static bool Haul(Pawn p) => Work(p, WorkTypeDefOf.Hauling) && p.carryTracker != null &&
            p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);
        private void Add(int number, Func<Pawn, bool> fit)
        {
            for (int i = 0; i < number; i++) slots.Add(fit);
        }
        internal int Covered(Pawn extra = null)
        {
            var people = new[] { area.Owner }.Concat(area.Employees.Select(c => c.pawn)).Concat(new[] { extra })
                .Where(Available).Distinct().ToList();
            var fit = new bool[people.Count, slots.Count];
            for (int w = 0; w < people.Count; w++)
                for (int s = 0; s < slots.Count; s++) fit[w, s] = slots[s](people[w]);
            return HiringCapacity.Covered(fit);
        }
        internal bool Useful(Pawn pawn) => Available(pawn) && Covered(pawn) > Covered();
        internal static RecruitmentPlan Build(PropertyArea area)
        {
            var plan = new RecruitmentPlan(area);
            if (!EmploymentPolicy.IsBusiness(area)) return plan;
            var orders = GameComponent_Orders.Instance?.Orders ?? new List<ProductionOrder>();
            if (area.type == PrivateZoneType.Workshop)
            {
                foreach (var bench in OrderUtility.BenchesIn(area))
                {
                    var bills = bench.BillStack?.Bills.OfType<Bill_Production>().Where(b => b.ShouldDoNow()).ToList();
                    if (bills == null || bills.Count == 0) continue;
                    plan.cooks++;
                    // A worker must fit at least one actual live bill on this bench.
                    plan.Add(1, p => bills.Any(b => b.PawnAllowedToStartAnew(p) &&
                        ProductionWorkforce.PawnCanMake(area, bench, b.recipe, p, out _)));
                }
                foreach (var workload in RawSupply.RecruitmentWork(area))
                {
                    var type = DefDatabase<WorkTypeDef>.GetNamedSilentFail(workload.workType);
                    int n = HiringCapacity.RawSlots(workload.tasks);
                    plan.raw += n;
                    plan.Add(n, p => Work(p, type));
                }
            }
            // Count separate READY or paid shipments, not speculative purchase forecasts.
            plan.deliveries = Math.Min(3, orders.Count(o => o.status == OrderStatus.Accepted &&
                (o.ready > 0 || o.InTransit) && o.buyerPawn == area.Owner &&
                OrderUtility.BuyerShopArea(o) == area && OrderUtility.BuyerStoreValid(o)));
            plan.Add(plan.deliveries, Haul);
            // Real haul work to a fitting destination. Foreign/forbidden goods do not create vacancies.
            var stores = OrderUtility.StoresIn(area, StorageRole.None).Concat(OrderUtility.StoresIn(area, StorageRole.Export))
                .Concat(OrderUtility.StoresIn(area, StorageRole.Shop)).ToList();
            if (stores.Count > 0)
            {
                int loose = AssetOwnership.InArea(area).Count(t => t.def.category == ThingCategory.Item &&
                    AssetOwnership.OwnerOf(t) == area.Owner && t.def.EverHaulable && !t.IsInAnyStorage() &&
                    !t.IsForbidden(Faction.OfPlayer) && stores.Any(s =>
                        s.GetStoreSettings()?.AllowedToAccept(t) == true && AutoProduction.HasRoom(s, t.def)));
                plan.hauling = loose >= 3 ? 1 : 0;
                plan.Add(plan.hauling, Haul);
            }
            if (area.type == PrivateZoneType.Public)
            {
                int dirt = area.cells.Where(c => c.InBounds(area.map)).SelectMany(c => area.map.thingGrid.ThingsListAt(c))
                    .OfType<Filth>().Distinct().Take(3).Count();
                if (dirt >= 3)
                {
                    plan.hauling++;
                    var cleaning = DefDatabase<WorkTypeDef>.GetNamedSilentFail("Cleaning");
                    plan.Add(1, p => Work(p, cleaning));
                }
            }
            return plan;
        }
    }
}
