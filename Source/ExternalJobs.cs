using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    internal static class ExternalJobs
    {
        private const int MaxBatch = 60;
        private static readonly string Personal = "PP_ExternalPurchase", Procurement = "PP_ExternalProcure", Export = "PP_ExternalExport";
        internal static long PersonalBudget(Pawn p, bool emergencyFood = false)
        {
            var comp = GameComponent_Orders.Instance;
            return comp == null ? 0 : Math.Min(TransactionBudget.Available(p, emergencyFood: emergencyFood), ExternalSettlement.LiquidSilver(p.Map));
        }
        internal static IEnumerable<(Pawn trader, Thing item, int price)> Offers(Pawn pawn, Func<Thing, bool> match = null)
        {
            if (!ExternalQuote.Idle) yield break;
            foreach (Pawn visitor in ExternalTradeAccess.Traders(pawn))
            {
                var trader = ExternalTradeAccess.TraderOf(visitor);
                if (trader == null) continue;
                foreach (Thing t in ExternalTradeAccess.Goods(trader))
                {
                    if (!ExternalTradeAccess.OrdinaryItem(t) || match != null && !match(t)) continue;
                    int unit = ExternalQuote.Unit(pawn, trader, t, true);
                    if (unit > 0) yield return (visitor, t, unit);
                }
            }
        }
        internal static Job PersonalJob(Pawn trader, Thing item, int qty)
        {
            var job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(Personal), trader, item);
            job.count = qty;
            return job;
        }
        internal static bool HasImportOffer(PropertyArea area, ThingDef def)
        {
            Pawn owner = area?.Owner;
            if (owner == null || !owner.Spawned || owner.Map != area.map || !ShopUtility.EligibleBuyer(owner)) return false;
            long budget = PersonalBudget(owner);
            return budget > 0 && Offers(owner, t => t.def == def).Any(o => o.price <= budget &&
                o.price <= AutoProduction.Price(AutoProduction.Value(def) * 1.25f) &&
                OrderUtility.StoresIn(area, StorageRole.None).Any(p => p.GetStoreSettings()?.AllowedToAccept(o.item) == true));
        }
        internal static bool ProcurementValid(Pawn actor, ProductionOrder o)
        {
            if (o == null || !o.automatic || o.internalTransfer || o.status != OrderStatus.Open ||
                o.Remaining <= 0 || o.buyerPawn == null || !AutoProduction.BuyerEnabled(o) ||
                !OrderUtility.IsRepresentative(actor, o) || !ShopUtility.EligibleBuyer(actor) ||
                StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey)) != actor.Map) return false;
            return true;
        }
        internal static int ImportCount(Pawn actor, ProductionOrder o, Thing item, int unit)
        {
            if (!ProcurementValid(actor, o) || unit <= 0 || unit > o.maxPerUnit ||
                !OrderUtility.AcceptsActual(o, item) || actor.carryTracker.CarriedThing != null) return 0;
            var comp = GameComponent_Orders.Instance;
            long budget = Math.Min(AutoProduction.FreeBudget(comp, o.buyerPawn, o), ExternalSettlement.LiquidSilver(actor.Map));
            if (budget < unit) return 0;
            if (!OrderUtility.DestinationCell(o, actor, item).IsValid) return 0;
            return (int)Math.Min(Math.Min(MaxBatch, Math.Min(item.stackCount, o.Remaining)),
                Math.Min(budget / unit, actor.carryTracker.AvailableStackSpace(item.def)));
        }

        // Explicit private shop / workshop export only. Ordinary colony and private storage are never selected.
        internal sealed class SaleSource
        {
            public Pawn owner;
            public ShopStore shop;
            public PropertyArea area;
            public Thing item;
            public string Scope => shop != null ? "S:" + shop.Key : "W:" + area.id;
            public int Ask => shop != null ? ShopUtility.UnitPrice(shop, item) :
                AutoProduction.Price(item.MarketValue * (GameComponent_Market.Instance?.IndexOf(item.def) ?? 1f) * .8f);
        }
        private static bool Representative(Pawn actor, Pawn owner, PropertyArea area) =>
            AssetOwnership.ValidOwner(owner) && (actor == owner || area != null && area.Owner == owner && area.IsEmployee(actor));
        internal static SaleSource Source(Pawn actor, Thing item)
        {
            if (!ExternalTradeAccess.OrdinaryItem(item) || !item.Spawned || item.Map != actor.Map ||
                item.IsForbidden(Faction.OfPlayer) || BankUtility.IsInVault(item)) return null;
            Pawn owner = AssetOwnership.OwnerOf(item);
            var shop = StorageRoles.ShopAt(item.Position, item.Map);
            if (shop != null && shop.IsOpen && !shop.IsColony && shop.Owner == owner && shop.Lists(item) &&
                Representative(actor, owner, shop.Shop)) return new SaleSource { owner = owner, shop = shop, area = shop.Shop, item = item };
            PropertyArea area = PrivateZoneUtility.GetAt(item.Position, item.Map);
            if (area != null && area.Owner == owner && AutoProduction.Enabled(area) &&
                StorageRoles.RoleOf(item.Position.GetSlotGroup(item.Map)?.parent) == StorageRole.Export &&
                Representative(actor, owner, area) && OrderUtility.ExportThings(area, item.def).Contains(item))
                return new SaleSource { owner = owner, area = area, item = item };
            return null;
        }
        internal static bool AnyLocalCommitment(Map map, ThingDef def)
        {
            return GameComponent_Orders.Instance?.Orders.Any(o => AutoProduction.Active(o) && o.def == def &&
                (o.supplierMapId == map.uniqueID || o.buyerMapId == map.uniqueID ||
                 StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey)) == map ||
                 o.destKey == null)) == true;
        }
        // Use live stock, not just the previously sampled amount; protect two days of local flow and current needs.
        internal static int Surplus(Map map, ThingDef def, Thing carried = null)
        {
            if (AnyLocalCommitment(map, def)) return 0;
            var market = GameComponent_Market.Instance;
            if (market == null) return 0;
            DemandRow row = market.CurrentDemand(map).FirstOrDefault(r => r.scope == "" && r.def == def);
            if (row == null) return 0; // no demand sample yet
            var days = market.DemandHistory(map).Where(d => d.day < Find.TickManager.TicksGame / GenDate.TicksPerDay).Take(7).ToList();
            float flow = days.Count == 0 ? 0f : days.Average(d => (float)d.rows.Where(r => r.scope == "" && r.def == def)
                .Sum(r => (long)Math.Max(r.retail, r.wholesale)));
            long count = StorageRoles.ShopStores(map).Where(s => s.IsOpen && !s.IsColony)
                .SelectMany(s => s.Stock()).Concat(OrderUtility.Enterprises().Where(a => a.map == map && AutoProduction.Enabled(a))
                .SelectMany(a => OrderUtility.ExportThings(a, def))).Where(t => t.def == def).Distinct().Sum(t => (long)t.stackCount);
            if (carried != null && carried.def == def && !carried.Spawned) count += carried.stackCount;
            float buffer = Mathf.Max(2f * Mathf.Max(flow, Mathf.Max(row.retail, row.wholesale)), Mathf.Max(row.needed, row.solvent));
            return Mathf.Max(0, (int)Math.Min(int.MaxValue, Math.Floor(count - buffer)));
        }
        internal static int PurchaseCapacity(Pawn actor, Pawn visitor, Thing item)
        {
            ITrader trader = ExternalTradeAccess.TraderOf(visitor);
            if (trader == null) return 0;
            return ExternalTradeAccess.Goods(trader).Where(t => t.def == ThingDefOf.Silver)
                .Select(t => Math.Min(t.stackCount, ExternalSettlement.ExportCapacity(actor.Map, t))).DefaultIfEmpty(0).Max();
        }
        private static bool HasOtherJob(Pawn actor, Pawn visitor)
        {
            return actor.Map.mapPawns.FreeColonistsSpawned.Any(p => p != actor && p.CurJob?.targetA.Thing == visitor &&
                (p.CurJob.def.defName == Procurement || p.CurJob.def.defName == Export || p.CurJob.def.defName == Personal));
        }

        internal static Job WorkJob(Pawn pawn)
        {
            if (!ShopUtility.EligibleBuyer(pawn) || pawn.carryTracker.CarriedThing != null || pawn.workSettings == null ||
                !pawn.workSettings.EverWork || !pawn.workSettings.WorkIsActive(WorkTypeDefOf.Hauling) || !ExternalQuote.Idle ||
                !ExternalWorkPoll.ShouldCheck(pawn)) return null;
            var comp = GameComponent_Orders.Instance;
            if (comp == null) return null;
            var visitors = ExternalTradeAccess.Traders(pawn).Where(p => !HasOtherJob(pawn, p)).ToList();
            if (visitors.Count == 0) return null;
            // Existing local scheduler gets first chance; only an unaccepted auto order may import.
            foreach (ProductionOrder o in comp.Orders.Where(o => ProcurementValid(pawn, o)).OrderBy(o => o.id))
            {
                if (Find.TickManager.TicksGame - o.createdTick < GenDate.TicksPerHour) continue;
                if (pawn.Map.mapPawns.FreeColonistsSpawned.Any(p => p != pawn && p.CurJob?.def.defName == Procurement && p.CurJob.count == o.id)) continue;
                Pawn bestTrader = null; Thing best = null; float bestScore = 0f;
                var demand = SupplierCompetition.Preference(o, pawn.Map);
                foreach (Pawn visitor in visitors)
                {
                    var trader = ExternalTradeAccess.TraderOf(visitor);
                    if (trader == null) continue;
                    foreach (Thing t in ExternalTradeAccess.Goods(trader).Where(t => t.def == o.def && ExternalTradeAccess.OrdinaryItem(t)))
                    {
                        int price = ExternalQuote.Unit(pawn, trader, t, true);
                        int units = ImportCount(pawn, o, t, price);
                        if (units <= 0) continue;
                        float score = SupplierCompetition.Score(o, units, price, SupplierCompetition.ActualFit(demand, t),
                            SupplierCompetition.Distance(o, visitor.Position), .15f);
                        if (score <= bestScore) continue;
                        bestTrader = visitor; best = t; bestScore = score;
                    }
                }
                if (best != null)
                {
                    Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(Procurement), bestTrader, best);
                    job.count = o.id; // existing order ID, quantity is revalidated at pickup
                    return job;
                }
            }
            // No local order is sacrificed; export only actual surplus and viable trader offers.
            var stocks = StorageRoles.ShopStores(pawn.Map).Where(s => s.IsOpen && !s.IsColony).SelectMany(s => s.Stock())
                .Concat(OrderUtility.Enterprises().Where(a => a.map == pawn.Map && AutoProduction.Enabled(a))
                    .SelectMany(a => OrderUtility.StoresIn(a, StorageRole.Export)).SelectMany(p => p.GetSlotGroup().CellsList)
                    .SelectMany(c => pawn.Map.thingGrid.ThingsListAt(c))).Distinct().ToList();
            foreach (Thing item in stocks)
            {
                SaleSource src = Source(pawn, item);
                if (src == null || !pawn.CanReserve(item) || !pawn.CanReach(item, PathEndMode.Touch, Danger.Some)) continue;
                int available = Math.Min(MaxBatch, Math.Min(item.stackCount, Math.Min(Surplus(pawn.Map, item.def),
                    pawn.carryTracker.AvailableStackSpace(item.def))));
                if (available <= 0) continue;
                foreach (Pawn visitor in visitors)
                {
                    var trader = ExternalTradeAccess.TraderOf(visitor);
                    if (trader == null || !ExternalTradeAccess.WillBuy(trader, pawn, item)) continue;
                    int unit = ExternalQuote.Unit(pawn, trader, item, false);
                    if (unit <= 0 || unit < src.Ask) continue;
                    int qty = Math.Min(available, PurchaseCapacity(pawn, visitor, item) / unit);
                    if (qty <= 0) continue;
                    Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(Export), visitor, item);
                    job.count = qty;
                    return job;
                }
            }
            return null;
        }
    }

    public sealed class ExternalWorkPoll : GameComponent
    {
        private readonly Dictionary<int, int> next = new Dictionary<int, int>();
        public ExternalWorkPoll(Game game) { }
        internal static bool ShouldCheck(Pawn p)
        {
            var c = Current.Game?.GetComponent<ExternalWorkPoll>();
            if (c == null) return false;
            int now = Find.TickManager.TicksGame;
            if (c.next.TryGetValue(p.thingIDNumber, out int tick) && now < tick) return false;
            c.next[p.thingIDNumber] = now + 500;
            return true;
        }
    }

    public sealed class JobDriver_ExternalPurchase : JobDriver
    {
        private int maxUnit;
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref maxUnit, "ppExternalMaxUnit");
        }
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            var t = job.targetA.Thing as Pawn; var trader = ExternalTradeAccess.TraderOf(t);
            Thing item = job.targetB.Thing;
            if (trader == null || item == null || !ExternalTradeAccess.Goods(trader).Contains(item)) return false;
            if (maxUnit == 0) maxUnit = ExternalQuote.Unit(pawn, trader, item, true);
            return maxUnit > 0 && pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil buy = new Toil { defaultCompleteMode = ToilCompleteMode.Instant };
            buy.initAction = () =>
            {
                Thing t = job.targetB.Thing;
                bool apparel = t is Apparel;
                bool wants = t != null && (apparel ? ShopConsumer.WantsApparel(pawn, t) : t.def.IsDrug ? ConsumerPreferences.WantsDrug(pawn, t) :
                    pawn.needs?.food != null && pawn.needs.food.CurLevelPercentage <= .65f &&
                    !ShopConsumer.HasEnoughCarriedFood(pawn) &&
                    ShopConsumer.FoodValue(pawn, t) > 0f);
                int qty = t == null || maxUnit <= 0 ? 0 : (int)Math.Min(Math.Min(job.count, t.stackCount), ExternalJobs.PersonalBudget(pawn, TransactionBudget.EmergencyFood(pawn, t)) / maxUnit);
                if (!wants || qty <= 0 || !ExternalSettlement.Buy(pawn, job.targetA.Thing as Pawn, pawn, t, qty, maxUnit, out Thing purchased, out int paid, emergencyFood: TransactionBudget.EmergencyFood(pawn, t)))
                { EndJobWith(JobCondition.Incompletable); return; }
                GameComponent_Market.Instance?.ObserveExternal(pawn.Map, purchased.def, qty, paid, true);
                if (apparel) ShopConsumer.WearPurchased(pawn, purchased);
            };
            yield return buy;
        }
    }

    public sealed class JobDriver_ExternalProcure : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) =>
            pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        protected override IEnumerable<Toil> MakeNewToils()
        {
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil buy = new Toil { defaultCompleteMode = ToilCompleteMode.Instant };
            buy.initAction = () =>
            {
                var o = GameComponent_Orders.Instance?.Orders.Find(x => x.id == job.count);
                Pawn visitor = job.targetA.Thing as Pawn;
                ITrader trader = ExternalTradeAccess.TraderOf(visitor);
                Thing item = job.targetB.Thing;
                int price = item == null || trader == null ? 0 : ExternalQuote.Unit(pawn, trader, item, true);
                int qty = ExternalJobs.ImportCount(pawn, o, item, price);
                IntVec3 dest = qty <= 0 ? IntVec3.Invalid : OrderUtility.DestinationCell(o, pawn, item);
                if (!dest.IsValid || !ExternalSettlement.Buy(pawn, visitor, o.buyerPawn, item, qty, price, out Thing purchased, out int paid, order: o))
                { EndJobWith(JobCondition.Incompletable); return; }
                // Payment and ownership commit before movement, same semantics as local order delivery.
                o.arrived = o.Arrived + qty;
                o.delivered += qty; o.lastProgressTick = Find.TickManager.TicksGame; o.ready = 0;
                if (o.Remaining <= 0) o.status = OrderStatus.Delivered;
                GameComponent_Market.Instance?.ObserveExternal(pawn.Map, purchased.def, qty, paid, true,
                    o.buyerAreaId >= 0 ? "W:" + o.buyerAreaId : "S:" + o.destKey);
                IntVec3 actualDest = OrderUtility.DestinationCell(o, pawn, purchased);
                job.SetTarget(TargetIndex.C, actualDest.IsValid ? actualDest : dest);
                Thing part = pawn.inventory.innerContainer.Take(purchased, qty);
                if (part != null)
                {
                    int carried = 0;
                    try { carried = pawn.carryTracker.TryStartCarry(part, qty); }
                    catch (Exception e) { Log.Warning("[PrivateProperty] v26 paid import carry failed: " + e.GetBaseException().Message); }
                    if (!part.Destroyed && !part.Spawned && part.holdingOwner == null)
                        if (!GenPlace.TryPlaceThing(part, pawn.Position, pawn.Map, ThingPlaceMode.Near))
                            GenSpawn.Spawn(part, pawn.Position, pawn.Map, WipeMode.VanishOrMoveAside);
                    if (carried > 0) return;
                }
                EndJobWith(JobCondition.Incompletable);
            };
            yield return buy;
            yield return Toils_Goto.GotoCell(TargetIndex.C, PathEndMode.OnCell);
            Toil drop = new Toil { defaultCompleteMode = ToilCompleteMode.Instant };
            drop.initAction = () =>
            {
                Thing carried = pawn.carryTracker.CarriedThing;
                if (carried == null) return;
                var o = GameComponent_Orders.Instance?.Orders.Find(x => x.id == job.count);
                if (o == null || !OrderUtility.BuyerStoreValid(o) ||
                    StorageRoles.KeyOf(job.targetC.Cell.GetSlotGroup(pawn.Map)?.parent) != o.destKey ||
                    AssetOwnership.OwnerOf(carried) != o.buyerPawn || !OrderUtility.AcceptsActual(o, carried))
                {
                    pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out Thing unused);
                    EndJobWith(JobCondition.Incompletable); return;
                }
                if (!pawn.carryTracker.TryDropCarriedThing(job.targetC.Cell, ThingPlaceMode.Direct, out Thing dropped))
                    pawn.carryTracker.TryDropCarriedThing(job.targetC.Cell, ThingPlaceMode.Near, out dropped);
            };
            yield return drop;
        }
    }

    public sealed class JobDriver_ExternalExport : JobDriver
    {
        private string storeKey;
        private int areaId = -1, minimum;
        private Pawn seller;
        public override void ExposeData()
        {
            base.ExposeData(); Scribe_Values.Look(ref storeKey, "ppExternalStore");
            Scribe_Values.Look(ref areaId, "ppExternalArea", -1); Scribe_Values.Look(ref minimum, "ppExternalMinimum");
            Scribe_References.Look(ref seller, "ppExternalSeller");
        }
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed) &&
                pawn.Reserve(job.targetB, job, 1, job.count, null, errorOnFailed);
        }
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch);
            Toil pick = new Toil { defaultCompleteMode = ToilCompleteMode.Instant };
            pick.initAction = () =>
            {
                Thing item = job.targetB.Thing;
                Pawn visitor = job.targetA.Thing as Pawn;
                ITrader trader = ExternalTradeAccess.TraderOf(visitor);
                var src = ExternalJobs.Source(pawn, item);
                if (src == null || trader == null || pawn.carryTracker.CarriedThing != null || !ExternalTradeAccess.WillBuy(trader, pawn, item))
                { EndJobWith(JobCondition.Incompletable); return; }
                int unit = ExternalQuote.Unit(pawn, trader, item, false);
                if (unit <= 0 || unit < src.Ask) { EndJobWith(JobCondition.Incompletable); return; }
                int qty = Math.Min(job.count, Math.Min(item.stackCount, Math.Min(ExternalJobs.Surplus(pawn.Map, item.def),
                    Math.Min(pawn.carryTracker.AvailableStackSpace(item.def), ExternalJobs.PurchaseCapacity(pawn, visitor, item) / unit))));
                if (qty <= 0) { EndJobWith(JobCondition.Incompletable); return; }
                seller = src.owner; storeKey = src.shop?.Key; areaId = src.area?.id ?? -1; minimum = src.Ask;
                // Ownership stays with seller during transit. Interrupted jobs do not charge or sell.
                if (pawn.carryTracker.TryStartCarry(item, qty) != qty)
                { EndJobWith(JobCondition.Incompletable); return; }
                job.SetTarget(TargetIndex.B, pawn.carryTracker.CarriedThing);
            };
            yield return pick;
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil sell = new Toil { defaultCompleteMode = ToilCompleteMode.Instant };
            sell.initAction = () =>
            {
                Thing item = pawn.carryTracker.CarriedThing;
                if (item == null) { EndJobWith(JobCondition.Incompletable); return; }
                var area = MapComponent_Properties.Of(pawn.Map)?.properties.Find(a => a.id == areaId);
                var store = storeKey == null ? null : StorageRoles.FindByKey(storeKey);
                var shop = store == null ? null : new ShopStore(store);
                bool valid = AssetOwnership.ValidOwner(seller) && (pawn == seller || area?.IsEmployee(pawn) == true) &&
                    (storeKey != null ? shop?.IsOpen == true && shop.Owner == seller && shop.Map == pawn.Map &&
                     shop.parent.GetStoreSettings()?.AllowedToAccept(item) == true :
                     area != null && area.Owner == seller && AutoProduction.Enabled(area) &&
                     OrderUtility.StoresIn(area, StorageRole.Export).Any(p => p.GetStoreSettings()?.AllowedToAccept(item) == true));
                if (!valid || item == null || minimum <= 0 || ExternalJobs.Surplus(pawn.Map, item.def, item) < item.stackCount)
                { EndJobWith(JobCondition.Incompletable); return; }
                // Local prices may have changed during travel; do not sell below new local asking price.
                int ask = shop != null ? ShopUtility.UnitPrice(shop, item) : AutoProduction.Price(item.MarketValue *
                    (GameComponent_Market.Instance?.IndexOf(item.def) ?? 1f) * .8f);
                ThingDef def = item.def; int qty = item.stackCount;
                if (!ExternalSettlement.Sell(pawn, job.targetA.Thing as Pawn, seller, item, Math.Max(ask, minimum), out int paid))
                { EndJobWith(JobCondition.Incompletable); return; }
                if (shop != null) shop.RecordSale(def, paid, qty);
                GameComponent_Market.Instance?.RecordSale(def, qty);
                GameComponent_Market.Instance?.ObserveExternal(pawn.Map, def, qty, paid, false, shop != null ? "S:" + shop.Key : "W:" + areaId);
            };
            yield return sell;
        }
    }
}
