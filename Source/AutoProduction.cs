using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // One scheduler for the existing order/bill pipeline. No virtual goods, credit or new store types.
    internal static class AutoProduction
    {
        internal const int MaxChain = 3;
        private const int MaxBatch = 60;
        internal const int MaxRuns = 10;
        private const int Interval = GenDate.TicksPerHour * 6;
        private const int Timeout = GenDate.TicksPerDay * 3;
        private const int RetryDelay = GenDate.TicksPerHour * 6;
        internal static bool Active(ProductionOrder o) => o != null && (o.Remaining > 0 || o.InTransit) &&
            (o.status == OrderStatus.Open || o.status == OrderStatus.Accepted);
        internal static bool Enabled(ShopStore shop) => shop != null && shop.IsOpen && !shop.IsColony &&
            StorageRoles.EntryOf(shop.parent, false)?.autoProcure == true;
        internal static bool Enabled(PropertyArea area) => area != null && area.type == PrivateZoneType.Workshop &&
            AssetOwnership.ValidOwner(area.Owner) && area.autoProduction;
        internal static long FreeBudget(GameComponent_Orders comp, Pawn pawn, ProductionOrder except = null)
        {
            return AssetOwnership.ValidOwner(pawn) ? TransactionBudget.Available(pawn, except) : 0;
        }
        internal static int Price(float expected)
        {
            if (float.IsNaN(expected) || expected <= 1f) return 1;
            return (int)Math.Min(1000000000d, Math.Ceiling(expected));
        }
        internal static float Value(ThingDef def) => def.BaseMarketValue * (GameComponent_Market.Instance?.IndexOf(def) ?? 1f);
        private static bool InChain(GameComponent_Orders comp, ProductionOrder parent, ThingDef def)
        {
            var ids = new HashSet<int>();
            int depth = 0;
            while (parent != null)
            {
                if (!ids.Add(parent.id) || parent.def == def || ++depth >= MaxChain) return true;
                int id = parent.parentOrderId;
                parent = id < 0 ? null : comp.Orders.Find(o => o.id == id);
            }
            return false;
        }
        internal static bool BuyerEnabled(ProductionOrder o)
        {
            if (!OrderUtility.BuyerStoreValid(o) || o.destKey == null) return false;
            if (o.buyerAreaId >= 0) return Enabled(OrderUtility.BuyerShopArea(o));
            return Enabled(new ShopStore(StorageRoles.FindByKey(o.destKey)));
        }
        private static bool WaitingForRaw(GameComponent_Orders comp, ProductionOrder o)
        {
            if (o.rawProduction) return true;
            var parents = new HashSet<int> { o.id };
            for (int i = 0; i < MaxChain; i++)
            {
                var children = comp.Orders.Where(x => Active(x) && parents.Contains(x.parentOrderId)).ToList();
                if (children.Any(x => x.rawProduction)) return true;
                foreach (ProductionOrder child in children) parents.Add(child.id);
            }
            return false;
        }
        // A signed contract with no product and no qualified worker cannot progress.
        // Never unwind collected output, a live shipment, or a job currently in progress.
        private static bool BlockedByWorkforce(ProductionOrder o, out string why)
        {
            why = null;
            return o.automatic && o.status == OrderStatus.Accepted && o.buyerAreaId < 0 &&
                o.parentOrderId < 0 && !o.stockOnly && !o.rawProduction && FoodPriority.IsFood(o.def) &&
                o.delivered == 0 && o.ready == 0 && !o.InTransit &&
                ProductionWorkforce.NoQualifiedContractWorker(o, out why) &&
                !OrderUtility.SourceThings(o).Any(t => OrderUtility.AcceptsActual(o, t));
        }

        private static bool HasPaidShipmentBelow(GameComponent_Orders comp, ProductionOrder o)
        {
            var ids = new HashSet<int> { o.id };
            var queue = new Queue<int>();
            queue.Enqueue(o.id);
            while (queue.Count > 0)
            {
                int parent = queue.Dequeue();
                foreach (var child in comp.Orders.Where(x => Active(x) && x.parentOrderId == parent))
                {
                    if (child.InTransit) return true;
                    if (ids.Add(child.id)) queue.Enqueue(child.id);
                }
            }
            return false;
        }

        internal static void Tick(GameComponent_Orders comp, int now)
        {
            // Cancel stale or disabled automatic work; recursive cancellations handled by parent validation.
            foreach (ProductionOrder o in comp.Orders.Where(o => o.automatic && Active(o)).OrderBy(o => o.id).ToList())
            {
                ProductionOrder parent = o.parentOrderId < 0 ? null : comp.Orders.Find(x => x.id == o.parentOrderId);
                if (o.InTransit)
                {
                    if (!OrderUtility.BuyerStoreValid(o)) OrderUtility.Cancel(o);
                    // Paid goods must not be purchased again or cancelled just because a supplier stops.
                    continue;
                }
                if (BlockedByWorkforce(o, out string workforceWhy) && !HasPaidShipmentBelow(comp, o))
                {
                    OrderUtility.Cancel(o);
                    o.planningReason = "PP_OrderCancelledWorkforce";
                    o.planningDetail = workforceWhy;
                    continue;
                }
                if (!BuyerEnabled(o) || ObsoleteBabyFoodForecast(o) || (o.parentOrderId >= 0 && !Active(parent)) ||
                    (o.status == OrderStatus.Accepted && o.sourceStoreKey == null && !o.stockOnly && !Enabled(o.Supplier())) ||
                    (o.rawProduction && !RawSupply.Enabled(o.Supplier())) ||
                    now - Math.Max(o.createdTick, o.lastProgressTick) >= (WaitingForRaw(comp, o) ? RawSupply.Timeout : Timeout))
                    OrderUtility.Cancel(o);
            }
            var market = GameComponent_Market.Instance;
            if (market == null || GameComponent_Bank.Instance == null) return;
            bool regular = now % Interval == 0;
            // Sample once per hour even if Orders ticks before Market. The latter's
            // existing same-tick guard prevents a second global sample.
            // Unbacked silver blocks purchases, but never a same-owner physical transfer.
            try
            {
                market.SampleDemand(now);
                foreach (Map map in Find.Maps.Where(m => m.IsPlayerHome).OrderBy(m => m.uniqueID))
                {
                    bool basicsFirst = market.StatusFor(map)?.food?.basicFoodFirst ?? true;
                    if (!SupplyResponseRules.RetailPass(regular, basicsFirst)) continue;
                    var allRows = market.CurrentDemand(map).Where(r => r.def != null).ToList();
                    List<DemandRow> rows = allRows.Where(r => r.procurement > 0 &&
                        SupplyResponseRules.RetailProduct(regular, FoodPriority.Basic(r.def))).ToList();
                    foreach (ShopStore shop in StorageRoles.ShopStores(map).Where(Enabled).OrderBy(s => s.Key))
                    {
                        // One feasibility cache per shop, per procurement pass.
                        var foodSupply = new Dictionary<ThingDef, bool>();
                        bool CanFood(ThingDef def)
                        {
                            if (!foodSupply.TryGetValue(def, out bool ok))
                                foodSupply[def] = ok = CanProcureFood(comp, shop, def);
                            return ok;
                        }
                        var shopRows = rows.Where(r => r.scope == "S:" + shop.Key).ToList();
                        // A pending staple order reduces procurement but is not food on the shelf.
                        // Do not start premium replenishment during scarcity simply because it is already ordered.
                        bool needBasic = basicsFirst && (allRows.Any(r => r.scope == "S:" + shop.Key &&
                            FoodPriority.Basic(r.def) && r.solventUnmet > 0 && CanFood(r.def)) ||
                            comp.Orders.Any(o => Active(o) && o.destKey == shop.Key && o.buyerAreaId < 0 &&
                                FoodPriority.Basic(o.def) && CanFood(o.def)));

                        foreach (var old in comp.Orders.Where(o => o.automatic && o.status == OrderStatus.Open &&
                            o.destKey == shop.Key && o.buyerAreaId < 0 && o.parentOrderId < 0 && o.delivered == 0 &&
                            o.def.IsNutritionGivingIngestible && !o.def.IsDrug &&
                            (regular || FoodPriority.Basic(o.def) || needBasic && FoodPriority.Premium(o.def))).ToList())
                        {
                            if (CanFood(old.def) && !(needBasic && FoodPriority.Premium(old.def))) continue;
                            if (!(needBasic && FoodPriority.Premium(old.def)) && !shopRows.Any(r => r.def != old.def && r.def.IsNutritionGivingIngestible &&
                                !r.def.IsDrug && r.solventUnmet > 0 && CanFood(r.def))) continue;
                            OrderUtility.Cancel(old);
                            old.planningReason = "PP_OrderFoodSubstituted";
                        }
                        foreach (DemandRow row in shopRows
                            .OrderBy(r => needBasic && FoodPriority.Basic(r.def) ? 0 : 1)
                            .ThenByDescending(r => r.procurement).ThenBy(r => r.def.defName))
                        {
                            if (shop.parent.GetStoreSettings()?.filter.Allows(row.def) != true) continue;
                            if (needBasic && FoodPriority.Premium(row.def)) continue;
                            // A theoretical desire is still visible in the market but must not lock
                            // the retailer's cash against an impossible recipe.
                            if (row.def.IsNutritionGivingIngestible && !row.def.IsDrug && !CanFood(row.def)) continue;
                            // Existing snapshots already subtract inventory/order commitments. Additionally
                            // suppress duplicate orders and newly delivered goods waiting to be hauled.
                            int max = RetailCeiling(shop, row.def);
                            TryCreate(comp, shop.Owner, shop.parent, null, null, row, max, now, out _);
                        }
                    }
                    if (!regular) continue; // ordinary workshop forecasts retain their cadence
                    foreach (PropertyArea area in OrderUtility.Enterprises().Where(a => a.map == map && Enabled(a)).OrderBy(a => a.id))
                    {
                        // Active automatic manufacturing has its own live-input pass
                        // below. Do not issue a second order against a stale hourly row.
                        if (comp.Orders.Any(o => ProductionRecovery.Manufacturing(o) && o.Supplier() == area)) continue;
                        ProductionOrder parent = comp.Orders.Where(o => Active(o) && o.status == OrderStatus.Accepted &&
                            o.Supplier() == area && !o.stockOnly && !o.rawProduction).OrderBy(o => o.id).FirstOrDefault();
                        foreach (DemandRow row in rows.Where(r => r.scope == "W:" + area.id)
                            .OrderByDescending(r => r.procurement).ThenBy(r => r.def.defName))
                        {
                            if (InChain(comp, parent, row.def)) continue;
                            var store = OrderUtility.StoresIn(area, StorageRole.None).FirstOrDefault(p =>
                                p.GetStoreSettings()?.filter.Allows(row.def) == true && HasRoom(p, row.def));
                            if (store == null) continue;
                            TryCreate(comp, area.Owner, store, area, parent, row, InputCeiling(area, row.def), now, out _);
                        }
                    }
                }
            }
            catch (Exception e) { Log.Warning("[PrivateProperty] v23 procurement scan failed: " + e.GetBaseException().Message); }
        }
        internal sealed class InputScanStatus
        {
            internal int tick, contracts, shortages, created;
            internal readonly List<string> lines = new List<string>();
        }

        internal static bool FastWorkshopOrder(ProductionOrder o) =>
            o != null && o.automatic && o.buyerAreaId >= 0;

        // Only signed production contracts are checked on the fast path.
        // Retail targets, prices, forecasts and ordinary speculative procurement
        // keep their old cadence. One physical pool is shared across contracts.
        internal static void RefreshWorkshopInputs(GameComponent_Orders comp, int now)
        {
            if (GameComponent_Bank.Instance == null || GameComponent_Market.Instance == null) return;
            comp.InputScans.Clear();
            foreach (Map map in Find.Maps.Where(m => m.IsPlayerHome))
                comp.InputScans[map.uniqueID] = new InputScanStatus { tick = now };
            var parents = comp.Orders.Where(ProductionRecovery.Manufacturing)
                .Where(o => OrderUtility.SourceValid(o) && BuyerEnabled(o) && Enabled(o.Supplier()))
                .OrderBy(o => o.id).GroupBy(o => o.Supplier()).ToList();
            foreach (var group in parents)
            {
                var area = group.Key;
                if (area?.map == null || !comp.InputScans.TryGetValue(area.map.uniqueID, out var report)) continue;
                try
                {
                    var pool = InputThings(area).Where(t => !BankUtility.IsInVault(t)).ToDictionary(t => t, t => t.stackCount);
                    var stores = OrderUtility.StoresIn(area, StorageRole.None);
                    foreach (var parent in group)
                    {
                        report.contracts++;
                        foreach (var row in DemandSampler.ContractInputShortages(parent, pool)
                            .OrderByDescending(r => r.procurement).ThenBy(r => r.def.defName))
                        {
                            if (InChain(comp, parent, row.def)) continue;
                            long need = (long)Math.Ceiling(row.procurement);
                            // Existing live child orders (including already-paid physical
                            // shipments) block duplicates across all input stores.
                            var existing = comp.Orders.Where(o => Active(o) && o.def == row.def &&
                                o.buyerMapId == area.map.uniqueID && o.buyerAreaId == area.id).ToList();
                            long incoming = existing.Sum(o => (long)o.Remaining + o.shipmentCount);
                            long missing = WorkshopInputTiming.Missing(need, 0, incoming);
                            string detail;
                            if (missing <= 0 || existing.Count > 0)
                                detail = "PP_InputLiveOrdered".Translate().ToString();
                            else
                            {
                                report.shortages++;
                                row.procurement = missing;
                                var store = stores.FirstOrDefault(p => p.GetStoreSettings()?.filter.Allows(row.def) == true && HasRoom(p, row.def));
                                if (store == null) detail = "PP_InputLiveNoStore".Translate().ToString();
                                else
                                {
                                    var child = TryCreate(comp, area.Owner, store, area, parent, row,
                                        InputCeiling(area, row.def), now, out string why);
                                    if (child != null)
                                    {
                                        report.created++;
                                        detail = "PP_InputLiveCreated".Translate(child.id, child.quantity).ToString();
                                    }
                                    else detail = (why ?? "PP_OrderBlockedInputs").Translate().ToString();
                                }
                            }
                            if (report.lines.Count < 20) report.lines.Add("PP_InputLiveDetail".Translate(
                                parent.id, area.label, row.def.LabelCap, need, incoming, missing, detail).ToString());
                        }
                    }
                }
                catch (Exception e)
                {
                    if (report.lines.Count < 20) report.lines.Add("PP_DiagnosticsInspectionFailed".Translate(e.GetBaseException().Message));
                    Log.Warning("[PrivateProperty] v46 live input scan failed: " + e.GetBaseException().Message);
                }
            }
        }

        private static bool ObsoleteBabyFoodForecast(ProductionOrder o)
        {
            if (o.buyerAreaId >= 0 || o.parentOrderId >= 0 || o.delivered > 0 ||
                !ShopConsumer.BabyFood(o.def) || !o.automatic || o.internalTransfer) return false;
            Map map = StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey));
            var market = GameComponent_Market.Instance;
            return map != null && market != null && !HasBabyFoodDemand(map, o.destKey, o.def);
        }

        private static bool HasBabyFoodDemand(Map map, string store, ThingDef def)
        {
            if (!ShopConsumer.BabyFood(def)) return true;
            if (map.mapPawns.FreeColonists.Any(p => p.DevelopmentalStage == DevelopmentalStage.Baby)) return true;
            // Preserve a genuine retail history and any manual order; only unwind
            // erroneous forecasts where no actual buyers of this product are observed.
            return GameComponent_Market.Instance?.DemandHistory(map).Any(d => d.rows.Any(r =>
                r.scope == "S:" + store && r.def == def && r.retail > 0)) == true;
        }

        internal static bool HasRoom(ISlotGroupParent p, ThingDef def)
        {
            Map map = StorageRoles.MapOf(p);
            if (map == null || p.GetSlotGroup() == null) return false;
            return p.GetSlotGroup().CellsList.Any(c =>
            {
                var things = map.thingGrid.ThingsListAt(c).Where(t => t.def.category == ThingCategory.Item).ToList();
                return things.Count < c.GetMaxItemsAllowedInCell(map) ||
                    things.Any(t => t.def == def && t.stackCount < def.stackLimit);
            });
        }
        private static ProductionOrder TryCreate(GameComponent_Orders comp, Pawn buyer, ISlotGroupParent store, PropertyArea area,
            ProductionOrder parent, DemandRow row, int ceiling, int now, out string why)
        {
            why = null;
            string key = StorageRoles.KeyOf(store);
            if (key == null || !HasRoom(store, row.def) || !AssetOwnership.ValidOwner(buyer))
            { why = "PP_InputLiveNoStore"; return null; }
            if (comp.Orders.Count(o => Active(o) && o.automatic && o.destKey == key) >= 4)
            { why = "PP_InputLiveLimit"; return null; }
            Map map = StorageRoles.MapOf(store);
            if (map == null || area == null && !HasBabyFoodDemand(map, key, row.def))
            { why = "PP_InputLiveNoStore"; return null; }
            bool signedInput = area != null && ProductionRecovery.Manufacturing(parent);
            var same = comp.Orders.Where(o => o.def == row.def && (o.destKey == key || area != null &&
                o.buyerMapId == map.uniqueID && o.buyerAreaId == area.id)).ToList();
            bool necessaryFood = area == null && FoodPriority.Basic(row.def) &&
                GameComponent_Market.Instance?.StatusFor(map)?.food?.basicFoodFirst == true;
            if (same.Any(Active))
            {
                var active = same.Where(Active).ToList();
                if (!SupplyResponseRules.MayAddRetailLot(necessaryFood, active.Count,
                    active.All(o => o.automatic && o.status == OrderStatus.Accepted),
                    active.Any(o => o.InTransit), row.procurement))
                { why = "PP_InputLiveOrdered"; return null; }
            }
            if (same.Any(o => o.automatic && o.status == OrderStatus.Cancelled &&
                WorkshopInputTiming.CancelCooldown(now, Math.Max(o.createdTick, o.lastProgressTick), RetryDelay,
                    signedInput, o.cancelledByPlayer, parent != null && o.parentOrderId == parent.id)))
            { why = "PP_InputLiveCooldown"; return null; }
            // Do not order while purchased stock is in transit / loose in the buyer's plot.
            PropertyArea plot = area ?? new ShopStore(store).Shop;
            if (area == null && plot != null && plot.cells.Where(c => c.InBounds(map))
                .SelectMany(c => map.thingGrid.ThingsListAt(c)).Distinct().Where(t => t.def == row.def &&
                    AssetOwnership.OwnerOf(t) == buyer && StorageRoles.RoleOf(t.Position.GetSlotGroup(map)?.parent) == StorageRole.None)
                .Sum(t => (long)t.stackCount) >= Math.Ceiling(row.procurement)) { why = "PP_InputLiveOrdered"; return null; }
            bool preferInternal = !comp.Orders.Any(o => o.internalTransfer && o.status == OrderStatus.Cancelled &&
                o.destKey == key && o.def == row.def && now - Math.Max(o.createdTick, o.lastProgressTick) < Timeout) &&
                HasOwnSupply(comp, map, plot, buyer, row.def);
            bool backed = BankUtility.PhysicalCount(ThingDefOf.Silver) >= GameComponent_Bank.Instance.TotalClaims(ThingDefOf.Silver);
            long capacity = preferInternal ? MaxBatch : backed ? FreeBudget(comp, buyer) / Math.Max(1, ceiling) : 0;
            // Do not inflate measured procurement, or suppress inputs for an accepted order.
            float investment = parent != null || preferInternal ? 1f : SupplyResponseRules.Investment(
                Mathf.Clamp(EconomicBehavior.Factor(buyer, EconomicFactor.Investment), .25f, 1f), necessaryFood);
            int quantity = (int)Math.Min(MaxBatch, Math.Min(Math.Max(0, Math.Ceiling(row.procurement * investment)), capacity));
            if (quantity <= 0) { why = "PP_OrderBlockedBudget"; return null; }
            var order = comp.Create(row.def, quantity, buyer, key);
            order.automatic = true;
            order.buyerMapId = map.uniqueID;
            order.buyerAreaId = area?.id ?? -1;
            order.parentOrderId = parent?.id ?? -1;
            order.internalTransfer = preferInternal;
            order.offerPerUnit = order.maxPerUnit = preferInternal ? 0 : ceiling;
            order.lastProgressTick = now;
            return order;
        }
        private static int AvailableExport(GameComponent_Orders comp, PropertyArea area, ProductionOrder order)
        {
            long committed = comp.Orders.Where(o => Active(o) && o.status == OrderStatus.Accepted && o.def == order.def &&
                o.sourceStoreKey == null && o.Supplier() == area).Sum(o => (long)o.Remaining);
            long stock = OrderUtility.ExportThings(area, order.def).Where(t => OrderUtility.AcceptsActual(order, t)).Sum(t => (long)t.stackCount);
            return (int)Math.Max(0, Math.Min(int.MaxValue, stock - committed));
        }
        internal static void Accept(ProductionOrder o, Map map, PropertyArea area, Pawn seller, int units, int price, bool stock, string source = null)
        {
            o.quantity = o.delivered + Math.Min(o.Remaining, units);
            o.supplierMapId = map.uniqueID;
            o.supplierAreaId = area?.id ?? -1;
            o.supplierPawn = seller;
            o.sourceStoreKey = source;
            o.stockOnly = stock;
            o.agreedPerUnit = price;
            o.status = OrderStatus.Accepted;
            o.planningReason = null;
            o.planningDetail = null;
            o.lastProgressTick = Find.TickManager.TicksGame;
        }
        internal static bool TryAccept(ProductionOrder o)
        {
            if (!o.automatic || o.status != OrderStatus.Open || !BuyerEnabled(o)) return false;
            var comp = GameComponent_Orders.Instance;
            var map = StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey));
            if (map == null || comp == null) return false;
            if (!o.internalTransfer && (GameComponent_Bank.Instance == null ||
                BankUtility.PhysicalCount(ThingDefOf.Silver) < GameComponent_Bank.Instance.TotalClaims(ThingDefOf.Silver))) { o.planningReason = "PP_OrderBlockedBudget"; return false; }
            long budget = o.internalTransfer ? long.MaxValue : FreeBudget(comp, o.buyerPawn, o);
            if (budget <= 0 || o.Remaining <= 0) { o.planningReason = "PP_OrderBlockedBudget"; return false; }
            o.planningReason = "PP_OrderBlockedSupplier";
            o.planningDetail = null;
            // Open orders may negotiate again; accepted orders retain their signed price.
            int ceiling = o.maxPerUnit;
            ShopStore retailBuyer = o.buyerAreaId < 0 && !o.internalTransfer ? new ShopStore(StorageRoles.FindByKey(o.destKey)) : null;
            if (retailBuyer != null)
                ceiling = RetailCeiling(retailBuyer, o.def);
            else if (!o.internalTransfer && OrderUtility.BuyerShopArea(o) is PropertyArea inputBuyer)
                {
                    ceiling = InputCeiling(inputBuyer, o.def);
                    if (ceiling <= budget / Math.Max(1, o.Remaining))
                        o.maxPerUnit = o.offerPerUnit = ceiling;
                }
            // A workshop's budget is checked against the actual winning price, not all candidates.
            bool CanQuote(int price) => price <= ceiling ||
                retailBuyer != null && CanRetailReprice(retailBuyer, o.def, price);
            void CommitPrice(int price)
            {
                if (retailBuyer != null && price > RetailCeiling(retailBuyer, o.def))
                    retailBuyer.RaiseForProcurement(o.def, price);
                o.maxPerUnit = o.offerPerUnit = price;
            }
            int Capacity(int price) => o.internalTransfer ? o.Remaining :
                (int)Math.Min(o.Remaining, budget / Math.Max(1, price));
            var stockAreas = OrderUtility.Enterprises().Where(a => a.map == map &&
                (o.internalTransfer ? a.Owner == o.buyerPawn && a != OrderUtility.BuyerShopArea(o) : a.Owner != o.buyerPawn)).OrderBy(a => a.id).ToList();
            var areas = stockAreas.Where(Enabled).ToList();
            var demand = SupplierCompetition.Preference(o, map);
            var quotes = new List<SupplierCompetition.Quote>();
            var uncommitted = SupplierCompetition.Uncommitted(comp, map, o.def);
            int wholesale = o.internalTransfer ? 0 : Price(Value(o.def) * .80f);

            void AddStock(IEnumerable<Thing> stock, PropertyArea area, ShopStore shop)
            {
                foreach (var group in stock.Where(t => OrderUtility.AcceptsActual(o, t))
                    .GroupBy(t => new { t.Stuff, quality = SupplierCompetition.Quality(t), condition = SupplierCompetition.Condition(t),
                        price = o.internalTransfer ? 0 : shop == null ? SupplierCompetition.ExportPrice(t) : ShopUtility.UnitPrice(shop, t) }))
                {
                    int price = group.Key.price;
                    if (!CanQuote(price)) { o.planningReason = "PP_OrderBlockedPrice"; continue; }
                    var available = group.Where(t => !uncommitted.TryGetValue(t, out int left) || left > 0).ToList();
                    if (available.Count == 0) continue;
                    int units = (int)Math.Min(Capacity(price), available.Sum(t => (long)(uncommitted.TryGetValue(t, out int left) ? left : t.stackCount)));
                    if (units <= 0) continue;
                    Thing example = available.OrderBy(t => SupplierCompetition.Distance(o, t.Position)).ThenBy(t => t.thingIDNumber).First();
                    quotes.Add(new SupplierCompetition.Quote {
                        physical = true, units = units, price = price, key = (shop?.Key ?? "W:" + area.id) + ":" + example.thingIDNumber,
                        score = SupplierCompetition.Score(o, units, price, SupplierCompetition.ActualFit(demand, example), SupplierCompetition.Distance(o, example.Position), 0f),
                        commit = () => { CommitPrice(price); Accept(o, map, area, shop == null ? area.Owner : shop.Owner, units, price, true, shop?.Key);
                            SupplierCompetition.Bind(o, example); return true; }
                    });
                }
            }

            foreach (PropertyArea area in stockAreas) AddStock(OrderUtility.ExportThings(area, o.def), area, null);
            // Only workshops can buy retail inputs; no shop-to-shop resale loop.
            if (!o.internalTransfer && o.buyerAreaId >= 0)
                foreach (var shop in StorageRoles.ShopStores(map).Where(s => s.IsOpen && s.Owner != o.buyerPawn))
                    AddStock(shop.Stock().Where(t => t.def == o.def), shop.Shop, shop);

            int rawCapacity = Capacity(wholesale);
            if (rawCapacity > 0 && CanQuote(wholesale))
                foreach (PropertyArea area in areas)
                {
                    int units = 0;
                    if (!RawSupply.TryAccept(comp, o, area, rawCapacity, wholesale, count => units = count, ceiling: Math.Max(ceiling, wholesale))) continue;
                    float distance = SupplierCompetition.Distance(o, area.cells.First());
                    quotes.Add(new SupplierCompetition.Quote {
                        units = units, price = wholesale, key = "R:" + area.id,
                        score = SupplierCompetition.Score(o, units, wholesale, 1f, distance, .65f),
                        commit = () => {
                            if (!RawSupply.TryAccept(comp, o, area, rawCapacity, wholesale, ceiling: Math.Max(ceiling, wholesale))) return false;
                            CommitPrice(wholesale); return true;
                        }
                    });
                }

            // Compare all feasible recipe quotes; the temporary bill is never installed until its quote wins.
            if (!ProductionIngredients.Available || Required == null)
                o.planningReason = "PP_OrderBlockedAdapter";
            if (ProductionIngredients.Available && Required != null)
                foreach (PropertyArea area in areas)
                {
                    if (comp.Orders.Any(x => Active(x) && x.status == OrderStatus.Accepted && !x.stockOnly && x.Supplier() == area)) continue;
                    var export = OrderUtility.StoresIn(area, StorageRole.Export).FirstOrDefault(p => HasRoom(p, o.def));
                    if (export == null)
                    {
                        if (OrderUtility.BenchesIn(area).Any(b => b.def.AllRecipes != null && b.def.AllRecipes.Any(r =>
                            r.AvailableNow && r.products != null && r.products.Count == 1 && r.products[0].thingDef == o.def)))
                            o.planningReason = "PP_OrderBlockedExport";
                        continue;
                    }
                    foreach (Building_WorkTable bench in OrderUtility.BenchesIn(area).OrderBy(b => b.thingIDNumber))
                    {
                        var recipes = (bench.def.AllRecipes ?? new List<RecipeDef>()).Where(r => r.AvailableNow &&
                            r.products != null && r.products.Count == 1 && r.products[0].thingDef == o.def && r.products[0].count > 0).ToList();
                        if (recipes.Count == 0) continue;
                        if (bench.BillStack == null || bench.BillStack.AnyShouldDoNow) { o.planningReason = "PP_OrderBlockedBill"; continue; }
                        foreach (RecipeDef recipe in recipes)
                        {
                            if (!ProductionWorkforce.CanMake(area, bench, recipe, out string workforceWhy))
                            {
                                o.planningReason = "PP_OrderBlockedWorkforce";
                                o.planningDetail = area.label + " / " + recipe.LabelCap + " — " + workforceWhy;
                                continue;
                            }
                            int per = recipe.products[0].count;
                            int runs = Math.Min(MaxRuns, Mathf.CeilToInt(o.Remaining / (float)per));
                            // Try a bounded batch reduction if the full batch cannot be financed.
                            for (; runs > 0; runs = runs == 1 ? 0 : Math.Max(1, runs / 2))
                            {
                                int units = Math.Min(o.Remaining, runs * per);
                                var bill = recipe.MakeNewBill() as Bill_Production;
                                if (bill == null) { o.planningReason = "PP_OrderBlockedBill"; continue; }
                                if (!PlanInputs(comp, o, area, recipe, bill, runs, out float cost, out string failure))
                                {
                                    o.planningReason = "PP_OrderBlockedInputs";
                                    o.planningDetail = area.label + " / " + failure;
                                    continue;
                                }
                                int ask = Price(cost * (1f + (OrderUtility.AcceptMargin - 1f) * Mathf.Clamp(EconomicBehavior.Factor(area.Owner, EconomicFactor.SellPrice), .8f, 1.4f)) / Math.Max(1, units));
                                int price = o.internalTransfer ? 0 : Math.Max(ask, Math.Min(wholesale, ceiling));
                                if (!o.internalTransfer && !CanQuote(price)) { o.planningReason = "PP_OrderBlockedPrice"; continue; }
                                if (!o.internalTransfer && Capacity(price) < units) { o.planningReason = "PP_OrderBlockedBudget"; continue; }
                                float material = bill.ingredientFilter?.AllowedThingDefs
                                    .Select(d => ConsumerPreferences.MaterialPreference(demand, o.def, d)).DefaultIfEmpty(1f).Max() ?? 1f;
                                int chosenRuns = runs;
                                quotes.Add(new SupplierCompetition.Quote {
                                    units = units, price = price, key = "P:" + area.id + ":" + bench.thingIDNumber + ":" + recipe.defName,
                                    score = SupplierCompetition.Score(o, units, price, material, SupplierCompetition.Distance(o, bench.Position),
                                        .35f + Mathf.Min(2f, recipe.workAmount * chosenRuns / (float)GenDate.TicksPerDay)),
                                    commit = () => {
                                        bill.repeatMode = BillRepeatModeDefOf.RepeatCount;
                                        bill.repeatCount = chosenRuns;
                                        bill.SetStoreMode(BillStoreModeDefOf.SpecificStockpile, export.GetSlotGroup());
                                        bill.ingredientSearchRadius = OrderUtility.IngredientRadius;
                                        export.GetStoreSettings()?.filter.SetAllow(o.def, true);
                                        CommitPrice(price);
                                        Accept(o, map, area, area.Owner, units, price, false);
                                        o.billIds.Add(bill.GetUniqueLoadID());
                                        o.benchIds.Add(bench.thingIDNumber);
                                        bench.BillStack.AddBill(bill);
                                        return true;
                                    }
                                });
                                break;
                            }
                        }
                    }
                }
            foreach (var quote in quotes.OrderByDescending(q => o.buyerAreaId >= 0 && q.physical).ThenByDescending(q => q.score).ThenByDescending(q => q.units).ThenBy(q => q.price).ThenBy(q => q.key, StringComparer.Ordinal))
                if (quote.commit()) return true;
            return false;
        }
        // Demand-side read-only feasibility. This estimates one recipe run, not a guarantee of
        // a future signed bid. The real TryAccept still validates quantity, price, budget and work.
        // Never install a bill, change a stockpile, reserve money or create an order here.
        internal static bool CanProcureFood(GameComponent_Orders comp, ShopStore shop, ThingDef def) =>
            CanProcureFood(comp, shop, def, out _);

        internal static bool CanProcureFood(GameComponent_Orders comp, ShopStore shop, ThingDef def, out string failure,
            PlanningReadSnapshot read = null)
        {
            failure = "PP_OrderBlockedSupplier".Translate().ToString();
            if (comp == null || !Enabled(shop) || def == null || !def.IsNutritionGivingIngestible ||
                def.IsDrug || shop.parent.GetStoreSettings()?.filter.Allows(def) != true) return false;
            Map map = shop.Map;
            if (map == null) return false;
            read ??= new PlanningReadSnapshot(comp, map);
            if (comp.Orders.Any(o => Active(o) && o.status == OrderStatus.Accepted &&
                o.destKey == shop.Key && o.def == def && OrderUtility.BuyerStoreValid(o) && !BlockedByWorkforce(o, out _))) return true;
            if (!read.HasRoom(shop.parent, def))
            {
                failure = "PP_DeliveryNoDestination".Translate().ToString();
                return false;
            }
            var probe = new ProductionOrder {
                id = -1, def = def, quantity = 1, buyerPawn = shop.Owner, destKey = shop.Key,
                buyerAreaId = -1, buyerMapId = map.uniqueID, parentOrderId = -1,
                automatic = true, status = OrderStatus.Open
            };
            var available = read.Uncommitted(def);
            var areas = read.Areas.Where(a => a != shop.Shop);
            foreach (var area in areas)
            {
                if (read.Exports(area, def).Any(t => OrderUtility.AcceptsActual(probe, t) &&
                    (!available.TryGetValue(t, out int left) || left > 0))) return true;
                if (!Enabled(area)) continue;
                if (read.Raw(area).Contains(def)) return true;
                // Busy benches may produce the next batch later; the actual contract
                // acceptance still checks that no other bill is active.
                if (!ProductionIngredients.Available || Required == null)
                {
                    failure = "PP_OrderBlockedAdapter".Translate().ToString();
                    continue;
                }
                if (!read.Stores(area, StorageRole.Export).Any(p => read.HasRoom(p, def)))
                {
                    if (read.Recipes(area).Contains(def)) failure = "PP_OrderBlockedExport".Translate().ToString();
                    continue;
                }
                foreach (var bench in read.Benches(area))
                {
                    if (bench.BillStack == null) continue;
                    foreach (var recipe in (bench.def.AllRecipes ?? new List<RecipeDef>()).Where(r => r.AvailableNow &&
                        r.products != null && r.products.Count == 1 && r.products[0].thingDef == def && r.products[0].count > 0))
                    {
                        if (!read.CanMake(area, bench, recipe, out string workforceWhy))
                        {
                            failure = area.label + " / " + recipe.LabelCap + " — " + workforceWhy;
                            continue;
                        }
                        var bill = recipe.MakeNewBill() as Bill_Production;
                        if (bill == null) continue;
                        if (PlanInputs(comp, probe, area, recipe, bill, 1, out _, out string detail, read)) return true;
                        failure = area.label + " / " + detail;
                    }
                }
            }
            // Actual visiting trader offers, not an imaginary external supplier.
            return shop.Owner.Spawned && shop.Owner.Map == map && ShopUtility.EligibleBuyer(shop.Owner) &&
                ExternalJobs.Offers(shop.Owner, t => t.def == def).Any(x =>
                    x.price <= RetailCeiling(shop, def) && OrderUtility.AcceptsActual(probe, x.item));
        }

        // Fail closed on an unknown vanilla conversion: estimates alone must not create production bills.
        private static readonly MethodInfo Required = AccessTools.Method(typeof(IngredientCount), "CountRequiredOfFor",
            new[] { typeof(ThingDef), typeof(RecipeDef), typeof(Bill) }) ??
            AccessTools.Method(typeof(IngredientCount), "CountRequiredOfFor", new[] { typeof(ThingDef), typeof(RecipeDef) });
        internal static int Units(IngredientCount ing, ThingDef def, RecipeDef recipe, Bill bill)
        {
            if (Required == null) return -1;
            try { return Math.Max(0, Mathf.CeilToInt(Convert.ToSingle(Required.Invoke(ing, Required.GetParameters().Length == 3 ? new object[] { def, recipe, bill } : new object[] { def, recipe })))); }
            catch (Exception) { return -1; }
        }
        internal static IEnumerable<Thing> InputThings(PropertyArea area) =>
            area.cells.Where(c => c.InBounds(area.map)).SelectMany(c => area.map.thingGrid.ThingsListAt(c)).Distinct().Where(t =>
                t.def.category == ThingCategory.Item && AssetOwnership.OwnerOf(t) == area.Owner &&
                !t.IsForbidden(Faction.OfPlayer) && StorageRoles.RoleOf(t.Position.GetSlotGroup(area.map)?.parent) == StorageRole.None);

        private static bool PlanInputs(GameComponent_Orders comp, ProductionOrder contract, PropertyArea area, RecipeDef recipe, Bill_Production bill, int runs, out float cost, out string failure, PlanningReadSnapshot read = null)
        {
            failure = null;
            cost = recipe.workAmount * runs / (float)GenDate.TicksPerHour *
                EmploymentPolicy.EstimatedWage(area);
            if (recipe.ingredients == null || recipe.ingredients.Count == 0) return true;
            // The cache holds immutable facts. Each candidate gets its own consumable quantity pool.
            var pool = (read == null ? InputThings(area) : read.Inputs(area)).ToDictionary(t => t, t => t.stackCount);
            var inputStores = read == null ? OrderUtility.StoresIn(area, StorageRole.None) : read.Stores(area, StorageRole.None);
            var poolByDef = pool.Keys.ToLookup(t => t.def);
            var chosen = new HashSet<ThingDef>();
            double purchase = 0;
            var demand = GameComponent_Market.Instance?.CurrentDemand(area.map).FirstOrDefault(r =>
                r.def == contract.def && r.scope == (contract.destKey == null ? "" : contract.buyerAreaId >= 0 ? "W:" + contract.buyerAreaId : "S:" + contract.destKey));
            if (demand == null || demand.preferenceCount == 0)
                demand = GameComponent_Market.Instance?.CurrentDemand(area.map).FirstOrDefault(r => r.def == contract.def && r.scope == "");
            int ingredientIndex = 0;
            foreach (IngredientCount ing in recipe.ingredients)
            {
                ingredientIndex++;
                var options = ing.filter.AllowedThingDefs.Where(d => d != null && d.BaseMarketValue > 0 &&
                    (recipe.fixedIngredientFilter == null || recipe.fixedIngredientFilter.Allows(d)) &&
                    (ing.IsFixedIngredient || bill.ingredientFilter == null || bill.ingredientFilter.Allows(d)))
                    .Select(d => new { def = d, count = Units(ing, d, recipe, bill) })
                    .Where(x => x.count > 0).OrderBy(x => Value(x.def) * x.count / ConsumerPreferences.MaterialPreference(demand, contract.def, x.def)).ThenBy(x => x.def.defName).ToList();
                // Prefer a complete own-stock alternative; otherwise require an explicit input store and a local source.
                var pick = options.FirstOrDefault(x => poolByDef[x.def].Where(t => ing.filter.Allows(t) &&
                    (ing.IsFixedIngredient || bill.ingredientFilter == null || bill.ingredientFilter.Allows(t))).Sum(t => (long)pool[t]) >= (long)x.count * runs);
                if (pick == null)
                {
                    bool anyStore = false;
                    // Preserve ranking without scanning every remaining storage filter after a candidate wins.
                    foreach (var x in options)
                    {
                        if (InChain(comp, contract, x.def) || !inputStores.Any(p =>
                            p.GetStoreSettings()?.filter.Allows(x.def) == true &&
                            (read == null ? HasRoom(p, x.def) : read.HasRoom(p, x.def)))) continue;
                        anyStore = true;
                        if (!HasLocalSupplier(area, x.def, read) &&
                            !(read == null ? ExternalJobs.HasImportOffer(area, x.def) : read.HasImport(area, x.def))) continue;
                        pick = x;
                        break;
                    }
                    if (pick == null)
                    {
                        var names = string.Join(", ", (options.Count > 0 ? options.Select(x => x.def) :
                            ing.filter.AllowedThingDefs).Take(6).Select(d => d.LabelCap.ToString()));
                        string reason = options.Count == 0 ? "PP_InputNoOptions" :
                            !anyStore ? "PP_InputNoStore" : "PP_InputNoSupply";
                        failure = reason.Translate(recipe.LabelCap, ingredientIndex, names).ToString();
                        return false;
                    }
                }
                chosen.Add(pick.def);
                long need = (long)pick.count * runs;
                cost += (float)(need * Value(pick.def));
                foreach (Thing t in poolByDef[pick.def].Where(t => ing.filter.Allows(t) &&
                    (ing.IsFixedIngredient || bill.ingredientFilter == null || bill.ingredientFilter.Allows(t))))
                {
                    int n = (int)Math.Min(need, pool[t]); pool[t] -= n; need -= n;
                    if (need == 0) break;
                }
                // A feasible same-owner export/production source needs no cash transfer; the
                // base opportunity cost is still retained in the producer's profitability estimate.
                if (need > 0 && !HasOwnSupply(comp, area.map, area, area.Owner, pick.def, read))
                {
                    int expected = ExpectedInputPrice(area, pick.def, read);
                    purchase += need * (double)expected;
                    cost += (float)(need * (expected - Value(pick.def)));
                }
            }
            if (purchase > FreeBudget(comp, area.Owner))
            {
                failure = "PP_InputNoBudget".Translate(recipe.LabelCap, Math.Ceiling(purchase), FreeBudget(comp, area.Owner)).ToString();
                return false;
            }
            if (bill.ingredientFilter != null)
            {
                bill.ingredientFilter.SetDisallowAll();
                foreach (ThingDef def in chosen) bill.ingredientFilter.SetAllow(def, true);
            }
            if (!float.IsNaN(cost) && !float.IsInfinity(cost)) return true;
            failure = "PP_InputInvalidCost".Translate(recipe.LabelCap).ToString();
            return false;
        }
        internal static int RetailCeiling(ShopStore shop, ThingDef def) =>
            Price(def.BaseMarketValue * Mathf.Clamp((GameComponent_Market.Instance?.IndexOf(def) ?? 1f) *
                shop.AutoMultiplier(def), .5f, 2.5f) * .85f);

        private static bool CanRetailReprice(ShopStore shop, ThingDef def, int wholesale)
        {
            if (!Enabled(shop) || !shop.CanRaiseForProcurement(def, wholesale)) return false;
            var row = GameComponent_Market.Instance?.CurrentDemand(shop.Map)
                .FirstOrDefault(r => r.scope == "S:" + shop.Key && r.def == def);
            if (row == null || row.solventUnmet <= 0 || row.retailStock > 0) return false;
            // Do not jump the price if nobody could afford even one unit at the proposed retail price.
            int retail = Price(wholesale / .85f);
            return shop.Map.mapPawns.FreeColonistsSpawned.Any(p => p != shop.Owner && ShopUtility.EligibleBuyer(p) &&
                TransactionBudget.Available(p, emergencyFood: def.IsNutritionGivingIngestible && !def.IsDrug &&
                    p.needs?.food != null && p.needs.food.CurLevelPercentage <= .30f) >= retail);
        }

        private static int ExpectedInputPrice(PropertyArea buyer, ThingDef def, PlanningReadSnapshot read = null)
            => read == null ? CalculateInputPrice(buyer, def, null) :
                read.Price(buyer, def, () => CalculateInputPrice(buyer, def, read));

        private static int CalculateInputPrice(PropertyArea buyer, ThingDef def, PlanningReadSnapshot read)
        {
            var comp = GameComponent_Orders.Instance;
            var uncommitted = read == null ? SupplierCompetition.Uncommitted(comp, buyer.map, def) : read.Uncommitted(def);
            var areas = (read == null ? OrderUtility.Enterprises().Where(a => a.map == buyer.map) : read.Areas).Where(a => a != buyer).ToList();
            var prices = areas.Where(a => a.Owner != buyer.Owner).SelectMany(a => read == null ? OrderUtility.ExportThings(a, def) : read.Exports(a, def))
                .Where(t => !uncommitted.TryGetValue(t, out int left) || left > 0)
                .Select(SupplierCompetition.ExportPrice)
                .Concat((read == null ? StorageRoles.ShopStores(buyer.map) : read.Shops).Where(shop => shop.IsOpen && shop.Owner != buyer.Owner)
                    .SelectMany(shop => (read == null ? shop.Stock() : read.Retail(shop)).Where(t => t.def == def &&
                        (!uncommitted.TryGetValue(t, out int left) || left > 0)).Select(t => ShopUtility.UnitPrice(shop, t))))
                .ToList();
            // Do not lock an actual purchase to a cheaper imaginary harvest.
            if (prices.Count > 0) return prices.Min();
            if (areas.Any(a => a.Owner != buyer.Owner && (read == null ? RawSupply.CanSupply(a, def) : read.Raw(a).Contains(def))))
                prices.Add(Price(Value(def) * .8f));
            // An import candidate is still subject to the existing external settlement and storage checks.
            if (read == null ? ExternalJobs.HasImportOffer(buyer, def) : read.HasImport(buyer, def))
                prices.AddRange(ExternalJobs.Offers(buyer.Owner, t => t.def == def)
                    .Where(x => x.price <= Price(Value(def) * 1.25f) &&
                        (read == null ? OrderUtility.StoresIn(buyer, StorageRole.None) : read.Stores(buyer, StorageRole.None)).Any(p => p.GetStoreSettings()?.AllowedToAccept(x.item) == true))
                    .Select(x => x.price));
            // A not-yet-produced intermediate has no physical quote; use the existing bounded estimate.
            return prices.Count > 0 ? prices.Min() : Price(Value(def) * 1.25f);
        }
        private static int InputCeiling(PropertyArea buyer, ThingDef def)
            => ExpectedInputPrice(buyer, def);

        // Urgent child inputs should switch to a real alternative export without
        // waiting an arbitrary two hours for a forecast crop.
        internal static void RefreshUrgentRawInputs(GameComponent_Orders comp, int now)
        {
            foreach (var o in comp.Orders.Where(o => o.automatic && o.rawProduction &&
                o.status == OrderStatus.Accepted && o.buyerAreaId >= 0 && o.parentOrderId >= 0 &&
                !o.InTransit && o.ready == 0).OrderBy(o => o.id).ToList())
            {
                var parent = comp.Orders.Find(p => p.id == o.parentOrderId);
                if (!ProductionRecovery.Manufacturing(parent)) continue;
                try { TryReplaceStalledRaw(comp, o, urgent: true); }
                catch (Exception e) { Log.Warning("[PrivateProperty] v48 urgent raw quote failed: " + e.GetBaseException().Message); }
            }
        }

        internal static bool TryReplaceStalledRaw(GameComponent_Orders comp, ProductionOrder o, bool urgent = false)
        {
            if (o == null || !o.automatic || !o.rawProduction || o.status != OrderStatus.Accepted ||
                !BuyerEnabled(o) || !SupplyResponseRules.MayReplaceRaw(Find.TickManager.TicksGame,
                    Math.Max(o.createdTick, o.lastProgressTick), GenDate.TicksPerHour * 2, urgent,
                    o.Remaining, o.ready, o.InTransit))
                return false;
            var current = o.Supplier();
            Map map = StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey));
            if (map == null || current == null) return false;
            // Recheck actual allocation, not only the last snapshot: a harvest might have
            // arrived during the preceding ticks. Don't abandon a supplier with allocated stock.
            if (OrderUtility.SourceThings(o).Any(t => OrderUtility.AcceptsActual(o, t) &&
                OrderUtility.AllocatedFor(o, t) > 0)) return false;
            long budget = o.internalTransfer ? long.MaxValue : FreeBudget(comp, o.buyerPawn, o);
            if (!o.internalTransfer && (!BankUtility.Backed(ThingDefOf.Silver) || budget <= 0)) return false;
            var free = SupplierCompetition.Uncommitted(comp, map, o.def);
            var alternatives = new List<(PropertyArea area, Thing item, int units, int price, float score)>();
            foreach (var area in OrderUtility.Enterprises().Where(a => a.map == map && a != current &&
                a != OrderUtility.BuyerShopArea(o) &&
                (o.internalTransfer ? a.Owner == o.buyerPawn : a.Owner != o.buyerPawn)))
                foreach (var group in OrderUtility.ExportThings(area, o.def).Where(t => OrderUtility.AcceptsActual(o, t))
                    .GroupBy(t => new { t.Stuff, quality = SupplierCompetition.Quality(t),
                        condition = SupplierCompetition.Condition(t), price = o.internalTransfer ? 0 : SupplierCompetition.ExportPrice(t) }))
                {
                    int price = group.Key.price;
                    if (price > o.agreedPerUnit &&
                        (o.buyerAreaId < 0 || price > Price(Value(o.def) * 1.25f))) continue;
                    var candidates = group.Where(t => !free.TryGetValue(t, out int left) || left > 0).ToList();
                    if (candidates.Count == 0) continue;
                    long stock = candidates.Sum(t => (long)(free.TryGetValue(t, out int left) ? left : t.stackCount));
                    int units = (int)Math.Min(o.Remaining, Math.Min(stock, o.internalTransfer ? long.MaxValue : budget / Math.Max(1, price)));
                    if (units <= 0 || !o.internalTransfer &&
                        ((long)price * units > int.MaxValue || GameComponent_Bank.Instance?.CanReceiveSale(area.Owner, price * units) != true)) continue;
                    Thing item = candidates.OrderBy(t => SupplierCompetition.Distance(o, t.Position)).ThenBy(t => t.thingIDNumber).First();
                    float score = SupplierCompetition.Score(o, units, price, SupplierCompetition.ActualFit(SupplierCompetition.Preference(o, map), item),
                        SupplierCompetition.Distance(o, item.Position), 0);
                    alternatives.Add((area, item, units, price, score));
                }
            if (alternatives.Count == 0) return false;
            var best = alternatives.OrderByDescending(x => x.score).ThenByDescending(x => x.units).ThenBy(x => x.price)
                .ThenBy(x => x.area.id).ThenBy(x => x.item.thingIDNumber).First();
            ProductionOrder replacement = o;
            if (o.delivered > 0 || best.price > o.agreedPerUnit)
            {
                // Keep the paid portion and historical seller/price; a higher quote is a NEW agreement.
                replacement = comp.Create(o.def, o.Remaining, o.buyerPawn, o.destKey);
                replacement.automatic = true;
                replacement.internalTransfer = o.internalTransfer;
                replacement.buyerMapId = o.buyerMapId;
                replacement.buyerAreaId = o.buyerAreaId;
                replacement.parentOrderId = o.parentOrderId;
                OrderUtility.Cancel(o);
            }
            else RawSupply.ClearMarks(o);
            replacement.rawProduction = false;
            replacement.maxPerUnit = replacement.offerPerUnit = best.price;
            replacement.payBlockedUntil = 0;
            Accept(replacement, map, best.area, best.area.Owner, best.units, best.price, true);
            SupplierCompetition.Bind(replacement, best.item);
            OrderUtility.NoteParentProgress(replacement);
            replacement.Trace("PP_DeliveryResourced");
            return true;
        }

        private static bool RecipeSupply(PropertyArea a, ThingDef def)
        {
            return OrderUtility.StoresIn(a, StorageRole.Export).Count > 0 &&
                OrderUtility.BenchesIn(a).Any(b => b.def.AllRecipes != null && b.def.AllRecipes.Any(r => r.AvailableNow &&
                    r.products != null && r.products.Count == 1 && r.products[0].thingDef == def && ProductionWorkforce.CanMake(a, b, r, out _)));
        }
        private static bool HasOwnSupply(GameComponent_Orders comp, Map map, PropertyArea buyerPlot, Pawn owner, ThingDef def,
            PlanningReadSnapshot read = null)
        {
            var areas = read == null ? OrderUtility.Enterprises().Where(a => a.map == map) : read.Areas;
            return areas.Any(a => a != buyerPlot && a.Owner == owner &&
                ((read == null ? OrderUtility.ExportStock(a, def) : read.Exports(a, def).Sum(t => (long)t.stackCount))
                    > comp.Orders.Where(o => Active(o) && o.Supplier() == a && o.def == def).Sum(o => (long)o.Remaining) ||
                    (Enabled(a) && !comp.Orders.Any(o => Active(o) && o.Supplier() == a && !o.stockOnly) &&
                    (read == null ? RecipeSupply(a, def) || RawSupply.CanSupply(a, def) :
                        read.Stores(a, StorageRole.Export).Count > 0 && read.QualifiedRecipes(a).Contains(def) || read.Raw(a).Contains(def)))));
        }
        private static bool HasLocalSupplier(PropertyArea buyer, ThingDef def, PlanningReadSnapshot read = null)
            => read == null ? CalculateLocalSupplier(buyer, def, null) :
                read.Local(buyer, def, () => CalculateLocalSupplier(buyer, def, read));

        private static bool CalculateLocalSupplier(PropertyArea buyer, ThingDef def, PlanningReadSnapshot read)
        {
            var comp = GameComponent_Orders.Instance;
            if (comp == null) return false;
            var available = read == null ? SupplierCompetition.Uncommitted(comp, buyer.map, def) : read.Uncommitted(def);
            var stores = read == null ? OrderUtility.StoresIn(buyer, StorageRole.None) : read.Stores(buyer, StorageRole.None);
            bool Buyable(Thing t) => t.def == def &&
                (!available.TryGetValue(t, out int left) || left > 0) &&
                stores.Any(p => p.GetStoreSettings()?.AllowedToAccept(t) == true &&
                    (read == null ? HasRoom(p, def) : read.HasRoom(p, def)));
            var shops = read == null ? StorageRoles.ShopStores(buyer.map) : read.Shops;
            if (shops.Any(s => s.IsOpen && s.Owner != buyer.Owner &&
                (read == null ? s.Stock() : read.Retail(s)).Any(Buyable))) return true;
            var areas = read == null ? OrderUtility.Enterprises().Where(a => a.map == buyer.map) : read.Areas;
            return areas.Any(a => a != buyer &&
                ((read == null ? OrderUtility.ExportThings(a, def) : read.Exports(a, def)).Any(Buyable) ||
                    Enabled(a) && (read == null ? RecipeSupply(a, def) || RawSupply.CanSupply(a, def) :
                        read.Stores(a, StorageRole.Export).Count > 0 && read.QualifiedRecipes(a).Contains(def) || read.Raw(a).Contains(def))));
        }
    }
}
