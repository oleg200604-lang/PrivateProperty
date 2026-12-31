using System;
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
    // Null def is allowed only for a named need category (no observed suitable product).
    // Scope: "" = colony; S:<storage key> = retail; W:<area ID> = workshop.
    public sealed class DemandRow : IExposable
    {
        public string scope = "", category = "";
        public ThingDef def;
        public int consumed, retail, wholesale, internalMoved;
        public long retailSilver;
        public int externalImported, externalExported;
        public long externalImportSilver, externalExportSilver;
        public float coldWish, heatWish;
        public int preferenceCount, preferenceVotes;
        public ThingDef preferredStuff;
        internal void Prefer(Pawn pawn, Thing item)
        {
            if (!(item is Apparel) && def?.apparel == null && category != "Apparel") return;
            var climate = ConsumerPreferences.Climate(pawn);
            coldWish += climate.cold; heatWish += climate.heat; preferenceCount++;
            if (item?.Stuff == null) return;
            // Bounded majority candidate, not an item or a second demand count.
            if (preferenceVotes == 0) { preferredStuff = item.Stuff; preferenceVotes = 1; }
            else if (preferredStuff == item.Stuff) preferenceVotes++;
            else if (--preferenceVotes == 0) preferredStuff = null;
        }
        public float solventUnmet;
        public float needed, unmet, solvent, publicStock, retailStock, exportStock, ordered, procurement, procurementSolvent, reservedExport, priceIndex;
        public void ExposeData()
        {
            Scribe_Values.Look(ref scope, "scope", "");
            Scribe_Values.Look(ref category, "category", "");
            Scribe_Defs.Look(ref def, "def");
            Scribe_Values.Look(ref consumed, "consumed");
            Scribe_Values.Look(ref retail, "retail");
            Scribe_Values.Look(ref wholesale, "wholesale");
            Scribe_Values.Look(ref internalMoved, "internalMoved");
            Scribe_Values.Look(ref retailSilver, "retailSilver");
            Scribe_Values.Look(ref externalImported, "externalImportedV26");
            Scribe_Values.Look(ref externalExported, "externalExportedV26");
            Scribe_Values.Look(ref externalImportSilver, "externalImportSilverV26");
            Scribe_Values.Look(ref externalExportSilver, "externalExportSilverV26");
            Scribe_Values.Look(ref needed, "needed");
            Scribe_Values.Look(ref unmet, "unmet");
            Scribe_Values.Look(ref solvent, "solvent");
            Scribe_Values.Look(ref solventUnmet, "solventUnmetV36");
            Scribe_Values.Look(ref publicStock, "publicStock");
            Scribe_Values.Look(ref retailStock, "retailStock");
            Scribe_Values.Look(ref exportStock, "exportStock");
            Scribe_Values.Look(ref ordered, "ordered");
            Scribe_Values.Look(ref procurement, "procurement");
            Scribe_Values.Look(ref procurementSolvent, "procurementSolvent");
            Scribe_Values.Look(ref reservedExport, "reservedExport");
            Scribe_Values.Look(ref priceIndex, "priceIndex");
            Scribe_Values.Look(ref coldWish, "coldWishV261");
            Scribe_Values.Look(ref heatWish, "heatWishV261");
            Scribe_Values.Look(ref preferenceCount, "preferenceCountV261");
            Scribe_Values.Look(ref preferenceVotes, "preferenceVotesV261");
            Scribe_Defs.Look(ref preferredStuff, "preferredStuffV261");
        }
        internal void ResetSample()
        {
            coldWish = heatWish = 0; preferenceCount = preferenceVotes = 0; preferredStuff = null;
            needed = unmet = solvent = solventUnmet = publicStock = retailStock = exportStock = ordered = procurement = procurementSolvent = reservedExport = priceIndex = 0;
        }
    }

    public sealed class DemandDay : IExposable
    {
        public int mapId, day;
        public bool hasTemperature;
        // Nutritional need is separate from product-unit rows: not an extra commodity or transaction.
        public bool hasFoodSample;
        public float foodNutritionNeeded, foodNutritionCovered, foodNutritionPaid, foodNutritionSolventUnmet;
        public float lowTemperature, highTemperature;
        public List<DemandRow> rows = new List<DemandRow>();
        public CashFlowDay cashFlow;
        private Dictionary<(string scope, ThingDef def, string category), DemandRow> rowLookup;
        internal void InvalidateRows() => rowLookup = null;
        public void ExposeData()
        {
            Scribe_Values.Look(ref mapId, "mapId");
            Scribe_Values.Look(ref day, "day");
            Scribe_Values.Look(ref hasTemperature, "hasTemperatureV261");
            Scribe_Values.Look(ref hasFoodSample, "hasFoodSampleV30");
            Scribe_Values.Look(ref foodNutritionNeeded, "foodNutritionNeededV30");
            Scribe_Values.Look(ref foodNutritionCovered, "foodNutritionCoveredV30");
            Scribe_Values.Look(ref foodNutritionPaid, "foodNutritionPaidV30");
            Scribe_Values.Look(ref foodNutritionSolventUnmet, "foodNutritionSolventUnmetV30");
            Scribe_Values.Look(ref lowTemperature, "lowTemperatureV261");
            Scribe_Values.Look(ref highTemperature, "highTemperatureV261");
            Scribe_Collections.Look(ref rows, "rows", LookMode.Deep);
            Scribe_Deep.Look(ref cashFlow, "cashFlowV31");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (rows == null) rows = new List<DemandRow>();
                rows.RemoveAll(r => r == null || (r.def == null && string.IsNullOrEmpty(r.category)));
                InvalidateRows();
            }
        }
        internal void ResetFoodSample()
        {
            hasFoodSample = false;
            foodNutritionNeeded = foodNutritionCovered = foodNutritionPaid = foodNutritionSolventUnmet = 0f;
        }
        internal DemandRow Row(string scope, ThingDef def, string category = "")
        {
            if (rowLookup == null)
            {
                rowLookup = new Dictionary<(string, ThingDef, string), DemandRow>();
                foreach (DemandRow existing in rows)
                {
                    var existingKey = (existing.scope, existing.def, existing.category);
                    if (!rowLookup.ContainsKey(existingKey)) rowLookup.Add(existingKey, existing);
                }
            }
            var key = (scope, def, category);
            if (rowLookup.TryGetValue(key, out DemandRow r)) return r;
            r = new DemandRow { scope = scope, def = def, category = category };
            rows.Add(r);
            rowLookup.Add(key, r);
            return r;
        }
    }

    public partial class GameComponent_Market
    {
        public const int DemandHistoryDays = 30;
        private List<DemandDay> demandDays = new List<DemandDay>();
        private int lastDemandSample = -1;
        private static int Day => Find.TickManager.TicksGame / GenDate.TicksPerDay;
        private DemandDay CurrentDay(Map map)
        {
            DemandDay d = demandDays.Find(x => x.mapId == map.uniqueID && x.day == Day);
            if (d == null)
            {
                d = new DemandDay { mapId = map.uniqueID, day = Day };
                demandDays.Add(d);
            }
            return d;
        }
        // Read-only by convention: callers must not mutate returned rows.
        public IEnumerable<DemandDay> DemandHistory(Map map) => demandDays.Where(x => map != null && x.mapId == map.uniqueID).OrderByDescending(x => x.day);
        public IEnumerable<DemandRow> CurrentDemand(Map map) => demandDays.Where(x => map != null && x.mapId == map.uniqueID && x.day == Day).SelectMany(x => x.rows);
        private void ExposeDemand()
        {
            Scribe_Collections.Look(ref demandDays, "demandDaysV22", LookMode.Deep);
            Scribe_Values.Look(ref lastDemandSample, "lastDemandSampleV22", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (demandDays == null) demandDays = new List<DemandDay>();
                demandDays.RemoveAll(d => d == null);
            }
        }
        private int AddUnits(int before, int count) => (int)Math.Min(int.MaxValue, (long)before + Math.Max(0, count));
        public void ObserveConsumption(Map map, ThingDef def, int count)
        {
            if (map == null || def == null || count <= 0 || !map.IsPlayerHome) return;
            DemandRow r = CurrentDay(map).Row("", def);
            r.consumed = AddUnits(r.consumed, count);
            r.priceIndex = IndexOf(def);
        }
        public void ObserveRetail(Map map, string store, ThingDef def, int count, int silver)
        {
            if (map == null || def == null || count <= 0 || store == null) return;
            DemandDay d = CurrentDay(map);
            DemandRow c = d.Row("", def), s = d.Row("S:" + store, def);
            c.retail = AddUnits(c.retail, count);
            s.retail = AddUnits(s.retail, count);
            c.retailSilver += Math.Max(0, silver);
            s.retailSilver += Math.Max(0, silver);
            c.priceIndex = s.priceIndex = IndexOf(def);
            ObserveRetailCash(map, store, silver);
        }
        public void ObserveWholesale(Map map, ProductionOrder order, int count)
        {
            if (map == null || order?.def == null || count <= 0) return;
            DemandDay d = CurrentDay(map);
            DemandRow c = d.Row("", order.def);
            c.wholesale = AddUnits(c.wholesale, count);
            c.priceIndex = IndexOf(order.def);
            if (order.supplierMapId == map.uniqueID)
            {
                DemandRow w = d.Row(order.sourceStoreKey != null ? "S:" + order.sourceStoreKey : "W:" + order.supplierAreaId, order.def);
                w.wholesale = AddUnits(w.wholesale, count);
                w.priceIndex = c.priceIndex;
            }
        }
        public void ObserveInternalTransfer(Map map, ProductionOrder order, int count)
        {
            if (map == null || order?.def == null || count <= 0 || !order.internalTransfer) return;
            DemandDay d = CurrentDay(map);
            DemandRow c = d.Row("", order.def);
            DemandRow w = d.Row("W:" + order.supplierAreaId, order.def);
            c.internalMoved = AddUnits(c.internalMoved, count);
            w.internalMoved = AddUnits(w.internalMoved, count);
            c.priceIndex = w.priceIndex = IndexOf(order.def);
            if (order.destKey != null)
            {
                string scope = order.buyerAreaId >= 0 ? "W:" + order.buyerAreaId : "S:" + order.destKey;
                DemandRow destination = d.Row(scope, order.def);
                destination.internalMoved = AddUnits(destination.internalMoved, count);
                destination.priceIndex = c.priceIndex;
            }
        }
        public void ObserveExternal(Map map, ThingDef def, int count, int silver, bool importing, string scope = "")
        {
            if (map == null || !map.IsPlayerHome || def == null || count <= 0 || silver <= 0) return;
            DemandDay day = CurrentDay(map);
            var rows = new List<DemandRow> { day.Row("", def) };
            if (!string.IsNullOrEmpty(scope)) rows.Add(day.Row(scope, def));
            foreach (DemandRow row in rows)
            {
                if (importing) { row.externalImported = AddUnits(row.externalImported, count); row.externalImportSilver += silver; }
                else { row.externalExported = AddUnits(row.externalExported, count); row.externalExportSilver += silver; }
            }
            ObserveExternalCash(map, silver, importing, scope);
        }
        internal void SampleDemand(int now)
        {
            if (lastDemandSample == now) return;
            lastDemandSample = now;
            demandDays.RemoveAll(d => d.day < Day - DemandHistoryDays + 1);
            var procurement = new List<KeyValuePair<DemandRow, Pawn>>();
            foreach (Map map in Find.Maps.Where(m => m.IsPlayerHome).OrderBy(m => m.uniqueID))
            {
                DemandDay d = CurrentDay(map);
                float outside = map.mapTemperature.OutdoorTemp;
                if (!float.IsNaN(outside) && !float.IsInfinity(outside))
                {
                    d.lowTemperature = d.hasTemperature ? Mathf.Min(d.lowTemperature, outside) : outside;
                    d.highTemperature = d.hasTemperature ? Mathf.Max(d.highTemperature, outside) : outside;
                    d.hasTemperature = true;
                }
                foreach (DemandRow row in d.rows) row.ResetSample();
                d.ResetFoodSample();
                int procurementStart = procurement.Count;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string error = null;
                var preview = new FoodPreviewMetrics();
                try { DemandSampler.Sample(this, map, d, procurement, preview); }
                catch (Exception e)
                {
                    procurement.RemoveRange(procurementStart, procurement.Count - procurementStart);
                    d.ResetFoodSample();
                    foreach (DemandRow row in d.rows) row.ResetSample();
                    error = e.GetBaseException().Message;
                    Log.Warning("[PrivateProperty] Demand sample failed: " + error);
                }
                foreach (DemandRow row in d.rows)
                    if (row.def != null) row.priceIndex = IndexOf(row.def);
                d.rows.RemoveAll(r => r.consumed == 0 && r.retail == 0 && r.wholesale == 0 && r.internalMoved == 0 && r.externalImported == 0 && r.externalExported == 0 &&
                    r.needed == 0 && r.unmet == 0 && r.solvent == 0 && r.publicStock == 0 && r.retailStock == 0 &&
                    r.exportStock == 0 && r.reservedExport == 0 && r.ordered == 0 && r.procurement == 0);
                d.InvalidateRows();
                RecordSample(map, now, clock.Elapsed.TotalMilliseconds, error, preview);
            }
            ProcurementError = null;
            try { DemandSampler.AllocateProcurement(this, procurement); }
            catch (Exception e)
            {
                foreach (var item in procurement) item.Key.procurementSolvent = 0;
                ProcurementError = e.GetBaseException().Message;
                Log.Warning("[PrivateProperty] Procurement estimate failed: " + ProcurementError);
            }
        }
        internal float RetailRate(Map map, string scope, ThingDef def)
        {
            // Complete observed days only; include zero-sale days.
            var days = DemandHistory(map).Where(d => d.day < Day).Take(7).ToList();
            return days.Count == 0 ? 0f : days.Average(d => (float)d.rows.Where(r => r.scope == scope && r.def == def).Sum(r => (long)r.retail + (scope.StartsWith("S:") ? r.wholesale : 0)));
        }
    }

    internal static class DemandSampler
    {
        private sealed class Offer
        {
            public Thing thing;
            public ShopStore shop;
            public int left, price;
        }
        private static bool Active(ProductionOrder o) => o != null && o.def != null && o.Remaining > 0 &&
            (o.status == OrderStatus.Open || o.status == OrderStatus.Accepted) && OrderUtility.BuyerStoreValid(o);
        internal static void Sample(GameComponent_Market market, Map map, DemandDay day, List<KeyValuePair<DemandRow, Pawn>> procurement, FoodPreviewMetrics preview)
        {
            var planning = new PlanningReadSnapshot(GameComponent_Orders.Instance, map);
            var shops = planning.Shops;
            var items = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
                .Where(t => t.Spawned && t.def.category == ThingCategory.Item && !t.IsForbidden(Faction.OfPlayer) && !BankUtility.IsInVault(t)).Distinct().ToList();
            var offers = new List<Offer>();
            var retail = new SupplierCompetition.RetailSample(map);
            bool backed = BankUtility.Backed(ThingDefOf.Silver);
            var listed = new HashSet<Thing>();
            foreach (ShopStore shop in shops)
                foreach (Thing t in planning.Retail(shop))
                    if (listed.Add(t))
                    {
                        offers.Add(new Offer { thing = t, shop = shop, left = retail.Available(shop, t), price = ShopUtility.UnitPrice(shop, t) });
                        day.Row("", t.def).retailStock += t.stackCount;
                        day.Row("S:" + shop.Key, t.def).retailStock += t.stackCount;
                    }
            foreach (Thing t in items)
            {
                if (listed.Contains(t)) continue;
                PropertyArea area = PrivateZoneUtility.GetAt(t.Position, map);
                if ((StorageRoles.RoleOf(t.Position.GetSlotGroup(map)?.parent) == StorageRole.Export ||
                    RawSupply.FarmStock(t, area, planning.FarmCrops(area))) &&
                    OrderUtility.ExportEligible(t, area, planning.FarmCrops(area)))
                {
                    day.Row("", t.def).exportStock += t.stackCount;
                    day.Row("W:" + area.id, t.def).exportStock += t.stackCount;
                    continue;
                }
                if (AssetOwnership.OwnerOf(t) == null) day.Row("", t.def).publicStock += t.stackCount;
                if (t.def.IsNutritionGivingIngestible || t is Apparel || t.def.IsDrug)
                    offers.Add(new Offer { thing = t, left = t.stackCount });
            }
            var orders = (GameComponent_Orders.Instance?.Orders ?? new List<ProductionOrder>()).Where(Active).ToList();
            foreach (ProductionOrder o in orders)
            {
                if (o.status == OrderStatus.Accepted && o.supplierMapId == map.uniqueID && o.sourceStoreKey == null)
                {
                    DemandRow w = day.Row("W:" + o.supplierAreaId, o.def);
                    float reserved = Mathf.Min(Mathf.Max(0, o.ready), Mathf.Max(0, w.exportStock - w.reservedExport));
                    w.reservedExport += reserved;
                    day.Row("", o.def).reservedExport += reserved;
                }
                // Legacy colony orders have no destination map until accepted.
                Map destination = o.destKey == null ? o.Supplier()?.map : StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey));
                if (destination == map)
                {
                    day.Row("", o.def).ordered += o.Remaining;
                    if (o.destKey != null) day.Row(o.buyerAreaId >= 0 ? "W:" + o.buyerAreaId : "S:" + o.destKey, o.def).ordered += o.Remaining;
                }
            }
            // Cold start: only products of currently researched local workshop recipes.
            var bootstrap = planning.Areas.Where(a => a.autoProduction &&
                planning.Stores(a, StorageRole.Export).Count > 0).SelectMany(a => planning.Recipes(a))
                .Concat(planning.Areas.SelectMany(a => planning.Raw(a)))
                .Concat(day.rows.Where(r => r.scope == "" && r.exportStock > 0).Select(r => r.def))
                .Where(d => d != null && d.BaseMarketValue > 0).Distinct().OrderBy(d => d.BaseMarketValue)
                .ThenBy(d => d.defName).ToList();
            day.hasFoodSample = true;
            // Group historical sales once, not once for every hungry or poorly dressed pawn.
            var history = market.DemandHistory(map).Take(8).SelectMany(d => d.rows)
                .Where(r => r.scope.StartsWith("S:") && r.def != null && r.retail > 0)
                .GroupBy(r => (scope: r.scope, def: r.def)).ToList();
            var historyByShop = market.DemandHistory(map).Take(8).SelectMany(d => d.rows)
                .Where(r => r.scope.StartsWith("S:") && r.def != null && (r.retail > 0 || r.wholesale > 0))
                .ToLookup(r => r.scope, r => r.def);
            var completeDays = market.DemandHistory(map).Where(d => d.day < day.day).Take(7).ToList();
            var rates = completeDays.SelectMany(d => d.rows).Where(r => r.scope.StartsWith("S:") && r.def != null)
                .GroupBy(r => (r.scope, r.def)).ToDictionary(g => g.Key,
                    g => (float)g.Sum(r => (long)r.retail + r.wholesale) / completeDays.Count);
            var foodSupply = new Dictionary<(string key, ThingDef def), bool>();
            bool CanProcureFood(ShopStore shop, ThingDef def)
            {
                var key = (shop.Key, def);
                if (!foodSupply.TryGetValue(key, out bool ok))
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    try { foodSupply[key] = ok = AutoProduction.CanProcureFood(GameComponent_Orders.Instance, shop, def, out _, planning); }
                    finally { preview.calls++; preview.milliseconds += clock.Elapsed.TotalMilliseconds; }
                }
                return ok;
            }
            var buyers = map.mapPawns.FreeColonists.Where(ShopUtility.EligibleBuyer).OrderBy(p => p.thingIDNumber).ToList();
            var foodPawns = buyers.Where(p => p.needs?.food != null && p.DevelopmentalStage != DevelopmentalStage.Baby).ToList();
            preview.basicReserve = foodPawns.Sum(p => p.needs.food.MaxLevel);
            preview.basicNutrition = offers.Where(o => o.left > 0 && FoodPriority.Basic(o.thing.def) &&
                !ShopConsumer.BabyFood(o.thing.def) && (o.shop != null && o.shop.IsOpen ||
                o.shop == null && AssetOwnership.OwnerOf(o.thing) == null &&
                (PrivateZoneUtility.GetAt(o.thing.Position, map) is PropertyArea plot ?
                    plot.type == PrivateZoneType.Public || plot.Owner == null : true)))
                .Sum(o => Mathf.Max(0f, o.thing.GetStatValue(StatDefOf.Nutrition)) * o.left);
            preview.criticalHunger = foodPawns.Any(p => p.needs.food.CurLevelPercentage <= .30f &&
                !ShopConsumer.HasEnoughCarriedFood(p));
            preview.basicFoodFirst = FoodSelection.BasicsFirst(preview.basicNutrition, preview.basicReserve, preview.criticalHunger);
            foreach (Pawn pawn in buyers)
                SamplePawn(market, map, day, pawn, offers, shops, bootstrap, history, backed, CanProcureFood, preview.basicFoodFirst);
            foreach (ShopStore shop in shops)
            {
                string scope = "S:" + shop.Key;
                var filter = shop.parent.GetStoreSettings()?.filter;
                if (filter == null) continue;
                var defs = day.rows.Where(r => r.scope == scope && r.def != null).Select(r => r.def)
                    .Concat(historyByShop[scope]).Distinct().ToList();
                foreach (ThingDef def in defs.Where(d => filter.Allows(d)))
                {
                    DemandRow r = day.Row(scope, def);
                    rates.TryGetValue((scope, def), out float rate);
                    float target = Mathf.Max(rate, (float)r.retail + r.wholesale);
                    // Solvent current unmet requests are assigned to a single store, not every store.
                    r.procurement = Mathf.Max(0, Mathf.Max(target, r.solvent) - r.retailStock - r.ordered);
                }
            }
            var workshops = OrderUtility.Enterprises().Where(a => a.map == map).OrderBy(a => a.id).ToList();
            var availableUnits = offers.ToDictionary(o => o.thing, o => o.left);
            var publicPool = items.Where(t => AssetOwnership.OwnerOf(t) == null && !listed.Contains(t) &&
                StorageRoles.RoleOf(t.Position.GetSlotGroup(map)?.parent) == StorageRole.None)
                .ToDictionary(t => t, t => availableUnits.TryGetValue(t, out int left) ? left : t.stackCount);
            var publicBenches = map.listerThings.AllThings.OfType<Building_WorkTable>().Where(b => b.Faction == Faction.OfPlayer && AssetOwnership.OwnerOf(b) == null);
            SampleBills(day, "", publicBenches, publicPool);
            SampleConstruction(day, map, publicPool);
            foreach (PropertyArea area in workshops)
                SampleWorkshop(day, area, items, availableUnits);
            foreach (DemandRow row in day.rows.Where(r => r.scope.StartsWith("W:")))
                row.procurement = Mathf.Max(0, row.procurement - row.ordered);
            var owners = shops.ToDictionary(s => "S:" + s.Key, s => s.Owner);
            foreach (PropertyArea area in workshops) owners["W:" + area.id] = area.Owner;
            foreach (DemandRow row in day.rows.Where(r => r.def != null && r.procurement > 0 && owners.ContainsKey(r.scope))
                .OrderBy(r => r.scope).ThenBy(r => r.def.defName))
                procurement.Add(new KeyValuePair<DemandRow, Pawn>(row, owners[row.scope]));
        }
        internal static void AllocateProcurement(GameComponent_Market market, List<KeyValuePair<DemandRow, Pawn>> procurement)
        {
            var budgets = new Dictionary<Pawn, long>();
            bool backed = BankUtility.Backed(ThingDefOf.Silver);
            long publicBudget = backed ? TransactionBudget.Available(null) : 0;
            // Use the canonical reservation calculation: internal transfers never reserve silver.
            foreach (var entry in procurement)
            {
                DemandRow row = entry.Key;
                Pawn owner = entry.Value;
                long balance = publicBudget;
                if (owner != null && !budgets.TryGetValue(owner, out balance))
                    balance = backed ? TransactionBudget.Available(owner) : 0;
                long unit = (long)Math.Max(1d, Math.Min(1e9, Math.Ceiling(row.def.BaseMarketValue * market.IndexOf(row.def))));
                row.procurementSolvent = Mathf.Min(row.procurement, balance / unit);
                balance -= (long)row.procurementSolvent * unit;
                if (owner == null) publicBudget = balance; else budgets[owner] = balance;
            }
        }

        private static bool Reachable(Pawn pawn, Offer o) => o.left > 0 &&
            (o.shop != null && o.shop.Owner != pawn ? ShopUtility.CanVisitOffer(pawn, o.shop, o.thing, 1) :
                !o.thing.IsForbidden(pawn) && pawn.CanReserve(o.thing) && pawn.CanReach(o.thing, PathEndMode.Touch, Danger.Some));
        private static bool Free(Pawn pawn, Offer o) => (o.shop == null || o.shop.Owner == pawn) &&
            AssetOwnership.CanUse(o.thing, pawn) && !ShopUtility.BlockOrdinaryUse(o.thing, pawn);
        private static void SamplePawn(GameComponent_Market market, Map map, DemandDay day, Pawn pawn, List<Offer> offers, List<ShopStore> shops, List<ThingDef> bootstrap,
            List<IGrouping<(string scope, ThingDef def), DemandRow>> history, bool backed, Func<ShopStore, ThingDef, bool> canProcureFood, bool basicsFirst)
        {
            int budget = backed ? (int)TransactionBudget.Available(pawn) : 0;
            var food = pawn.needs?.food;
            if (food != null && food.CurLevelPercentage <= 0.65f &&
                !ShopConsumer.HasEnoughCarriedFood(pawn))
            {
                var candidates = offers.Where(o => o.thing.def.IsNutritionGivingIngestible &&
                    ShopConsumer.FoodOfferValue(pawn, o.thing, Free(pawn, o) ? null : o.shop) > 0f).ToList();
                int foodBudget = backed && food.CurLevelPercentage <= .30f ?
                    (int)TransactionBudget.Available(pawn, emergencyFood: true) : budget;
                int before = foodBudget;
                AllocateFood(market, map, day, pawn, candidates, shops, bootstrap, history, ref foodBudget, canProcureFood, basicsFirst);
                // Emergency commitments are releasable only for food; never spend them on clothing/drugs.
                budget = Math.Max(0, budget - (before - foodBudget));
            }
            if (pawn.apparel != null && pawn.story?.traits != null && !pawn.story.traits.HasTrait(TraitDefOf.Nudist) &&
                !pawn.inventory.innerContainer.Any(t => ShopConsumer.WantsApparel(pawn, t)))
            {
                var candidates = offers.Where(o => ShopConsumer.WantsApparel(pawn, o.thing))
                    .OrderByDescending(o => ConsumerPreferences.Score(pawn, o.thing, Free(pawn, o) ? 0 : o.price, budget, Free(pawn,o) ? null : o.shop)).ThenBy(o => o.price).ToList();
                var climate = ConsumerPreferences.Climate(pawn);
                if (candidates.Count > 0 || climate.cold > 0 || climate.heat > 0 || pawn.apparel.WornApparel.Any(a => a.MaxHitPoints > 0 && a.HitPoints * 2 <= a.MaxHitPoints))
                    AllocateNeed(market, map, day, pawn, candidates, shops, bootstrap, "Apparel", history, ref budget);
            }
            var drugs = offers.Where(o => ConsumerPreferences.WantsDrug(pawn, o.thing))
                .OrderByDescending(o => ConsumerPreferences.Score(pawn, o.thing, Free(pawn, o) ? 0 : o.price, budget, Free(pawn,o) ? null : o.shop)).ToList();
            if (drugs.Count > 0 && ConsumerPreferences.DrugOpportunity(pawn)) AllocateNeed(market, map, day, pawn, drugs, shops, bootstrap, "Drug", history, ref budget);
        }
        private sealed class FoodEstimate
        {
            public ThingDef def;
            public ShopStore shop;
            public float nutrition, score;
            public int price, units, affordable;
        }

        // Allocate real nutrition once, across compatible alternatives and shared physical inventory.
        // Product rows remain units. The category figures are a separate measurement, not an added row.
        private static void AllocateFood(GameComponent_Market market, Map map, DemandDay day, Pawn pawn,
            List<Offer> candidates, List<ShopStore> shops, List<ThingDef> bootstrap,
            List<IGrouping<(string scope, ThingDef def), DemandRow>> history, ref int budget, Func<ShopStore, ThingDef, bool> canProcureFood, bool basicsFirst)
        {
            float remaining = Mathf.Max(0f, ShopConsumer.MissingNutrition(pawn) - ShopConsumer.CarriedNutrition(pawn));
            day.foodNutritionNeeded += remaining;
            while (remaining > .0001f)
            {
                Offer best = null; int count = 0; bool bestFree = false; float highest = 0f;
                foreach (Offer o in candidates)
                {
                    if (o.left <= 0) continue;
                    bool free = Free(pawn, o);
                    if (!Reachable(pawn, o) || !free && (o.shop == null || o.shop.Owner == pawn || o.price <= 0 || o.price > budget)) continue;
                    int units = Math.Min(o.left, ShopConsumer.FoodUnitsNeeded(pawn, o.thing, remaining));
                    if (!free)
                    {
                        units = Math.Min(units, budget / o.price);
                        if (units <= 0 || GameComponent_Bank.Instance?.CanReceiveSale(o.shop.Owner, o.price * units) != true) continue;
                    }
                    if (units <= 0) continue;
                    float score = ConsumerPreferences.Score(pawn, o.thing, free ? 0 : o.price, budget, free ? null : o.shop, units, remaining);
                    if (free) score *= 1.05f;
                    if (score <= highest) continue;
                    highest = score; best = o; count = units; bestFree = free;
                }
                if (best == null) break;
                float nutrition = Mathf.Max(0f, best.thing.GetStatValue(StatDefOf.Nutrition));
                if (nutrition <= 0f) break;
                float covered = Mathf.Min(remaining, nutrition * count);
                var row = day.Row("", best.thing.def); row.needed += count;
                day.foodNutritionCovered += covered;
                if (!bestFree)
                {
                    row.solvent += count;
                    day.Row("S:" + best.shop.Key, best.thing.def).solvent += count;
                    day.foodNutritionPaid += covered;
                    budget -= count * best.price;
                }
                remaining -= covered;
                best.left -= count;
            }
            if (remaining <= .0001f) return;

            // Missing stock: rank observed items, historical sales and locally craftable ThingDefs.
            // No imaginary Thing, quality, ingredients or transaction. Spend only a hypothetical budget.
            var estimates = new List<FoodEstimate>();
            int funds = budget;
            void Add(ThingDef def, ShopStore shop, float nutrition, int price, Thing actual = null)
            {
                if (shop == null || shop.Owner == pawn || !ShopConsumer.RoutineFood(pawn, def) || nutrition <= 0f || price <= 0 ||
                    float.IsNaN(nutrition) || float.IsInfinity(nutrition)) return;
                int units = Mathf.Clamp(Mathf.CeilToInt(remaining / nutrition), 1, Mathf.Max(1, def.stackLimit));
                int affordable = Math.Min(units, funds / price);
                if (affordable > 0 && GameComponent_Bank.Instance?.CanReceiveSale(shop.Owner, affordable * price) != true)
                    affordable = 0;
                int rated = affordable > 0 ? affordable : units;
                float score = actual == null
                    ? Mathf.Clamp01(rated * nutrition / remaining) * shop.Attractiveness(pawn) * ShopConsumer.FoodPreference(pawn, def) /
                        (1f + (float)((long)price * rated) / Math.Max(1, funds) * 2f)
                    : ConsumerPreferences.Score(pawn, actual, price, funds, shop, rated, remaining);
                if (score > 0f) estimates.Add(new FoodEstimate { def = def, shop = shop, nutrition = nutrition,
                    price = price, units = units, affordable = affordable, score = score });
            }
            foreach (var o in candidates.Where(o => o.shop != null && o.shop.Owner != pawn &&
                ShopUtility.CanVisitOffer(pawn, o.shop, o.thing, 1)))
                Add(o.thing.def, o.shop, o.thing.GetStatValue(StatDefOf.Nutrition), o.price, o.thing);

            var historical = history;
            var seen = new HashSet<(string, ThingDef)>();
            foreach (var group in historical)
            {
                var def = group.Key.def;
                var shop = shops.Find(s => "S:" + s.Key == group.Key.scope && s.Owner != pawn);
                if (shop == null || shop.parent.GetStoreSettings()?.filter?.Allows(def) != true ||
                    !def.IsNutritionGivingIngestible || def.IsDrug || !CanEatDef(pawn, def)) continue;
                int price = shop.FixedPrice(def);
                if (price <= 0) price = shop.FixedShopPrice;
                if (price <= 0 && AutoProduction.Enabled(shop)) price = AutoProduction.Price(def.BaseMarketValue * Mathf.Clamp(market.IndexOf(def) * shop.AutoMultiplier(def), .5f, 2.5f));
                if (price <= 0) price = AutoProduction.Price((float)(group.Sum(r => r.retailSilver) / (double)Math.Max(1L, group.Sum(r => (long)r.retail))));
                seen.Add((shop.Key, def));
                Add(def, shop, ConsumerPreferences.Base(def, "Nutrition"), price);
            }
            foreach (var def in bootstrap.Where(d => d.IsNutritionGivingIngestible && !d.IsDrug && CanEatDef(pawn, d)))
                foreach (var shop in shops.Where(s => AutoProduction.Enabled(s) && s.Owner != pawn &&
                    s.parent.GetStoreSettings()?.filter?.Allows(def) == true && !seen.Contains((s.Key, def))))
                    Add(def, shop, ConsumerPreferences.Base(def, "Nutrition"),
                        AutoProduction.Price(def.BaseMarketValue * Mathf.Clamp(market.IndexOf(def) * shop.AutoMultiplier(def), .5f, 2.5f)));
            var ranked = estimates.OrderByDescending(e => e.affordable > 0).ThenBy(e => FoodPriority.Rank(e.def, basicsFirst)).ThenByDescending(e => e.score)
                .ThenBy(e => e.price).ThenBy(e => e.def.defName).ThenBy(e => day.Row("S:" + e.shop.Key, e.def).solventUnmet).ThenBy(e => e.shop.Key);
            // Substitute only the unmet food forecast, exactly once. If no affordable feasible
            // alternative exists, preserve the original unmet desire; the scheduler will not buy it.
            var estimate = FoodSelection.PreferFeasible(ranked, e => e.affordable > 0, e => canProcureFood(e.shop, e.def));
            if (estimate == null)
            {
                // Legacy fallback row records one unassigned food need; do not treat as nutrition units.
                var row = day.Row("", null, "Food"); row.needed++; row.unmet++;
                return;
            }
            var missing = day.Row("", estimate.def);
            missing.needed += estimate.units; missing.unmet += estimate.units;
            if (estimate.affordable > 0)
            {
                missing.solvent += estimate.affordable;
                missing.solventUnmet += estimate.affordable;
                var shopRow = day.Row("S:" + estimate.shop.Key, estimate.def);
                shopRow.solvent += estimate.affordable; shopRow.solventUnmet += estimate.affordable;
                shopRow.unmet += estimate.affordable;
                day.foodNutritionSolventUnmet += Mathf.Min(remaining, estimate.nutrition * estimate.affordable);
                budget -= estimate.price * estimate.affordable;
            }
        }

        private static void AllocateNeed(GameComponent_Market market, Map map, DemandDay day, Pawn pawn, List<Offer> candidates, List<ShopStore> shops, List<ThingDef> bootstrap, string category,
            List<IGrouping<(string scope, ThingDef def), DemandRow>> history, ref int budget)
        {
            // One opportunity per pawn/category/hour; same physical unit and silver cannot satisfy two needs.
            Offer free = candidates.FirstOrDefault(o => Free(pawn, o) && Reachable(pawn, o));
            int availableBudget = budget;
            Offer paid = candidates.FirstOrDefault(o => o.shop != null && o.shop.Owner != pawn && o.price <= availableBudget &&
                Reachable(pawn, o) && GameComponent_Bank.Instance?.CanReceiveSale(o.shop.Owner, o.price) == true);
            if (free != null)
            {
                int units = 1;
                int available = Math.Min(units, free.left);
                var row = day.Row("", free.thing.def); row.needed += units; row.unmet += units - available;
                row.Prefer(pawn, free.thing);
                free.left -= available; return;
            }
            if (paid != null)
            {
                DemandRow r = day.Row("", paid.thing.def);
                int units = 1;
                int available = Math.Min(units, Math.Min(paid.left, budget / paid.price));
                r.needed += units; r.solvent += available; r.unmet += units - available; r.Prefer(pawn, paid.thing);
                var shopRow = day.Row("S:" + paid.shop.Key, paid.thing.def); shopRow.solvent += available; shopRow.Prefer(pawn, paid.thing);
                paid.left -= available; budget -= available * paid.price;
                return;
            }
            // Observe unmet needs even with zero balance or zero stock, without inventing a product.
            Offer wanted = candidates.FirstOrDefault(o => o.shop != null && o.shop.Owner != pawn);
            if (wanted == null && category != "Drug")
            {
                // Out-of-stock signal only for previously sold products with a compatible current filter.
                // No material, quality or food opinion is fabricated for a nonexistent Thing.
                int funds = budget;
                var historical = history.OrderByDescending(g => category == "Apparel" ? ConsumerPreferences.ApparelDefFit(pawn, g.Key.def) : 0f)
                    .ThenByDescending(g => g.Sum(r => (long)r.retail)).ThenBy(g => g.Key.def.defName);
                foreach (var group in historical)
                {
                    ThingDef def = group.Key.def;
                    ShopStore shop = shops.Find(s => "S:" + s.Key == group.Key.scope && s.Owner != pawn);
                    if (shop == null || shop.parent.GetStoreSettings()?.filter?.Allows(def) != true) continue;
                    bool suitable = ShopConsumer.WantsApparelDef(pawn, def);
                    if (!suitable) continue;
                    float average = (float)(group.Sum(r => r.retailSilver) / (double)Math.Max(1L, group.Sum(r => (long)r.retail)));
                    int unit = shop.FixedPrice(def);
                    if (unit <= 0) unit = shop.FixedShopPrice;
                    if (unit <= 0) unit = Mathf.Max(1, Mathf.CeilToInt(average));
                    DemandRow estimate = day.Row("", def);
                    estimate.needed++; estimate.unmet++; estimate.Prefer(pawn, null);
                    if (unit <= funds && GameComponent_Bank.Instance?.CanReceiveSale(shop.Owner, unit) == true)
                    {
                        estimate.solvent++; estimate.solventUnmet++;
                        var shopRow = day.Row("S:" + shop.Key, def); shopRow.solvent++; shopRow.solventUnmet++; shopRow.unmet++; shopRow.Prefer(pawn, null);
                        budget -= unit;
                    }
                    return;
                }
                // No prior sales: estimate a single locally craftable def, only if a private shop
                // accepts it and a real pawn can plausibly afford it. No imaginary item or transaction.
                foreach (ThingDef def in bootstrap.OrderByDescending(d => category == "Apparel" ? ConsumerPreferences.ApparelDefFit(pawn, d) : 0f))
                {
                    bool suitable = ShopConsumer.WantsApparelDef(pawn, def);
                    if (!suitable) continue;
                    foreach (ShopStore shop in shops.Where(s => AutoProduction.Enabled(s) && s.Owner != pawn &&
                        s.parent.GetStoreSettings()?.filter.Allows(def) == true))
                    {
                        int price = Mathf.Max(1, Mathf.CeilToInt(def.BaseMarketValue * Mathf.Clamp(market.IndexOf(def) * shop.AutoMultiplier(def), .5f, 2.5f)));
                        if (price > budget || GameComponent_Bank.Instance?.CanReceiveSale(shop.Owner, price) != true) continue;
                        DemandRow estimated = day.Row("", def);
                        estimated.needed++; estimated.unmet++; estimated.solvent++; estimated.solventUnmet++; estimated.Prefer(pawn, null);
                        var shopRow = day.Row("S:" + shop.Key, def); shopRow.solvent++; shopRow.solventUnmet++; shopRow.unmet++; shopRow.Prefer(pawn, null);
                        budget -= price;
                        return;
                    }
                }
            }
            DemandRow missing = wanted == null ? day.Row("", null, category) : day.Row("", wanted.thing.def);
            missing.needed++; missing.unmet++; missing.Prefer(pawn, wanted?.thing);
            // An exhausted (already allocated) real offer informs replenishment if affordable.
            if (wanted != null && wanted.left == 0 && wanted.price <= budget &&
                GameComponent_Bank.Instance?.CanReceiveSale(wanted.shop.Owner, wanted.price) == true)
            {
                missing.solvent++; missing.solventUnmet++;
                var shopRow = day.Row("S:" + wanted.shop.Key, wanted.thing.def); shopRow.solvent++; shopRow.solventUnmet++; shopRow.unmet++; shopRow.Prefer(pawn, wanted.thing);
                budget -= wanted.price;
            }
        }

        private static readonly MethodInfo WillEatDef = typeof(FoodUtility).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "WillEat" && m.ReturnType == typeof(bool) && m.GetParameters().Length >= 2 &&
                m.GetParameters()[0].ParameterType == typeof(Pawn) && m.GetParameters()[1].ParameterType == typeof(ThingDef) &&
                m.GetParameters().Skip(2).All(p => p.IsOptional));
        private static bool CanEatDef(Pawn pawn, ThingDef def)
        {
            if (WillEatDef == null || !ShopConsumer.RoutineFood(pawn, def)) return false;
            try
            {
                object[] args = WillEatDef.GetParameters().Select((p, i) => i == 0 ? (object)pawn : i == 1 ? def : p.DefaultValue).ToArray();
                return (bool)WillEatDef.Invoke(null, args);
            }
            catch (Exception) { return false; }
        }
        private static readonly MethodInfo FrameNeeds = AccessTools.Method(typeof(Frame), "MaterialsNeeded", Type.EmptyTypes);
        private static bool frameWarning;
        private static void SampleConstruction(DemandDay day, Map map, Dictionary<Thing, int> pool)
        {
            if (FrameNeeds == null)
            {
                if (!frameWarning) { frameWarning = true; Log.Warning("[PrivateProperty] v22 planned construction adapter unavailable."); }
                return;
            }
            foreach (Frame frame in map.listerThings.AllThings.OfType<Frame>()
                .Where(f => f.Faction == Faction.OfPlayer && AssetOwnership.OwnerOf(f) == null))
            {
                System.Collections.IEnumerable materials;
                try { materials = FrameNeeds.Invoke(frame, null) as System.Collections.IEnumerable; }
                catch (Exception) { continue; }
                if (materials == null) continue;
                foreach (ThingDefCountClass mat in materials.OfType<ThingDefCountClass>())
                {
                    if (mat.thingDef == null || mat.count <= 0) continue;
                    DemandRow row = day.Row("", mat.thingDef);
                    row.needed += mat.count;
                    int missing = mat.count;
                    foreach (Thing t in pool.Keys.Where(t => t.def == mat.thingDef).ToList())
                    {
                        int n = Math.Min(missing, pool[t]);
                        pool[t] -= n; missing -= n;
                        if (missing == 0) break;
                    }
                    row.unmet += missing;
                }
            }
        }
        private static int IngredientUnits(IngredientCount ing, ThingDef def, RecipeDef recipe, Bill bill)
        {
            int exact = AutoProduction.Units(ing, def, recipe, bill);
            return exact >= 0 ? exact : Mathf.Max(0, Mathf.CeilToInt(ing.GetBaseCount()));
        }
        private static void SampleWorkshop(DemandDay day, PropertyArea area, List<Thing> items, Dictionary<Thing, int> availableUnits)
        {
            var remaining = items.Where(t => AssetOwnership.OwnerOf(t) == area.Owner &&
                PrivateZoneUtility.GetAt(t.Position, area.map) == area &&
                StorageRoles.RoleOf(t.Position.GetSlotGroup(area.map)?.parent) == StorageRole.None)
                .ToDictionary(t => t, t => availableUnits.TryGetValue(t, out int left) ? left : t.stackCount);
            SampleBills(day, "W:" + area.id, OrderUtility.BenchesIn(area), remaining);
        }
        // A temporary view of the same shortage calculation used by the market UI.
        // Only the precisely identified signed bills are included. Never commit a
        // new observation or mutate MarketDemand history from the fast scheduler.
        internal static List<DemandRow> ContractInputShortages(ProductionOrder order, Dictionary<Thing, int> pool)
        {
            var area = order.Supplier();
            if (area?.map == null) return new List<DemandRow>();
            var bills = ProductionWorkforce.ContractBills(order).ToList();
            var allowed = new HashSet<Bill>(bills.Select(b => (Bill)b.bill));
            // An ingredient already being carried for this exact bill is not a new
            // shortage. Count it once, never a worker's personal inventory.
            foreach (var pawn in area.map.mapPawns.FreeColonistsSpawned)
            {
                if (pawn.CurJob?.def?.defName != "DoBill" || !allowed.Contains(pawn.CurJob.bill)) continue;
                Thing carried = pawn.carryTracker?.CarriedThing;
                if (carried != null && !carried.Destroyed && AssetOwnership.OwnerOf(carried) == area.Owner &&
                    !pool.ContainsKey(carried)) pool[carried] = carried.stackCount;
            }
            string scope = "W:" + area.id;
            var scratch = new DemandDay();
            SampleBills(scratch, scope, bills.Select(b => b.bench).Distinct(), pool, allowed);
            return scratch.rows.Where(r => r.scope == scope && r.def != null && r.procurement > 0).ToList();
        }

        private static void SampleBills(DemandDay day, string scope, IEnumerable<Building_WorkTable> benches, Dictionary<Thing, int> remaining,
            ISet<Bill> only = null)
        {
            foreach (Building_WorkTable bench in benches.OrderBy(b => b.thingIDNumber))
                foreach (Bill_Production bill in bench.BillStack.Bills.OfType<Bill_Production>())
                {
                    if (only != null && !only.Contains(bill)) continue;
                    RecipeDef recipe = bill.recipe;
                    if (recipe == null || !recipe.AvailableNow || bill.suspended || !bill.ShouldDoNow() || recipe.ingredients == null) continue;
                    // One next cycle per active bill; count mode forecasts at most 10.
                    int cycles = bill.repeatMode == BillRepeatModeDefOf.RepeatCount ? Math.Min(10, Math.Max(0, bill.repeatCount)) : 1;
                    if (cycles <= 0) continue;
                    foreach (IngredientCount ing in recipe.ingredients)
                    {
                        var defs = ing.filter.AllowedThingDefs.Where(def => def != null &&
                            (recipe.fixedIngredientFilter == null || recipe.fixedIngredientFilter.Allows(def)) &&
                            (ing.IsFixedIngredient || bill.ingredientFilter == null || bill.ingredientFilter.Allows(def)))
                            .OrderBy(def => def.BaseMarketValue).ThenBy(def => def.defName).ToList();
                        if (defs.Count == 0) continue;
                        // Select one viable alternative, not the sum of all substitutes.
                        ThingDef chosen = defs.FirstOrDefault(def => remaining.Where(x => x.Key.def == def && ing.filter.Allows(x.Key) &&
                            (ing.IsFixedIngredient || bill.ingredientFilter == null || bill.ingredientFilter.Allows(x.Key)))
                            .Sum(x => (long)x.Value) >= (long)IngredientUnits(ing, def, recipe, bill) * cycles)
                            ?? defs[0];
                        long need = (long)IngredientUnits(ing, chosen, recipe, bill) * cycles;
                        day.Row("", chosen).needed += need;
                        foreach (Thing t in remaining.Keys.Where(t => t.def == chosen && ing.filter.Allows(t) &&
                            (ing.IsFixedIngredient || bill.ingredientFilter == null || bill.ingredientFilter.Allows(t))).ToList())
                        {
                            int use = (int)Math.Min(need, remaining[t]);
                            remaining[t] -= use; need -= use;
                            if (need == 0) break;
                        }
                        day.Row("", chosen).unmet += need;
                        if (scope != "") day.Row(scope, chosen).procurement += need;
                    }
                }
        }
    }
}
