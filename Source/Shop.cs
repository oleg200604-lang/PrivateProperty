using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    /// <summary>
    /// Склад з роллю «Магазин» (будь-яка полиця, шафа чи зона складу). Власник береться з власності типу «Магазин»,
    /// де лежить склад. Що продається, визначає фільтр складу, товар це речі на його клітинках.
    /// Ціна = ринкова вартість × ринковий індекс типу × націнка, або ручний множник власника.
    /// </summary>
    public class ShopStore
    {
        public readonly ISlotGroupParent parent;
        public ShopStore(ISlotGroupParent parent) { this.parent = parent; }
        public string Key => StorageRoles.KeyOf(parent);
        public Map Map => StorageRoles.MapOf(parent);
        public bool Alive => StorageRoles.IsAlive(parent) && StorageRoles.RoleOf(parent) == StorageRole.Shop;
        private StorageEntry Entry => StorageRoles.EntryOf(parent, true);
        public int Revenue => Entry?.revenue ?? 0;
        public int SalesCount => Entry?.salesCount ?? 0;
        private int appealTick = -1;
        private float appeal = 1f;
        public float ServiceAppeal
        {
            get
            {
                int now = Find.TickManager.TicksGame;
                if (appealTick != now) { appeal = ConsumerPreferences.RoomAppeal(this); appealTick = now; }
                return appeal;
            }
        }
        public float Attractiveness(Pawn pawn) => ConsumerPreferences.PersonalAppeal(pawn, ServiceAppeal);

        public PropertyArea Shop
        {
            get
            {
                SlotGroup g = parent?.GetSlotGroup();
                Map map = Map;
                if (g == null || map == null || g.CellsList.Count == 0) return null;
                PropertyArea area = PrivateZoneUtility.GetAt(g.CellsList[0], map);
                return area != null && g.CellsList.All(c => PrivateZoneUtility.GetAt(c, map) == area) ? area : null;
            }
        }

        // All cells must belong to the same legal plot, or all be ordinary colony land.
        public static bool CanOperate(ISlotGroupParent parent)
        {
            Map map = StorageRoles.MapOf(parent);
            SlotGroup g = parent?.GetSlotGroup();
            if (map == null || g == null || g.CellsList.Count == 0) return false;
            PropertyArea area = PrivateZoneUtility.GetAt(g.CellsList[0], map);
            if (g.CellsList.Any(c => PrivateZoneUtility.GetAt(c, map) != area)) return false;
            if (area == null) return true;
            if (area.Owner == null) return area.type == PrivateZoneType.Shop || area.type == PrivateZoneType.Public;
            return area.type == PrivateZoneType.Shop && AssetOwnership.ValidOwner(area.Owner);
        }

        public Pawn Owner => Shop?.Owner;
        public bool IsOpen => Alive && CanOperate(parent);
        public bool IsColony => IsOpen && Owner == null;

        public int FixedShopPrice => IsColony ? Entry?.fixedShopPrice ?? 0 : 0;
        public int FixedPrice(ThingDef def)
        {
            if (!IsColony || Entry == null) return 0;
            return Entry.fixedPrices.TryGetValue(def, out int c) ? c : 0;
        }
        public void SetFixedShopPrice(int price)
        {
            if (IsColony && Entry != null) Entry.fixedShopPrice = System.Math.Max(0, price);
        }
        public void SetFixedPrice(ThingDef def, int price)
        {
            if (!IsColony || Entry == null || def == null) return;
            if (price > 0) Entry.fixedPrices[def] = price;
            else Entry.fixedPrices.Remove(def);
        }
        private float PriceAnchor(Pawn owner) =>
            Mathf.Clamp(1.15f * EconomicBehavior.Factor(owner, EconomicFactor.SellPrice), 0.65f, 1.60f);

        private StorageEntry PricingEntry(Pawn owner)
        {
            StorageEntry e = Entry;
            int id = owner?.thingIDNumber ?? 0;
            if (e != null && e.pricingOwnerId != id)
            {
                e.autoPrices.Clear();
                e.soldToday.Clear();
                e.pricingOwnerId = id;
            }
            return e;
        }

        public float AutoMultiplier(ThingDef def)
        {
            Pawn owner = Owner;
            StorageEntry e = PricingEntry(owner);
            return e != null && e.autoPrices.TryGetValue(def, out float value)
                ? Mathf.Clamp(value, 0.65f, 1.60f) : PriceAnchor(owner);
        }
        internal bool CanRaiseForProcurement(ThingDef def, int unit)
        {
            float index = GameComponent_Market.Instance?.IndexOf(def) ?? 1f;
            return AutoProduction.Enabled(this) && def.BaseMarketValue > 0 &&
                unit <= AutoProduction.Price(def.BaseMarketValue * Mathf.Clamp(index * 1.6f, .5f, 2.5f) * .85f);
        }
        internal void RaiseForProcurement(ThingDef def, int unit)
        {
            if (!CanRaiseForProcurement(def, unit)) return;
            float index = GameComponent_Market.Instance?.IndexOf(def) ?? 1f;
            var entry = PricingEntry(Owner);
            if (entry != null)
                entry.autoPrices[def] = Mathf.Clamp(Mathf.Max(AutoMultiplier(def), unit / (.85f * def.BaseMarketValue * index)), .65f, 1.6f);
        }
        public void RecordSale(ThingDef def, int silver, int qty)
        {
            StorageEntry e = PricingEntry(Owner);
            if (e == null) return;
            e.revenue = (int)System.Math.Min(int.MaxValue, (long)e.revenue + silver);
            e.salesCount = (int)System.Math.Min(int.MaxValue, (long)e.salesCount + qty);
            e.soldToday.TryGetValue(def, out int count);
            e.soldToday[def] = (int)System.Math.Min(int.MaxValue, (long)count + qty);
        }
        internal void RecordWholesale(int silver, int qty)
        {
            StorageEntry e = Entry;
            if (e == null) return;
            e.revenue = (int)System.Math.Min(int.MaxValue, (long)e.revenue + silver);
            e.salesCount = (int)System.Math.Min(int.MaxValue, (long)e.salesCount + qty);
            // Wholesale is tracked by ObserveWholesale, not consumer sell-through.
        }
        public void DailyUpdate()
        {
            Pawn owner = Owner;
            StorageEntry e = PricingEntry(owner);
            if (e == null) return;
            if (IsOpen && !IsColony)
            {
                float anchor = PriceAnchor(owner);
                float pricing = Mathf.Clamp(EconomicBehavior.Factor(owner, EconomicFactor.SellPrice), .75f, 1.4f);
                var stock = Stock().GroupBy(t => t.def).ToDictionary(g => g.Key, g => g.Sum(t => t.stackCount));
                foreach (ThingDef def in stock.Keys.Union(e.soldToday.Keys).Union(e.autoPrices.Keys).ToList())
                {
                    stock.TryGetValue(def, out int have);
                    e.soldToday.TryGetValue(def, out int sold);
                    float value = AutoMultiplier(def);
                    if (sold > 0) value *= 1f + 0.08f * pricing * sold / Mathf.Max(1f, (float)sold + have);
                    else if (have > 0) value *= 1f - .06f / pricing;
                    else if (GameComponent_Orders.Instance?.Orders.Any(o => AutoProduction.Active(o) && o.automatic &&
                        o.destKey == Key && o.def == def && o.status == OrderStatus.Accepted) != true)
                        value = Mathf.Lerp(value, anchor, 0.10f);
                    value = Mathf.Clamp(value, 0.65f, 1.60f);
                    if (have == 0 && sold == 0 && Mathf.Abs(value - anchor) < 0.01f) e.autoPrices.Remove(def);
                    else e.autoPrices[def] = value;
                }
            }
            e.soldToday.Clear();
        }

        // Re-evaluate the vanilla storage filter and exact owner at the time of sale.
        public bool Lists(Thing t)
        {
            if (t == null || !t.Spawned || t.Map != Map || t.def.category != ThingCategory.Item ||
                !IsOpen || t.IsForbidden(Faction.OfPlayer) || AssetOwnership.OwnerOf(t) != Owner) return false;
            if (t.Position.GetSlotGroup(t.Map)?.parent != parent) return false;
            StorageSettings settings = parent.GetStoreSettings();
            return settings == null || settings.AllowedToAccept(t);
        }
        public List<Thing> Stock()
        {
            var result = new List<Thing>();
            if (!IsOpen) return result;
            // One synchronous scan: validate the whole plot once, then inspect the items.
            // Lists() remains the live authority for every transaction.
            Map map = Map;
            Pawn owner = Owner;
            StorageSettings settings = parent.GetStoreSettings();
            var seen = new HashSet<Thing>();
            foreach (IntVec3 c in parent.GetSlotGroup().CellsList)
                foreach (Thing t in map.thingGrid.ThingsListAt(c))
                    if (t.Spawned && t.Map == map && t.def.category == ThingCategory.Item &&
                        !t.IsForbidden(Faction.OfPlayer) && AssetOwnership.OwnerOf(t) == owner &&
                        t.Position.GetSlotGroup(map)?.parent == parent &&
                        (settings == null || settings.AllowedToAccept(t)) && seen.Add(t))
                        result.Add(t);
            return result;
        }
    }

    /// <summary>
    /// Живий ринок: загальний для всіх магазинів індекс ціни кожного типу товару.
    /// Попит (продані штуки) відносно залишків піднімає ціну, непродане дешевшає, усе повільно тягнеться до 1.
    /// </summary>
    public partial class GameComponent_Market : GameComponent
    {
        private Dictionary<ThingDef, float> index = new Dictionary<ThingDef, float>();
        private List<ThingDef> iKeys;
        private List<float> iVals;
        private Dictionary<ThingDef, int> pressure = new Dictionary<ThingDef, int>();
        private List<ThingDef> pKeys;
        private List<int> pVals;

        public const float MinIndex = 0.6f;
        public const float MaxIndex = 2.5f;

        public GameComponent_Market(Game game) { }

        public static GameComponent_Market Instance => Current.Game?.GetComponent<GameComponent_Market>();

        public float IndexOf(ThingDef def)
        {
            return index.TryGetValue(def, out float v) ? v : 1f;
        }

        public void RecordSale(ThingDef def, int qty)
        {
            pressure.TryGetValue(def, out int cur);
            pressure[def] = (int)System.Math.Min(int.MaxValue, (long)cur + qty);
        }

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now % GenDate.TicksPerHour == 0) SampleDemand(now);
            TickExternalMarket(now);
            if (now % GenDate.TicksPerDay != 0) return;
            DailyUpdate();
        }

        private void DailyUpdate()
        {
            var stock = new Dictionary<ThingDef, int>();
            foreach (Map map in Find.Maps)
                foreach (ShopStore c in StorageRoles.ShopStores(map))
                {
                    c.DailyUpdate();
                    foreach (Thing t in c.Stock())
                    {
                        stock.TryGetValue(t.def, out int cur);
                        stock[t.def] = (int)System.Math.Min(int.MaxValue, (long)cur + t.stackCount);
                    }
                }

            var shortage = Find.Maps.Where(m => m.IsPlayerHome).SelectMany(CurrentDemand)
                .Where(r => r.scope == "" && r.def != null && r.solventUnmet > 0)
                .GroupBy(r => r.def).ToDictionary(g => g.Key, g => g.Sum(r => r.solventUnmet));
            foreach (ThingDef def in index.Keys.Union(pressure.Keys).Union(stock.Keys).Union(shortage.Keys).ToList())
            {
                float p = IndexOf(def);
                pressure.TryGetValue(def, out int demand);
                stock.TryGetValue(def, out int have);

                shortage.TryGetValue(def, out float unmet);
                // Sales are a flow and unmet demand a snapshot: use the stronger signal, never sum them.
                float signal = Mathf.Max(demand, unmet);
                if (signal > 0) p *= 1f + .15f * signal / (signal + have); // дефіцит дорожчає
                else if (have > 0) p *= 0.97f;                                      // непродане дешевшає
                p += (1f - p) * 0.05f;                                              // дрейф до базової ціни
                p = Mathf.Clamp(p, MinIndex, MaxIndex);

                if (Mathf.Abs(p - 1f) < 0.01f) index.Remove(def);
                else index[def] = p;
            }
            pressure.Clear();
        }

        public override void ExposeData()
        {
            ExposeDemand();
            ExposeExternalMarket();
            Scribe_Collections.Look(ref index, "index", LookMode.Def, LookMode.Value, ref iKeys, ref iVals);
            Scribe_Collections.Look(ref pressure, "pressure", LookMode.Def, LookMode.Value, ref pKeys, ref pVals);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (index == null) index = new Dictionary<ThingDef, float>();
                if (pressure == null) pressure = new Dictionary<ThingDef, int>();
                foreach (ThingDef d in index.Keys.Where(k => k == null).ToList()) index.Remove(d);
                foreach (ThingDef d in pressure.Keys.Where(k => k == null).ToList()) pressure.Remove(d);
            }
        }
    }

    public static class ShopUtility
    {
        public static bool IsListed(Thing t)
        {
            if (t == null || !t.Spawned || t.def.category != ThingCategory.Item) return false;
            return StorageRoles.ShopAt(t.Position, t.Map)?.Lists(t) == true;
        }

        public static bool BlockOrdinaryUse(Thing t, Pawn pawn)
        {
            if (pawn == null || pawn.Faction != Faction.OfPlayer || !pawn.RaceProps.Humanlike || pawn.IsPrisoner ||
                t == null || !t.Spawned || t.def.category != ThingCategory.Item) return false;
            ShopStore shop = StorageRoles.ShopAt(t.Position, t.Map);
            // The private owner can still use their own goods; neither shoppers nor public workers get free retail stock.
            return shop != null && shop.Lists(t) && shop.Owner != pawn;
        }

        public static int UnitPrice(ShopStore shop, Thing t)
        {
            if (shop.IsColony)
            {
                int fixedPrice = shop.FixedPrice(t.def);
                if (fixedPrice > 0) return fixedPrice;
                if (shop.FixedShopPrice > 0) return shop.FixedShopPrice;
                return ToPrice(t.MarketValue);
            }
            float index = GameComponent_Market.Instance?.IndexOf(t.def) ?? 1f;
            return ToPrice(t.MarketValue * Mathf.Clamp(index * shop.AutoMultiplier(t.def), 0.50f, 2.50f));
        }

        private static int ToPrice(float value)
        {
            if (float.IsNaN(value) || value <= 1f) return 1;
            return (int)System.Math.Min(1000000000d, System.Math.Round((double)value));
        }

        public static bool EligibleBuyer(Pawn buyer)
        {
            return AssetOwnership.ValidOwner(buyer) && buyer.Spawned && buyer.Faction == Faction.OfPlayer &&
                buyer.RaceProps.Humanlike && !buyer.IsPrisoner && !buyer.Downed && !buyer.Drafted &&
                !buyer.InMentalState && buyer.inventory != null;
        }

        internal static bool CanVisitOffer(Pawn buyer, ShopStore counter, Thing stack, int qty)
        {
            if (qty <= 0 || !EligibleBuyer(buyer) || counter?.Lists(stack) != true) return false;
            using (RetailCheck.Enter(buyer, counter, stack))
                return buyer.CanReserve(stack, 1, qty) && buyer.CanReach(stack, PathEndMode.Touch, Danger.Some);
        }

        public static string PurchaseProblem(Pawn buyer, ShopStore counter, Thing stack, int qty)
        {
            var bank = GameComponent_Bank.Instance;
            if (bank == null || GameComponent_Assets.Instance == null || !EligibleBuyer(buyer) || counter == null)
                return "PP_ShopFailGeneric".Translate();
            if (!counter.IsOpen || buyer.Map != counter.Map) return "PP_ShopNoOwner".Translate();
            if (counter.Owner == buyer) return "PP_ShopFailOwner".Translate(buyer.LabelShort);
            if (qty <= 0 || !counter.Lists(stack) || qty > SupplierCompetition.RetailAvailable(counter, stack))
                return "PP_ShopFailStock".Translate();
            long cost = (long)UnitPrice(counter, stack) * qty;
            if (cost > int.MaxValue) return "PP_ShopFailGeneric".Translate();
            if (!bank.CanPaySale(buyer, counter.Owner, (int)cost, emergencyFood: TransactionBudget.EmergencyFood(buyer, stack)))
                return "PP_ShopFailFunds".Translate(buyer.LabelShort, bank.Balance(buyer, ThingDefOf.Silver), cost);
            return null;
        }

        // A purchase has one owner and one price. Stage into inventory without merging;
        // if payment fails restore the same physical piece, not an equivalent new Thing.
        public static bool TryBuy(Pawn buyer, ShopStore counter, Thing stack, int qty,
            bool announce, out Thing purchased, int maxUnitPrice = int.MaxValue)
        {
            purchased = null;
            string problem = PurchaseProblem(buyer, counter, stack, qty);
            if (problem != null) { Reject(problem, announce); return false; }
            int unit = UnitPrice(counter, stack);
            if (System.Math.Abs(buyer.Position.x - stack.Position.x) > 1 ||
                System.Math.Abs(buyer.Position.z - stack.Position.z) > 1)
            { Reject("PP_ShopFailReach".Translate(buyer.LabelShort), announce); return false; }
            if (unit > maxUnitPrice) { Reject("PP_ShopPriceChanged".Translate(), announce); return false; }
            var bank = GameComponent_Bank.Instance;
            if (BankUtility.PhysicalCount(ThingDefOf.Silver) < bank.TotalClaims(ThingDefOf.Silver))
            { Reject("PP_ShopUnbacked".Translate(), announce); return false; }
            Pawn seller = counter.Owner;
            int total = unit * qty;
            IntVec3 source = stack.Position;
            Map map = stack.Map;
            ThingDef def = stack.def;
            float referencePrice = Mathf.Max(1f, stack.MarketValue * (GameComponent_Market.Instance?.IndexOf(def) ?? 1f));
            Thing part = stack.SplitOff(qty);
            if (part == null || part.Destroyed) return false;
            if (part.Spawned) part.DeSpawn();
            AssetOwnership.SetOwner(part, buyer);
            if (AssetOwnership.OwnerOf(part) != buyer)
            {
                Restore(part, stack, source, map, seller);
                return false;
            }
            part.SetForbidden(false, false);
            var inventory = buyer.inventory.innerContainer;
            bool staged = false;
            try { staged = inventory.TryAdd(part, false); }
            catch (System.Exception e) { Log.Warning("[PrivateProperty] Inventory staging failed: " + e.GetBaseException().Message); }
            if (!staged || !inventory.Contains(part) || part.stackCount != qty || !bank.TryPaySale(buyer, seller, total, emergencyFood: TransactionBudget.EmergencyFood(buyer, part)))
            {
                if (inventory.Contains(part)) part = inventory.Take(part, part.stackCount);
                Restore(part, stack, source, map, seller);
                Reject("PP_ShopFailGeneric".Translate(), announce);
                return false;
            }
            purchased = part;
            counter.RecordSale(def, total, qty);
            GameComponent_Reputation.Instance?.Observe(buyer, counter, unit / referencePrice);
            GameComponent_Market.Instance?.RecordSale(def, qty);
            GameComponent_Market.Instance?.ObserveRetail(map, counter.Key, def, qty, total);
            if (announce)
            {
                string who = seller == null ? "PP_AssetColony".Translate().ToString() : seller.LabelShort.ToString();
                Messages.Message("PP_ShopBought".Translate(buyer.LabelShort, qty, def.label, total, who),
                    MessageTypeDefOf.PositiveEvent, false);
            }
            return true;
        }

        internal static void Restore(Thing part, Thing original, IntVec3 cell, Map map, Pawn seller)
        {
            if (part == null || part.Destroyed) return;
            AssetOwnership.SetOwner(part, seller);
            if (original != part && original.Spawned && original.CanStackWith(part))
            {
                original.TryAbsorbStack(part, true);
                if (part.Destroyed) return;
            }
            if (!part.Spawned && part.holdingOwner == null &&
                !GenPlace.TryPlaceThing(part, cell, map, ThingPlaceMode.Near))
                GenSpawn.Spawn(part, cell, map, WipeMode.VanishOrMoveAside);
        }

        private static void Reject(string reason, bool announce)
        {
            if (announce) Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
        }

        public static bool OrderPurchase(Pawn buyer, ShopStore counter, Thing stack, int qty)
        {
            string problem = PurchaseProblem(buyer, counter, stack, qty);
            if (problem == null && !CanVisitOffer(buyer, counter, stack, qty))
                problem = "PP_ShopFailReach".Translate(buyer.LabelShort);
            if (problem != null) { Reject(problem, true); return false; }
            Job job = MakeShoppingJob(stack, qty, false);
            job.playerForced = true;
            buyer.jobs.TryTakeOrderedJob(job);
            return true;
        }

        internal static Job MakeShoppingJob(Thing stack, int count, bool wear)
        {
            // Keep the existing shopping JobDef for save compatibility. Target B marks automatic wear.
            Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("PP_Shopping"), stack);
            job.count = count;
            if (wear) job.targetB = new LocalTargetInfo(stack.Position);
            return job;
        }
    }
}
