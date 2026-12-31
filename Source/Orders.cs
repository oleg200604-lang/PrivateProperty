using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    public enum OrderStatus { Open, Accepted, Delivered, Cancelled }

    /// <summary>
    /// Замовлення на товар. Покупець: власник магазину (склад-призначення — склад його магазину) або колонія
    /// (від імені гравця). Підприємство (власність «Майстерня») бере замовлення, налаштовує верстати й складає
    /// готове на склад із роллю «Експорт»; представник покупця сам забирає звідти й несе на свій склад.
    /// </summary>
    public class ProductionOrder : IExposable
    {
        public int id;
        public ThingDef def;
        public int quantity;
        public int delivered;           // paid/collected quantity (existing save and budget field)
        public int arrived = -1;        // physically confirmed at destination; -1 migrates legacy saves
        public Thing shipment;         // exact paid stack, one outstanding shipment per local order
        public int shipmentCount;
        public string deliveryReason;
        public int deliveryAttemptTick;
        public string deliveryCarrier;
        public int Arrived => DeliveryAccounting.LegacyArrived(arrived, delivered);
        public bool InTransit => shipmentCount > 0;
        public void Trace(string reason, Pawn carrier = null)
        {
            deliveryReason = reason;
            deliveryAttemptTick = Find.TickManager.TicksGame;
            deliveryCarrier = carrier?.LabelShort.ToString();
        }
        public int ready;               // скільки готового лежить на експорті для цього замовлення (рахується)
        public Pawn buyerPawn;          // власник магазину; null = колонія
        public string destKey;          // ключ складу-призначення (див. StorageRoles.KeyOf); null = найкращий склад колонії
        public int offerPerUnit;        // поточна пропозиція покупця
        public int maxPerUnit;          // межа, до якої покупець готовий піднімати ціну
        public int agreedPerUnit;       // узгоджена ціна (після прийняття підприємством)
        public OrderStatus status;
        public int supplierMapId = -1;
        public int supplierAreaId = -1;
        public int createdTick;
        // v23: same order record for retail replenishment and workshop input.
        public bool automatic, stockOnly;
        public bool internalTransfer, rawProduction;
        public List<int> rawTargets = new List<int>();
        public List<RawDesignation> rawMarks = new List<RawDesignation>();
        public List<IntVec3> rawGrowCells = new List<IntVec3>();
        public int buyerMapId = -1, buyerAreaId = -1, parentOrderId = -1, lastProgressTick;
        public int rearmCount, lastRearmTick = -1;
        public int lastInputAttemptTick = -1;
        public bool cancelledByPlayer;
        public long producedOutputUnits;
        public int lastOutputTick = -1;
        public string sourceStoreKey;
        public bool quotedVariant;
        public ThingDef quotedStuff;
        public int quotedQuality = -1, quotedCondition;
        public Pawn supplierPawn;
        public string planningReason; // last automatic planning blocker (transient; recomputed hourly)
        public string planningDetail; // localized recipe/ingredient explanation of the last failed plan
        public int payBlockedUntil;     // не вистачило грошей: до цього тіку забирати не пробуємо
        public List<string> billIds = new List<string>();
        public List<int> benchIds = new List<int>();

        public int Remaining => DeliveryAccounting.Unpaid(quantity, delivered);

        public PropertyArea Supplier()
        {
            if (supplierMapId < 0) return null;
            Map map = Find.Maps.Find(m => m.uniqueID == supplierMapId);
            return map == null ? null : MapComponent_Properties.Of(map)?.properties.Find(a => a.id == supplierAreaId);
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref id, "id");
            Scribe_Defs.Look(ref def, "def");
            Scribe_Values.Look(ref quantity, "quantity");
            Scribe_Values.Look(ref delivered, "delivered");
            Scribe_Values.Look(ref arrived, "arrivedV38", -1);
            Scribe_References.Look(ref shipment, "shipmentV38");
            Scribe_Values.Look(ref shipmentCount, "shipmentCountV38");
            Scribe_Values.Look(ref deliveryReason, "deliveryReasonV38");
            Scribe_Values.Look(ref deliveryAttemptTick, "deliveryAttemptTickV38");
            Scribe_Values.Look(ref deliveryCarrier, "deliveryCarrierV38");
            Scribe_Values.Look(ref ready, "ready");
            Scribe_References.Look(ref buyerPawn, "buyerPawn");
            Scribe_Values.Look(ref destKey, "destKey");
            Scribe_Values.Look(ref offerPerUnit, "offerPerUnit");
            Scribe_Values.Look(ref maxPerUnit, "maxPerUnit");
            Scribe_Values.Look(ref agreedPerUnit, "agreedPerUnit");
            Scribe_Values.Look(ref status, "status");
            Scribe_Values.Look(ref supplierMapId, "supplierMapId", -1);
            Scribe_Values.Look(ref supplierAreaId, "supplierAreaId", -1);
            Scribe_Values.Look(ref createdTick, "createdTick");
            Scribe_Values.Look(ref automatic, "automatic");
            Scribe_Values.Look(ref stockOnly, "stockOnly");
            Scribe_Values.Look(ref internalTransfer, "internalTransfer");
            Scribe_Values.Look(ref rawProduction, "rawProduction");
            Scribe_Collections.Look(ref rawTargets, "rawTargets", LookMode.Value);
            Scribe_Collections.Look(ref rawMarks, "rawMarks", LookMode.Deep);
            Scribe_Collections.Look(ref rawGrowCells, "rawGrowCells", LookMode.Value);
            Scribe_Values.Look(ref buyerMapId, "buyerMapId", -1);
            Scribe_Values.Look(ref buyerAreaId, "buyerAreaId", -1);
            Scribe_Values.Look(ref parentOrderId, "parentOrderId", -1);
            Scribe_Values.Look(ref lastProgressTick, "lastProgressTick");
            Scribe_Values.Look(ref rearmCount, "rearmCountV43", 0);
            Scribe_Values.Look(ref lastRearmTick, "lastRearmTickV43", -1);
            Scribe_Values.Look(ref lastInputAttemptTick, "lastInputAttemptTickV46", -1);
            // Old saves cannot distinguish why an order was cancelled: retain their slow backoff.
            Scribe_Values.Look(ref cancelledByPlayer, "cancelledByPlayerV46", true);
            Scribe_Values.Look(ref producedOutputUnits, "producedOutputUnitsV44", 0L);
            Scribe_Values.Look(ref lastOutputTick, "lastOutputTickV44", -1);
            Scribe_Values.Look(ref sourceStoreKey, "sourceStoreKey");
            Scribe_Values.Look(ref quotedVariant, "quotedVariantV30");
            Scribe_Defs.Look(ref quotedStuff, "quotedStuffV30");
            Scribe_Values.Look(ref quotedQuality, "quotedQualityV30", -1);
            Scribe_Values.Look(ref quotedCondition, "quotedConditionV30");
            Scribe_References.Look(ref supplierPawn, "supplierPawn");
            Scribe_Values.Look(ref payBlockedUntil, "payBlockedUntil");
            Scribe_Collections.Look(ref billIds, "billIds", LookMode.Value);
            Scribe_Collections.Look(ref benchIds, "benchIds", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (arrived < 0) arrived = delivered; // earlier releases recorded collection, not arrival
                if (billIds == null) billIds = new List<string>();
                if (benchIds == null) benchIds = new List<int>();
                if (rawTargets == null) rawTargets = new List<int>();
                if (rawMarks == null) rawMarks = new List<RawDesignation>();
                rawMarks.RemoveAll(m => m == null || m.def == null);
                if (rawGrowCells == null) rawGrowCells = new List<IntVec3>();
            }
        }
    }

    /// <summary>База даних усіх замовлень + розклад обробки.</summary>
    public class GameComponent_Orders : GameComponent
    {
        private List<ProductionOrder> orders = new List<ProductionOrder>();
        private int nextId = 1;
        internal readonly Dictionary<int, AutoProduction.InputScanStatus> InputScans = new Dictionary<int, AutoProduction.InputScanStatus>();
        public bool HasReady;   // є готове до забору (швидка перевірка для робочого завдання)

        public GameComponent_Orders(Game game) { }

        public static GameComponent_Orders Instance => Current.Game?.GetComponent<GameComponent_Orders>();

        public List<ProductionOrder> Orders => orders;

        public ProductionOrder Create(ThingDef def, int quantity, Pawn buyerPawn, string destKey)
        {
            GameComponent_Market market = GameComponent_Market.Instance;
            float index = market != null ? market.IndexOf(def) : 1f;
            var o = new ProductionOrder
            {
                id = nextId++,
                def = def,
                quantity = quantity,
                buyerPawn = buyerPawn,
                destKey = destKey,
                offerPerUnit = Mathf.Max(1, Mathf.RoundToInt(def.BaseMarketValue * index * 0.9f)),
                maxPerUnit = Mathf.Max(1, Mathf.RoundToInt(def.BaseMarketValue * index * 1.8f)),
                status = OrderStatus.Open,
                createdTick = Find.TickManager.TicksGame
            };
            orders.Add(o);
            return o;
        }

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now % 250 != 0) return;
            bool hourly = now % GenDate.TicksPerHour == 0;
            bool daily = now % GenDate.TicksPerDay == 0;

            if (hourly) { RawSupply.Tick(this); AutoProduction.Tick(this, now); }
            foreach (ProductionOrder o in orders.Where(x => x.status == OrderStatus.Open).ToList())
            {
                if (!OrderUtility.BuyerStoreValid(o))
                { OrderUtility.Cancel(o); continue; }
                if (hourly && !AutoProduction.FastWorkshopOrder(o))
                {
                    if (o.automatic)
                    {
                        try { AutoProduction.TryAccept(o); }
                        catch (Exception e) { OrderUtility.Cancel(o); Log.Warning("[PrivateProperty] v23 order planning failed: " + e.GetBaseException().Message); }
                    }
                    else OrderUtility.TryAccept(o);
                }
                if (daily && !o.internalTransfer && o.status == OrderStatus.Open && o.offerPerUnit < o.maxPerUnit)
                    o.offerPerUnit = Mathf.Min(o.maxPerUnit, Mathf.Max(o.offerPerUnit + 1, Mathf.RoundToInt(o.offerPerUnit * 1.05f)));
            }
            // The retail order accepted above may have installed a new bill this
            // very tick. Check its ingredient deficit before waiting for a new market sample.
            if (WorkshopInputTiming.ScanDue(now))
            {
                try { AutoProduction.RefreshUrgentRawInputs(this, now); }
                catch (Exception e) { Log.Warning("[PrivateProperty] v48 raw resourcing failed: " + e.GetBaseException().Message); }
                try { AutoProduction.RefreshWorkshopInputs(this, now); }
                catch (Exception e) { Log.Warning("[PrivateProperty] v46 input scheduler failed: " + e.GetBaseException().Message); }
                foreach (ProductionOrder o in orders.Where(o => o.status == OrderStatus.Open &&
                    AutoProduction.FastWorkshopOrder(o) && WorkshopInputTiming.AttemptDue(now, o.lastInputAttemptTick)).ToList())
                {
                    if (!AutoProduction.BuyerEnabled(o) || (o.parentOrderId >= 0 &&
                        !AutoProduction.Active(orders.Find(p => p.id == o.parentOrderId))))
                    { OrderUtility.Cancel(o); continue; }
                    o.lastInputAttemptTick = now;
                    try { AutoProduction.TryAccept(o); }
                    catch (Exception e) { OrderUtility.Cancel(o); Log.Warning("[PrivateProperty] v46 input order planning failed: " + e.GetBaseException().Message); }
                }
            }
            OrderUtility.Reallocate(this);
        }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref nextId, "nextId", 1);
            Scribe_Collections.Look(ref orders, "orders", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (orders == null) orders = new List<ProductionOrder>();
                orders.RemoveAll(o => o == null || o.def == null);
            }
        }
    }

    public static class OrderUtility
    {
        public const float AcceptMargin = 1.05f;        // підприємство бере замовлення, якщо ціна ≥ собівартість × 1.05
        public const float IngredientRadius = 12f;      // радіус пошуку сировини для верстатів (сировина лише своя, з власності)
        public const int WorkGiverPassTicks = GenDate.TicksPerHour * 6;

        // ---------- Що можна замовити ----------
        public static List<ThingDef> CraftableDefs()
        {
            var set = new HashSet<ThingDef>();
            foreach (RecipeDef r in DefDatabase<RecipeDef>.AllDefsListForReading)
            {
                if (r.products == null || r.products.Count == 0 || r.recipeUsers == null || r.recipeUsers.Count == 0) continue;
                foreach (ThingDefCountClass p in r.products)
                    if (p.thingDef != null && p.thingDef.category == ThingCategory.Item && p.thingDef.BaseMarketValue > 0f)
                        set.Add(p.thingDef);
            }
            return set.OrderBy(d => d.label).ToList();
        }

        // ---------- Підприємства ----------
        public static IEnumerable<PropertyArea> Enterprises()
        {
            foreach (Map map in Find.Maps)
            {
                MapComponent_Properties comp = MapComponent_Properties.Of(map);
                if (comp == null) continue;
                foreach (PropertyArea a in comp.properties)
                    if (a.type == PrivateZoneType.Workshop && a.Owner != null && !a.Owner.Dead && a.map != null) yield return a;
            }
        }

        internal static List<Building_WorkTable> BenchesIn(PropertyArea area)
        {
            var result = new List<Building_WorkTable>();
            var seen = new HashSet<Thing>();
            foreach (IntVec3 c in area.cells)
            {
                if (!c.InBounds(area.map)) continue;
                foreach (Thing t in area.map.thingGrid.ThingsListAt(c))
                    if (t is Building_WorkTable b && AssetOwnership.OwnerOf(b) == area.Owner &&
                        seen.Add(b)) result.Add(b);
            }
            return result;
        }

        /// <summary>Рецепт і верстати власності, що можуть виготовити def (перший придатний рецепт).</summary>
        private static List<Building_WorkTable> FindBenches(PropertyArea area, ThingDef def, out RecipeDef recipe)
        {
            recipe = null;
            List<Building_WorkTable> all = BenchesIn(area);
            foreach (RecipeDef r in DefDatabase<RecipeDef>.AllDefsListForReading)
            {
                if (!r.AvailableNow || r.products == null || !r.products.Any(p => p.thingDef == def)) continue;
                List<Building_WorkTable> ok = all.Where(b => b.def.AllRecipes != null && b.def.AllRecipes.Contains(r)).ToList();
                if (ok.Count > 0) { recipe = r; return ok; }
            }
            return new List<Building_WorkTable>();
        }

        private static int ProductCount(RecipeDef recipe, ThingDef def)
        {
            return Mathf.Max(1, recipe.products.Where(p => p.thingDef == def).Sum(p => p.count));
        }

        /// <summary>Собівартість одиниці: найдешевша сировина + праця за ринковою ставкою.</summary>
        private static float UnitCost(RecipeDef recipe, ThingDef def, PropertyArea area)
        {
            float ingredients = 0f;
            foreach (IngredientCount ing in recipe.ingredients)
            {
                List<ThingDef> allowed = ing.filter.AllowedThingDefs.ToList();
                float v = allowed.Count > 0 ? allowed.Min(d => d.BaseMarketValue) : 0f;
                ingredients += v * ing.GetBaseCount();
            }
            float wage = EmploymentPolicy.EstimatedWage(area);
            float labour = recipe.workAmount / (float)GenDate.TicksPerHour * wage;
            return (ingredients + labour) / ProductCount(recipe, def);
        }

        /// <summary>Скільки виробів вийде зі сировини, що лежить у власності (варіант «лише своя сировина»).</summary>
        private static int MaxUnitsFromOwnStock(PropertyArea area, RecipeDef recipe)
        {
            if (recipe.ingredients == null || recipe.ingredients.Count == 0) return 999;
            var stock = new List<Thing>();
            foreach (IntVec3 c in area.cells)
            {
                if (!c.InBounds(area.map)) continue;
                foreach (Thing t in area.map.thingGrid.ThingsListAt(c))
                    if (t.def.category == ThingCategory.Item && AssetOwnership.OwnerOf(t) == area.Owner &&
                        !BankUtility.IsInVault(t)) stock.Add(t);
            }
            int units = int.MaxValue;
            foreach (IngredientCount ing in recipe.ingredients)
            {
                float need = Mathf.Max(0.0001f, ing.GetBaseCount());
                int have = stock.Where(t => ing.filter.Allows(t)).Sum(t => t.stackCount);
                units = Math.Min(units, Mathf.FloorToInt(have / need));
            }
            return units == int.MaxValue ? 0 : units;
        }

        internal static List<ISlotGroupParent> StoresIn(PropertyArea area, StorageRole role)
        {
            var result = new List<ISlotGroupParent>();
            if (area.map == null) return result;
            foreach (ISlotGroupParent p in StorageRoles.StoresWithRole(area.map, role))
            {
                SlotGroup g = p.GetSlotGroup();
                if (g != null && g.CellsList.Count > 0 && g.CellsList.All(c => PrivateZoneUtility.GetAt(c, area.map) == area)) result.Add(p);
            }
            return result;
        }

        /// <summary>Експортний склад підприємства; якщо нема, перший звичайний склад у власності стає експортним.</summary>
        private static ISlotGroupParent ExportStoreOf(PropertyArea area)
        {
            List<ISlotGroupParent> exports = StoresIn(area, StorageRole.Export);
            if (exports.Count > 0) return exports[0];

            foreach (ISlotGroupParent p in StoresIn(area, StorageRole.None))
                if (StorageRoles.TrySetRole(p, StorageRole.Export))
                {
                    Messages.Message("PP_ExportAuto".Translate(area.label), MessageTypeDefOf.NeutralEvent, false);
                    return p;
                }
            return null;
        }

        // ---------- Прийняття замовлення підприємством ----------
        public static bool TryAccept(ProductionOrder order)
        {
            foreach (PropertyArea sup in Enterprises())
            {
                if (sup.Owner == order.buyerPawn) continue;
                if (order.destKey != null && StorageRoles.MapOf(StorageRoles.FindByKey(order.destKey)) != sup.map) continue; // no cross-map hauling job
                RecipeDef recipe;
                List<Building_WorkTable> benches = FindBenches(sup, order.def, out recipe);
                if (benches.Count == 0) continue;
                if (MaxUnitsFromOwnStock(sup, recipe) < 1) continue;          // нема власної сировини
                if (order.offerPerUnit < UnitCost(recipe, order.def, sup) * AcceptMargin) continue; // ціна замала: покупець підніме

                ISlotGroupParent export = ExportStoreOf(sup);
                if (export == null) continue;

                // Експорт приймає лише замовлений товар.
                StorageSettings s = export.GetStoreSettings();
                if (s != null) s.filter.SetAllow(order.def, true);

                // Усі придатні верстати отримують завдання «зробити N разів» зі складуванням на експорт.
                int runs = Mathf.CeilToInt(order.quantity / (float)ProductCount(recipe, order.def));
                int perBench = Mathf.CeilToInt(runs / (float)benches.Count);
                int left = runs;
                foreach (Building_WorkTable bench in benches)
                {
                    int take = Math.Min(perBench, left);
                    if (take <= 0) break;
                    var bill = recipe.MakeNewBill() as Bill_Production;
                    if (bill == null) continue;
                    bill.repeatMode = BillRepeatModeDefOf.RepeatCount;
                    bill.repeatCount = take;
                    bill.SetStoreMode(BillStoreModeDefOf.SpecificStockpile, export.GetSlotGroup());
                    bill.ingredientSearchRadius = IngredientRadius;
                    bench.BillStack.AddBill(bill);
                    order.billIds.Add(bill.GetUniqueLoadID());
                    order.benchIds.Add(bench.thingIDNumber);
                    left -= take;
                }
                if (order.billIds.Count == 0) continue;

                order.status = OrderStatus.Accepted;
                order.agreedPerUnit = order.offerPerUnit;
                order.supplierMapId = sup.map.uniqueID;
                order.supplierAreaId = sup.id;
                Messages.Message("PP_OrderAccepted".Translate(sup.Owner.LabelShort, order.quantity, order.def.label, order.agreedPerUnit),
                    new LookTargets(sup.Owner), MessageTypeDefOf.PositiveEvent, false);
                return true;
            }
            return false;
        }

        private static void RemoveBills(ProductionOrder order)
        {
            PropertyArea sup = order.Supplier();
            if (sup != null)
            {
                List<Building_WorkTable> benches = sup.map.listerThings.AllThings.OfType<Building_WorkTable>().ToList();
                for (int i = 0; i < order.billIds.Count && i < order.benchIds.Count; i++)
                {
                    Building_WorkTable bench = benches.Find(b => b.thingIDNumber == order.benchIds[i]);
                    Bill bill = bench?.BillStack.Bills.Find(b => b.GetUniqueLoadID() == order.billIds[i]);
                    if (bill != null) bench.BillStack.Delete(bill);
                }
            }
            order.billIds.Clear();
            order.benchIds.Clear();
        }

        public static void CancelForArea(PropertyArea area)
        {
            var comp = GameComponent_Orders.Instance;
            if (comp == null || area?.map == null) return;
            foreach (ProductionOrder o in comp.Orders.ToList())
                if (o.Supplier() == area || BuyerShopArea(o) == area) Cancel(o);
        }

        public static void Cancel(ProductionOrder order, bool playerRequested = false)
        {
            if (order.status == OrderStatus.Delivered || order.status == OrderStatus.Cancelled) return;
            RemoveBills(order);
            RawSupply.ClearMarks(order);
            order.status = OrderStatus.Cancelled;
            order.cancelledByPlayer = playerRequested;
            if (order.InTransit)
            {
                order.Trace("PP_DeliveryCancelledPaid");
                order.shipment = null;
                order.shipmentCount = 0;
            }
            if (order.automatic) order.lastProgressTick = Find.TickManager.TicksGame;
            order.ready = 0;
            var comp = GameComponent_Orders.Instance;
            if (comp != null)
                foreach (ProductionOrder child in comp.Orders.Where(x => x.automatic && x.parentOrderId == order.id).ToList())
                    Cancel(child, playerRequested);
        }

        // ---------- Готове на експорті ----------
        internal static int ExportStock(PropertyArea sup, ThingDef def)
        {
            long n = ExportThings(sup, def).Sum(t => (long)t.stackCount);
            return (int)Math.Min(int.MaxValue, n);
        }

        // A single eligibility check is shared by quotes, allocation and diagnostics.
        // Never sell foreign, forbidden or filtered-out goods, even if they are visible.
        internal static bool ExportEligible(Thing t, PropertyArea area, ISet<ThingDef> cropDefs = null) =>
            ExportBlocker(t, area, cropDefs) == null;

        internal static string ExportBlocker(Thing t, PropertyArea area, ISet<ThingDef> cropDefs = null)
        {
            if (t == null || !t.Spawned || area?.map == null || t.Map != area.map ||
                area.type != PrivateZoneType.Workshop || !AssetOwnership.ValidOwner(area.Owner) ||
                t.def.category != ThingCategory.Item ||
                PrivateZoneUtility.GetAt(t.Position, t.Map) != area) return "PP_StockOtherPlot";
            if (AssetOwnership.OwnerOf(t) != area.Owner) return "PP_StockWrongOwner";
            if (t.IsForbidden(Faction.OfPlayer) || BankUtility.IsInVault(t)) return "PP_StockForbidden";
            var store = t.Position.GetSlotGroup(t.Map)?.parent;
            if (StorageRoles.RoleOf(store) == StorageRole.Export)
            {
                if (store.GetSlotGroup()?.CellsList.All(c => PrivateZoneUtility.GetAt(c, t.Map) == area) != true)
                    return "PP_StockExportBoundary";
                if (store.GetStoreSettings()?.AllowedToAccept(t) != true)
                {
                    var settings = store.GetStoreSettings();
                    if (settings == null) return "PP_StockExportNoSettings";
                    if (settings.filter?.Allows(t.def) != true) return "PP_StockExportDefFilter";
                    if (settings.filter?.Allows(t) != true) return "PP_StockExportFilter";
                    return "PP_StockExportSettingsReject";
                }
                return null;
            }
            return RawSupply.FarmStock(t, area, cropDefs) ? null : "PP_StockNotOffered";
        }

        internal static IEnumerable<Thing> ExportThings(PropertyArea sup, ThingDef def, ISet<ThingDef> cropDefs = null)
        {
            if (sup?.map == null || def == null) yield break;
            foreach (Thing t in sup.map.listerThings.ThingsOfDef(def))
                if (ExportEligible(t, sup, cropDefs)) yield return t;
        }
        internal static Pawn Seller(ProductionOrder o) => o.automatic ? o.supplierPawn : o.Supplier()?.Owner;
        internal static bool SourceValid(ProductionOrder o)
        {
            if (o.sourceStoreKey != null)
            {
                var store = StorageRoles.FindByKey(o.sourceStoreKey);
                if (store == null) return false;
                var shop = new ShopStore(store);
                return shop.IsOpen && shop.Map?.uniqueID == o.supplierMapId && shop.Owner == o.supplierPawn &&
                    !o.internalTransfer && shop.Owner != o.buyerPawn;
            }
            PropertyArea sup = o.Supplier();
            return sup != null && sup.type == PrivateZoneType.Workshop && AssetOwnership.ValidOwner(sup.Owner) &&
                (o.internalTransfer ? o.automatic && o.buyerPawn == sup.Owner && o.buyerPawn == o.supplierPawn &&
                    BuyerShopArea(o) != sup && o.agreedPerUnit == 0 : sup.Owner != o.buyerPawn) &&
                (!o.automatic || sup.Owner == o.supplierPawn);
        }
        internal static IEnumerable<Thing> SourceThings(ProductionOrder o)
        {
            if (!SourceValid(o)) return Enumerable.Empty<Thing>();
            if (o.sourceStoreKey == null) return ExportThings(o.Supplier(), o.def).Where(t => SupplierCompetition.Matches(o, t));
            var shop = new ShopStore(StorageRoles.FindByKey(o.sourceStoreKey));
            return shop.Stock().Where(t => t.def == o.def && SupplierCompetition.Matches(o, t) && ShopUtility.UnitPrice(shop, t) <= o.agreedPerUnit);
        }
        internal static bool AcceptsActual(ProductionOrder o, Thing t)
        {
            if (t == null || t.def != o.def || !BuyerStoreValid(o) || !ProductionRouting.Matches(o, t)) return false;
            if (o.destKey == null) return true;
            return StorageRoles.FindByKey(o.destKey)?.GetStoreSettings()?.AllowedToAccept(t) == true;
        }

        /// <summary>Розподіл готового на експорті між прийнятими замовленнями за чергою й закриття виконаних.</summary>
        public static void Reallocate(GameComponent_Orders comp)
        {
            var left = new Dictionary<Thing, int>();
            bool any = false;
            foreach (ProductionOrder o in comp.Orders.Where(x => x.status == OrderStatus.Accepted).OrderBy(x => x.id).ToList())
            {
                if (!BuyerStoreValid(o)) { Cancel(o); continue; }
                if (o.InTransit)
                {
                    if (o.shipment?.stackCount == o.shipmentCount && AtDestination(o, o.shipment)) ConfirmArrival(o, o.shipment, null);
                    if (o.InTransit)
                    {
                        o.ready = 0;
                        if (o.shipment == null || o.shipment.Destroyed || AssetOwnership.OwnerOf(o.shipment) != o.buyerPawn ||
                            o.shipment.stackCount != o.shipmentCount)
                            o.Trace("PP_DeliveryTrackingLost");
                    }
                }
                if (DeliveryAccounting.Complete(o.quantity, o.delivered, o.Arrived, o.shipmentCount))
                {
                    RemoveBills(o);
                    RawSupply.ClearMarks(o);
                    o.status = OrderStatus.Delivered;
                    o.ready = 0;
                    Messages.Message("PP_OrderDone".Translate(o.quantity, o.def.label), MessageTypeDefOf.PositiveEvent, false);
                    continue;
                }
                if (!SourceValid(o)) { if (!o.InTransit) Cancel(o); continue; }
                int remaining = o.Remaining;
                foreach (Thing t in SourceThings(o).Where(t => AcceptsActual(o, t)).OrderBy(t => t.thingIDNumber))
                {
                    if (!left.TryGetValue(t, out int have)) have = t.stackCount;
                    int count = Math.Min(remaining, have);
                    left[t] = have - count;
                    remaining -= count;
                    if (remaining <= 0) break;
                }
                if (o.InTransit) { o.ready = 0; continue; }
                int previousReady = o.ready;
                o.ready = o.Remaining - remaining;
                if (o.ready > previousReady && o.automatic) o.lastProgressTick = Find.TickManager.TicksGame;
                o.planningReason = o.ready > 0 ? "PP_OrderReadyStock" : o.rawProduction ? "PP_OrderWaitingCrop" :
                    o.stockOnly ? "PP_OrderWaitingStock" : "PP_OrderWaitingProduction";
                // A finished repeat-count bill is not a fulfilled contract: meals can
                // be eaten, destroyed or lost before the buyer collects them.
                if (ProductionRecovery.Manufacturing(o))
                    try { ProductionRecovery.Reconcile(o, Find.TickManager.TicksGame); }
                    catch (Exception e)
                    {
                        o.planningReason = "PP_OrderRecoveryError";
                        o.planningDetail = e.GetBaseException().Message;
                    }
                if (o.ready > 0)
                {
                    if (o.payBlockedUntil > Find.TickManager.TicksGame) continue;
                    any = true;
                    if (!Find.Maps.Any(m => m.uniqueID == o.supplierMapId &&
                        m.mapPawns.FreeColonistsSpawned.Any(p => CanCarryFor(p, o))))
                        o.Trace("PP_DeliveryNoCarrier");
                }
            }
            comp.HasReady = any;
        }

        // ---------- Доставка ----------
        internal static int AllocatedFor(ProductionOrder target, Thing stack)
        {
            var left = new Dictionary<Thing, int>();
            foreach (ProductionOrder o in GameComponent_Orders.Instance.Orders.Where(x => x.status == OrderStatus.Accepted &&
                x.def == stack.def && x.supplierMapId == stack.Map.uniqueID && x.id <= target.id).OrderBy(x => x.id))
            {
                int remaining = Math.Max(0, o.Remaining);
                foreach (Thing t in SourceThings(o).Where(t => AcceptsActual(o, t)).OrderBy(t => t.thingIDNumber))
                {
                    if (!left.TryGetValue(t, out int have)) have = t.stackCount;
                    int take = Math.Min(remaining, have);
                    left[t] = have - take;
                    if (o == target && t == stack) return take;
                    remaining -= take;
                    if (remaining <= 0) break;
                }
            }
            return 0;
        }

        public static bool BuyerStoreValid(ProductionOrder o)
        {
            if (o.destKey == null) return o.buyerPawn == null;
            var store = StorageRoles.FindByKey(o.destKey);
            if (store == null) return false;
            if (o.buyerAreaId >= 0)
            {
                Map map = StorageRoles.MapOf(store);
                PropertyArea area = map == null ? null : MapComponent_Properties.Of(map)?.properties.Find(a => a.id == o.buyerAreaId);
                return map?.uniqueID == o.buyerMapId && area != null && area.type == PrivateZoneType.Workshop &&
                    AssetOwnership.ValidOwner(area.Owner) && area.Owner == o.buyerPawn && StorageRoles.RoleOf(store) == StorageRole.None &&
                    store.GetSlotGroup()?.CellsList.Count > 0 && store.GetSlotGroup().CellsList.All(c => PrivateZoneUtility.GetAt(c, map) == area) &&
                    store.GetStoreSettings()?.filter.Allows(o.def) == true;
            }
            var shop = new ShopStore(store);
            return shop.IsOpen && (!o.automatic || shop.Owner != null && shop.parent.GetStoreSettings()?.filter.Allows(o.def) == true) && shop.Owner == o.buyerPawn &&
                (o.buyerPawn != null || shop.IsColony);
        }

        public static PropertyArea BuyerShopArea(ProductionOrder o)
        {
            ISlotGroupParent store = StorageRoles.FindByKey(o.destKey);
            if (store == null) return null;
            if (o.buyerAreaId < 0) return new ShopStore(store).Shop;
            Map map = StorageRoles.MapOf(store);
            return map == null ? null : MapComponent_Properties.Of(map)?.properties.Find(a => a.id == o.buyerAreaId);
        }

        /// <summary>Представник покупця: для колонії будь-який колоніст, для магазину його власник або працівник.</summary>
        public static bool IsRepresentative(Pawn pawn, ProductionOrder o)
        {
            if (pawn == null || pawn.Faction != Faction.OfPlayer || !pawn.RaceProps.Humanlike || pawn.IsPrisoner || pawn.Downed || pawn.Dead || pawn.Drafted || pawn.InMentalState) return false;
            if (o.buyerPawn == null) return true;
            if (o.buyerPawn == pawn) return true;
            PropertyArea shop = BuyerShopArea(o);
            return shop != null && shop.Owner == o.buyerPawn && shop.IsEmployee(pawn);
        }

        /// <summary>Замовлення, за яким цей пішак може забрати цю купу з експорту (або null).</summary>
        public static ProductionOrder OrderFor(Pawn pawn, Thing stack)
        {
            GameComponent_Orders comp = GameComponent_Orders.Instance;
            if (comp == null || !comp.HasReady || stack == null || !stack.Spawned) return null;
            if (pawn?.Map != stack.Map) return null;
            int now = Find.TickManager.TicksGame;
            foreach (ProductionOrder o in comp.Orders.OrderBy(x => x.id))
            {
                if (o.status != OrderStatus.Accepted || o.InTransit || o.ready <= 0 || o.def != stack.def || o.payBlockedUntil > now ||
                    o.supplierMapId != stack.Map.uniqueID || !IsRepresentative(pawn, o) || !AcceptsActual(o, stack)) continue;
                if (AllocatedFor(o, stack) > 0) return o;
            }
            return null;
        }

        internal static bool CanCarryFor(Pawn pawn, ProductionOrder o) =>
            IsRepresentative(pawn, o) && pawn.workSettings?.EverWork == true &&
            pawn.workSettings.WorkIsActive(WorkTypeDefOf.Hauling) && pawn.carryTracker != null &&
            pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);

        internal static ProductionOrder ShipmentFor(Pawn pawn, Thing t)
        {
            if (t == null || t.Destroyed) return null;
            return GameComponent_Orders.Instance?.Orders.FirstOrDefault(o =>
                o.status == OrderStatus.Accepted && o.InTransit && o.shipment == t &&
                t.stackCount == o.shipmentCount && AssetOwnership.OwnerOf(t) == o.buyerPawn &&
                IsRepresentative(pawn, o) && BuyerStoreValid(o) && (o.destKey == null ||
                    StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey)) == pawn.Map));
        }

        internal static bool AtDestination(ProductionOrder o, Thing t) =>
            t != null && !t.Destroyed && t.Spawned && AssetOwnership.OwnerOf(t) == o.buyerPawn &&
            t.stackCount >= o.shipmentCount && o.destKey != null &&
            StorageRoles.FindByKey(o.destKey) is ISlotGroupParent store &&
            StorageRoles.MapOf(store) == t.Map && t.Position.GetSlotGroup(t.Map)?.parent == store;

        internal static void ConfirmArrival(ProductionOrder o, Thing dropped, Pawn carrier)
        {
            if (!o.InTransit || dropped == null || dropped.Destroyed || !dropped.Spawned ||
                AssetOwnership.OwnerOf(dropped) != o.buyerPawn ||
                (o.destKey != null && !AtDestination(o, dropped))) return;
            o.arrived = DeliveryAccounting.Confirm(o.Arrived, o.delivered, o.shipmentCount);
            o.shipmentCount = 0;
            o.shipment = null;
            o.lastProgressTick = Find.TickManager.TicksGame;
            o.Trace("PP_DeliveryArrived", carrier);
            NoteParentProgress(o);
        }

        private static Job RecoverShipment(Pawn pawn)
        {
            var comp = GameComponent_Orders.Instance;
            if (comp == null) return null;
            foreach (var o in comp.Orders.Where(x => x.status == OrderStatus.Accepted && x.InTransit).OrderBy(x => x.id))
            {
                Thing t = o.shipment;
                if (ShipmentFor(pawn, t) != o || !CanCarryFor(pawn, o)) continue;
                bool carrying = pawn.carryTracker.CarriedThing == t;
                if (!carrying && (pawn.carryTracker.CarriedThing != null || !t.Spawned || t.Map != pawn.Map)) continue;
                if (!carrying && (t.IsForbidden(pawn) || !pawn.CanReserve(t) || !pawn.CanReach(t, PathEndMode.Touch, Danger.Some)))
                { o.Trace("PP_DeliveryRecoveryBlocked", pawn); continue; }
                IntVec3 dest = DestinationCell(o, pawn, t, o.shipmentCount);
                if (!dest.IsValid) { o.Trace("PP_DeliveryNoDestination", pawn); continue; }
                Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(carrying ? "PP_ResumeCarriedDelivery" : "PP_ResumeDelivery"), t, dest);
                job.count = o.shipmentCount;
                o.Trace("PP_DeliveryRecovering", pawn);
                return job;
            }
            return null;
        }

        public static Job TryDeliveryJob(Pawn pawn)
        {
            if (pawn?.workSettings == null || !pawn.workSettings.EverWork ||
                !pawn.workSettings.WorkIsActive(WorkTypeDefOf.Hauling) || pawn.Map == null || pawn.carryTracker == null ||
                !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;
            Job recovery = RecoverShipment(pawn);
            if (recovery != null) return recovery;
            if (pawn.carryTracker.CarriedThing != null) return null;
            var giver = new WorkGiver_DeliverOrders();
            foreach (Thing t in DeliverableStacks(pawn))
            {
                if (!giver.HasJobOnThing(pawn, t)) continue;
                Job job = giver.JobOnThing(pawn, t);
                if (job != null) return job;
            }
            return null;
        }

        public static List<Thing> DeliverableStacks(Pawn pawn)
        {
            var result = new List<Thing>();
            GameComponent_Orders comp = GameComponent_Orders.Instance;
            if (comp == null || !comp.HasReady) return result;
            foreach (ProductionOrder o in comp.Orders)
            {
                if (o.status != OrderStatus.Accepted || o.InTransit || o.ready <= 0 || !CanCarryFor(pawn, o)) continue;
                if (o.supplierMapId != pawn.Map?.uniqueID) continue;
                foreach (Thing t in SourceThings(o))
                    if (AcceptsActual(o, t) && !result.Contains(t)) result.Add(t);
            }
            return result;
        }

        /// <summary>Клітинка на складі-призначенні, куди влізе товар (або найкращий склад колонії).</summary>
        public static IntVec3 DestinationCell(ProductionOrder o, Pawn pawn, Thing stack, int count = 1)
        {
            ISlotGroupParent store = StorageRoles.FindByKey(o.destKey);
            Map map = pawn.Map;
            if (store != null && AcceptsActual(o, stack) && StorageRoles.MapOf(store) == map && store.GetSlotGroup() != null)
            {
                IntVec3 first = IntVec3.Invalid;
                foreach (IntVec3 c in store.GetSlotGroup().CellsList)
                {
                    if (!first.IsValid) first = c;
                    int items = 0;
                    bool room = false;
                    foreach (Thing t in map.thingGrid.ThingsListAt(c))
                    {
                        if (t.def.category != ThingCategory.Item) continue;
                        items++;
                        if (t.def == stack.def && AssetOwnership.OwnerOf(t) == o.buyerPawn && stack.def.stackLimit - t.stackCount >= count &&
                            t.Stuff == stack.Stuff && (AssetOwnership.OwnerOf(stack) != o.buyerPawn || t.CanStackWith(stack))) room = true;
                    }
                    if ((room || items < c.GetMaxItemsAllowedInCell(map)) && pawn.CanReserve(c) && pawn.CanReach(c, PathEndMode.OnCell, Danger.Some)) return c;
                }
                return IntVec3.Invalid;
            }
            if (o.destKey != null) return IntVec3.Invalid;
            if (StoreUtility.TryFindBestBetterStoreCellFor(stack, pawn, map, StoragePriority.Unstored, Faction.OfPlayer, out IntVec3 cell, true))
                return cell;
            return pawn.Position;
        }

        /// <summary>Оплата за забрану партію в момент забору. false, якщо покупцю нічим платити.</summary>
        // A paid ingredient delivery is progress on the parent manufacturing contract.
        // Do not let a long crop cycle immediately time out its kitchen after the rice arrives.
        internal static void NoteParentProgress(ProductionOrder child)
        {
            var comp = GameComponent_Orders.Instance;
            if (comp == null) return;
            int parentId = child.parentOrderId;
            var seen = new HashSet<int>();
            while (parentId >= 0 && seen.Add(parentId))
            {
                var parent = comp.Orders.Find(o => o.id == parentId);
                if (!AutoProduction.Active(parent)) break;
                parent.lastProgressTick = Find.TickManager.TicksGame;
                parentId = parent.parentOrderId;
            }
        }

        public static bool TryPay(ProductionOrder o, Pawn pawn, int count)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            Pawn seller = Seller(o);
            if (o.internalTransfer)
                return count > 0 && SourceValid(o) && BuyerStoreValid(o) && AssetOwnership.ValidOwner(o.buyerPawn) &&
                    seller == o.buyerPawn && o.agreedPerUnit == 0;
            if (!SourceValid(o) || !BuyerStoreValid(o) || bank == null || count <= 0 ||
                (o.buyerPawn != null && (!AssetOwnership.ValidOwner(o.buyerPawn) || o.buyerPawn == seller))) return false;
            long cost = (long)o.agreedPerUnit * count;
            if (cost <= 0 || cost > int.MaxValue) return false;
            int total = (int)cost;
            bool ok = o.buyerPawn != null
                ? BankUtility.PhysicalCount(ThingDefOf.Silver) >= bank.TotalClaims(ThingDefOf.Silver) &&
                    bank.TryPaySale(o.buyerPawn, seller, total, o)
                : seller != null && bank.TryTransferColonyToPawn(seller, total, o);
            if (ok) GameComponent_Market.Instance?.ObserveWholesaleCash(pawn.Map, o, total);

            if (!ok)
            {
                o.payBlockedUntil = Find.TickManager.TicksGame + GenDate.TicksPerHour;
                Messages.Message("PP_OrderPayFail".Translate(o.buyerPawn != null ? o.buyerPawn.LabelShort : "PP_OrderColony".Translate().ToString(), total),
                    MessageTypeDefOf.RejectInput, false);
            }
            return ok;
        }
    }

    /// <summary>Робота «Доставка замовлень» (тип роботи «Перенесення»): представник покупця забирає готове з експорту.</summary>
    public class WorkGiver_DeliverOrders : WorkGiver_Scanner
    {
        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.HaulableEver);

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            return OrderUtility.DeliverableStacks(pawn);
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            var o = OrderUtility.OrderFor(pawn, t);
            if (o == null || pawn.carryTracker == null || pawn.carryTracker.CarriedThing != null) return false;
            // The vanilla scanner may check forbiddance before JobOnThing. The direct work prefix
            // also calls this method; do not reject a legal contract before its access scope exists.
            return CanEvaluate(pawn, o, t);
        }

        private static bool CanEvaluate(Pawn pawn, ProductionOrder o, Thing t) =>
            OrderUtility.CanCarryFor(pawn, o) && OrderUtility.AllocatedFor(o, t) > 0;

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            ProductionOrder o = OrderUtility.OrderFor(pawn, t);
            if (o == null || pawn.carryTracker.CarriedThing != null || !CanEvaluate(pawn, o, t)) return null;
            int count = Mathf.Min(t.stackCount, o.ready, OrderUtility.AllocatedFor(o, t), pawn.carryTracker.AvailableStackSpace(t.def));
            if (count < 1) { o.Trace("PP_DeliveryNoCarrySpace", pawn); return null; }

            IntVec3 destination;
            // Grant scoped access BEFORE IsForbidden / path checks. No change to allowed-area,
            // manual forbiddance or unrelated property. Persistent pass only for a chosen job.
            using (RetailCheck.EnterOrder(pawn, o, t))
            {
                if (t.IsForbidden(pawn)) { o.Trace("PP_DeliveryForbidden", pawn); return null; }
                if (!pawn.CanReserve(t)) { o.Trace("PP_DeliveryReserved", pawn); return null; }
                if (!pawn.CanReach(t, PathEndMode.Touch, Danger.Some)) { o.Trace("PP_DeliveryNoRoute", pawn); return null; }
                destination = OrderUtility.DestinationCell(o, pawn, t, count);
                if (!destination.IsValid) { o.Trace("PP_DeliveryNoDestination", pawn); return null; }
            }
            PropertyArea sup = PrivateZoneUtility.GetAt(t.Position, t.Map);
            if (sup != null && sup.Owner != null && !PrivateZoneUtility.CanAccess(sup, pawn))
                sup.Invite(pawn, OrderUtility.WorkGiverPassTicks);
            Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("PP_DeliverOrder"), t, destination);
            job.count = count;
            o.Trace("PP_DeliveryJobIssued", pawn);
            return job;
        }
    }

    /// <summary>Підійти до товару, оплатити, взяти, віднести на склад-призначення й покласти.</summary>
    public class JobDriver_DeliverOrder : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing t = job.targetA.Thing;
            ProductionOrder o = OrderUtility.OrderFor(pawn, t);
            if (o == null) return false;
            using (RetailCheck.EnterOrder(pawn, o, t))
            {
                bool ok = !t.IsForbidden(pawn) && pawn.Reserve(job.targetA, job, 1, job.count, null, errorOnFailed);
                o.Trace(ok ? "PP_DeliveryReservedJob" : "PP_DeliveryReserved", pawn);
                return ok;
            }
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            // Do not install a global FailOnDestroyedOrNull(A): a legal split/merge can
            // destroy the original source stack after pickup, while the paid stack still exists.
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            Toil pick = new Toil();
            pick.defaultCompleteMode = ToilCompleteMode.Instant;
            pick.initAction = () =>
            {
                Thing stack = job.targetA.Thing;
                ProductionOrder o = OrderUtility.OrderFor(pawn, stack);
                int count = stack == null || o == null ? 0 : Mathf.Min(job.count, stack.stackCount, o.ready,
                    OrderUtility.AllocatedFor(o, stack), pawn.carryTracker.AvailableStackSpace(stack.def));
                if (count > 0)
                    using (RetailCheck.EnterOrder(pawn, o, stack))
                        if (stack.IsForbidden(pawn)) count = 0;
                IntVec3 dest = count > 0 ? OrderUtility.DestinationCell(o, pawn, stack, count) : IntVec3.Invalid;
                if (o == null || count < 1 || !dest.IsValid || pawn.carryTracker.CarriedThing != null || GameComponent_Assets.Instance == null)
                {
                    o?.Trace("PP_DeliveryPickupChanged", pawn);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                IntVec3 source = stack.Position;
                Map map = pawn.Map;
                Pawn seller = OrderUtility.Seller(o);
                Thing part = stack.SplitOff(count);
                if (part == null || part.Destroyed) { o.Trace("PP_DeliveryPickupChanged", pawn); EndJobWith(JobCondition.Incompletable); return; }

                // Stage the exact physical batch in the empty carry container before any money moves.
                // TryStartCarry can split or fail; use the actual carried instance, not the old source reference.
                int staged = 0;
                try { staged = pawn.carryTracker.TryStartCarry(part, count); }
                catch (Exception e) { Log.Warning("[PrivateProperty] v38 shipment staging failed: " + e.GetBaseException().Message); }
                Thing carried = pawn.carryTracker.CarriedThing;
                bool complete = staged == count && carried != null && carried.stackCount == count &&
                    carried.def == o.def && AssetOwnership.OwnerOf(carried) == seller;
                if (complete) AssetOwnership.SetOwner(carried, o.buyerPawn);
                IntVec3 actualDest = complete ? OrderUtility.DestinationCell(o, pawn, carried, count) : IntVec3.Invalid;
                if (!complete || AssetOwnership.OwnerOf(carried) != o.buyerPawn || !actualDest.IsValid || !OrderUtility.TryPay(o, pawn, count))
                {
                    // Carry and any detached remainder still belong to the seller. Return them without charging.
                    o.Trace(!complete ? "PP_DeliveryCarryFailed" : !actualDest.IsValid ? "PP_DeliveryNoDestination" : "PP_DeliveryPaymentFailed", pawn);
                    if (carried != null)
                    {
                        AssetOwnership.SetOwner(carried, seller);
                        if (!pawn.carryTracker.TryDropCarriedThing(source, ThingPlaceMode.Direct, out Thing restored))
                            pawn.carryTracker.TryDropCarriedThing(source, ThingPlaceMode.Near, out restored);
                    }
                    if (part != carried) ShopUtility.Restore(part, stack, source, map, seller);
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                // Economic commit is irreversible; shipment identity is persisted immediately.
                o.arrived = o.Arrived;
                o.delivered += count;
                AssetOwnership.SetOutputOrderId(carried, -1);
                o.shipment = carried;
                o.shipmentCount = count;
                o.lastProgressTick = Find.TickManager.TicksGame;
                o.ready = 0; // one pending physical batch per order
                carried.SetForbidden(false, false);
                job.SetTarget(TargetIndex.A, carried);
                job.SetTarget(TargetIndex.B, actualDest);
                o.Trace("PP_DeliveryPaid", pawn);
                if (o.internalTransfer) GameComponent_Market.Instance?.ObserveInternalTransfer(pawn.Map, o, count);
                else GameComponent_Market.Instance?.ObserveWholesale(pawn.Map, o, count);
                if (!o.internalTransfer && o.sourceStoreKey != null)
                {
                    var store = StorageRoles.FindByKey(o.sourceStoreKey);
                    if (store != null) new ShopStore(store).RecordWholesale(o.agreedPerUnit * count, count);
                }
            };
            yield return pick;
            yield return Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);
            yield return DropShipment(pawn, job);
        }

        internal static Toil DropShipment(Pawn pawn, Job job)
        {
            Toil drop = new Toil();
            drop.defaultCompleteMode = ToilCompleteMode.Instant;
            drop.initAction = () =>
            {
                Thing carried = pawn.carryTracker.CarriedThing;
                ProductionOrder o = OrderUtility.ShipmentFor(pawn, carried);
                if (o == null) return; // cancelled: buyer retains physical goods, no further charge
                if (o.destKey != null && (!OrderUtility.AcceptsActual(o, carried) || StorageRoles.FindByKey(o.destKey) is not ISlotGroupParent store ||
                    job.targetB.Cell.GetSlotGroup(pawn.Map)?.parent != store))
                { o.Trace("PP_DeliveryNoDestination", pawn); return; }
                carried.SetForbidden(false, false);
                if (pawn.carryTracker.TryDropCarriedThing(job.targetB.Cell, ThingPlaceMode.Direct, out Thing dropped) &&
                    pawn.carryTracker.CarriedThing == null)
                    OrderUtility.ConfirmArrival(o, dropped, pawn);
                else o.Trace("PP_DeliveryDropFailed", pawn);
            };
            return drop;
        }
    }

    // Recovery never pays again. Only the exact already-paid stack can be moved.
    public class JobDriver_ResumeDelivery : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing t = job.targetA.Thing;
            return OrderUtility.ShipmentFor(pawn, t) != null &&
                (pawn.carryTracker.CarriedThing == t || t.Spawned && pawn.Reserve(job.targetA, job, 1, job.count, null, errorOnFailed));
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            if (job.def.defName == "PP_ResumeDelivery")
            {
                yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
                Toil pick = new Toil();
                pick.defaultCompleteMode = ToilCompleteMode.Instant;
                pick.initAction = () =>
                {
                    Thing t = job.targetA.Thing;
                    ProductionOrder o = OrderUtility.ShipmentFor(pawn, t);
                    if (o == null || !t.Spawned || pawn.carryTracker.CarriedThing != null ||
                        pawn.carryTracker.AvailableStackSpace(t.def) < o.shipmentCount ||
                        pawn.carryTracker.TryStartCarry(t, o.shipmentCount) != o.shipmentCount)
                    { o?.Trace("PP_DeliveryRecoveryBlocked", pawn); EndJobWith(JobCondition.Incompletable); return; }
                    o.shipment = pawn.carryTracker.CarriedThing;
                    job.SetTarget(TargetIndex.A, o.shipment);
                };
                yield return pick;
            }
            yield return Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);
            yield return JobDriver_DeliverOrder.DropShipment(pawn, job);
        }
    }
}
