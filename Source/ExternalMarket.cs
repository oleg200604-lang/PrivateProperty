using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // Forecast, not inventory or a second demand ledger. Values are estimated silver/day.
    public sealed class TraderInterest
    {
        public TraderKindDef kind;
        public float imports, exports, weight = 1f;
        public bool known;
        public int factions;
        public ThingDef topImport, topExport;
        internal float bestImport, bestExport;
    }

    public sealed class ExternalMarketSnapshot
    {
        public int tick;
        public float turnover, extraChance;
        public List<TraderInterest> traders = new List<TraderInterest>();
    }

    // Bounded evidence of actual stock on previous visits; never a promise of next stock.
    public sealed class ObservedTraderStock : IExposable
    {
        public TraderKindDef kind;
        public ThingDef def;
        public int tick;
        public void ExposeData()
        {
            Scribe_Defs.Look(ref kind, "kind");
            Scribe_Defs.Look(ref def, "def");
            Scribe_Values.Look(ref tick, "tick");
        }
    }

    internal static class ExternalTradeRules
    {
        private static readonly FieldInfo Generators = AccessTools.Field(typeof(TraderKindDef), "stockGenerators");
        private static readonly FieldInfo CaravanKinds = AccessTools.Field(typeof(FactionDef), "caravanTraderKinds");
        private static readonly Dictionary<Type, MethodInfo> Rules = new Dictionary<Type, MethodInfo>();
        // Tradeability is from the colony's point of view. Never invoke GenerateThings:
        // it can consume RNG, generate pawns, register world objects or execute mod code.
        internal static (bool buy, bool sell, bool known) Capability(TraderKindDef kind, ThingDef def)
        {
            bool buy = false, sell = false, known = false;
            if (!(Generators?.GetValue(kind) is IEnumerable generators)) return (false, false, false);
            foreach (object gen in generators)
            {
                if (gen == null) continue;
                try
                {
                    Type type = gen.GetType();
                    if (!Rules.TryGetValue(type, out MethodInfo rule))
                        Rules[type] = rule = AccessTools.Method(type, "TradeabilityFor", new[] { typeof(ThingDef) });
                    if (rule == null || !rule.ReturnType.IsEnum) continue;
                    string result = rule.Invoke(gen, new object[] { def })?.ToString();
                    switch (result)
                    {
                        case "All": buy = sell = known = true; break;
                        case "Buyable": buy = known = true; break;
                        case "Sellable": sell = known = true; break;
                        case "None": known = true; break;
                    }
                }
                catch (Exception) { /* opaque third-party generator: neutral, no invented assortment */ }
            }
            return (buy, sell, known);
        }
        internal static Dictionary<TraderKindDef, int> PotentialKinds()
        {
            var kinds = new Dictionary<TraderKindDef, int>();
            if (CaravanKinds == null || Find.FactionManager == null) return kinds;
            foreach (Faction f in Find.FactionManager.AllFactions)
            {
                if (f == null || f.IsPlayer || f.def == null || f.defeated || f.HostileTo(Faction.OfPlayer)) continue;
                if (!(CaravanKinds.GetValue(f.def) is IEnumerable values)) continue;
                foreach (TraderKindDef kind in values.OfType<TraderKindDef>().Distinct())
                {
                    if (kind == null) continue;
                    kinds.TryGetValue(kind, out int n);
                    kinds[kind] = n + 1;
                }
            }
            return kinds;
        }
    }

    public partial class GameComponent_Market
    {
        private Dictionary<int, int> lastMarketArrival = new Dictionary<int, int>();
        private List<int> arrivalKeys, arrivalTicks;
        private readonly Dictionary<int, ExternalMarketSnapshot> externalSnapshots = new Dictionary<int, ExternalMarketSnapshot>();
        private int lastExternalCheck = -1;
        public bool autonomousExternalTrades = true;
        private List<ObservedTraderStock> observedTraderStock = new List<ObservedTraderStock>();
        private int lastStockObservation = -1;
        private void ExposeExternalMarket()
        {
            Scribe_Collections.Look(ref lastMarketArrival, "lastMarketArrivalV25", LookMode.Value, LookMode.Value, ref arrivalKeys, ref arrivalTicks);
            Scribe_Values.Look(ref lastExternalCheck, "lastExternalCheckV25", -1);
            Scribe_Values.Look(ref autonomousExternalTrades, "autonomousExternalTradesV26", true);
            Scribe_Collections.Look(ref observedTraderStock, "observedTraderStockV25", LookMode.Deep);
            Scribe_Values.Look(ref lastStockObservation, "lastStockObservationV25", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (lastMarketArrival == null) lastMarketArrival = new Dictionary<int, int>();
                if (observedTraderStock == null) observedTraderStock = new List<ObservedTraderStock>();
                observedTraderStock.RemoveAll(x => x == null || x.kind == null || x.def == null);
                externalSnapshots.Clear();
            }
        }
        public void ObserveCaravanArrival(Map map)
        {
            if (map != null && map.IsPlayerHome) lastMarketArrival[map.uniqueID] = Find.TickManager.TicksGame;
        }
        private void ObserveVisitingStock(int now)
        {
            if (now % (6 * GenDate.TicksPerHour) != 0 || lastStockObservation == now) return;
            lastStockObservation = now;
            observedTraderStock.RemoveAll(x => now - x.tick > 30 * GenDate.TicksPerDay);
            var lookup = observedTraderStock.GroupBy(x => (x.kind, x.def)).ToDictionary(g => g.Key, g => g.First());
            foreach (Map map in Find.Maps.Where(m => m.IsPlayerHome))
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                {
                    if (pawn.Faction == null || pawn.Faction == Faction.OfPlayer || pawn.Faction.HostileTo(Faction.OfPlayer)) continue;
                    try
                    {
                        if (!((object)pawn is ITrader trader) || trader.TraderKind == null || !trader.CanTradeNow) continue;
                        foreach (Thing t in trader.Goods)
                        {
                            if (t == null || t.Destroyed || t.def == ThingDefOf.Silver || t.def.category != ThingCategory.Item) continue;
                            var key = (trader.TraderKind, t.def);
                            if (!lookup.TryGetValue(key, out ObservedTraderStock record))
                            {
                                if (observedTraderStock.Count >= 10000) continue;
                                record = new ObservedTraderStock { kind = key.Item1, def = key.Item2 };
                                observedTraderStock.Add(record);
                                lookup.Add(key, record);
                            }
                            record.tick = now;
                        }
                    }
                    catch (Exception) { /* opaque carrier or modded trade API: no evidence recorded */ }
                }
        }
        private static float SafeValue(ThingDef def)
        {
            float v = def.BaseMarketValue;
            return float.IsNaN(v) || float.IsInfinity(v) || v <= 0f ? 0f : Mathf.Min(100000f, v);
        }
        public ExternalMarketSnapshot ExternalInterest(Map map)
        {
            if (map == null || !map.IsPlayerHome) return new ExternalMarketSnapshot();
            int now = Find.TickManager.TicksGame;
            if (externalSnapshots.TryGetValue(map.uniqueID, out ExternalMarketSnapshot cached) &&
                now >= cached.tick && now - cached.tick < 6 * GenDate.TicksPerHour) return cached;
            var result = new ExternalMarketSnapshot { tick = now };
            try
            {
                var history = DemandHistory(map).Where(d => d.day < Day).Take(7).ToList();
                var current = CurrentDemand(map).Where(r => r.def != null).ToList();
                var colony = current.Where(r => r.scope == "").ToDictionary(r => r.def);
                var business = current.Where(r => r.scope != "").GroupBy(r => r.def)
                    .ToDictionary(g => g.Key, g => g.Sum(r => r.procurementSolvent));
                var past = history.SelectMany(d => d.rows).Where(r => r.scope == "" && r.def != null)
                    .GroupBy(r => r.def).ToDictionary(g => g.Key, g => g.ToList());
                var kinds = ExternalTradeRules.PotentialKinds();
                // Include every loaded trader definition; only faction caravan candidates get arrival weights.
                foreach (TraderKindDef kind in DefDatabase<TraderKindDef>.AllDefsListForReading)
                {
                    kinds.TryGetValue(kind, out int factions);
                    result.traders.Add(new TraderInterest { kind = kind, factions = factions });
                }
                var byKind = result.traders.Where(t => t.factions > 0).ToList();
                var observed = new HashSet<(TraderKindDef, ThingDef)>(observedTraderStock
                    .Where(x => now - x.tick <= 30 * GenDate.TicksPerDay).Select(x => (x.kind, x.def)));
                var listed = new HashSet<Thing>();
                var cheap = new Dictionary<ThingDef, float>();
                foreach (ShopStore shop in StorageRoles.ShopStores(map).Where(s => s.IsOpen))
                    foreach (Thing t in shop.Stock())
                    {
                        if (!listed.Add(t) || t.MarketValue <= 0f) continue;
                        // Actual listing price accounts for material, quality and manual public prices.
                        // Discount to MarketValue is a signal only, not a quoted external trade price.
                        float discount = Mathf.Clamp01(1f - ShopUtility.UnitPrice(shop, t) / t.MarketValue);
                        cheap.TryGetValue(t.def, out float value);
                        cheap[t.def] = value + t.stackCount * discount;
                    }
                foreach (ThingDef def in colony.Keys.Union(business.Keys).Union(past.Keys).Union(cheap.Keys))
                {
                    if (def == ThingDefOf.Silver || def.category != ThingCategory.Item) continue;
                    float unit = SafeValue(def);
                    if (unit <= 0) continue;
                    colony.TryGetValue(def, out DemandRow row);
                    business.TryGetValue(def, out float procurement);
                    past.TryGetValue(def, out List<DemandRow> days);
                    float sold = days == null ? 0 : (float)days.Sum(r => (long)r.retail) / history.Count;
                    float wholesale = days == null ? 0 : (float)days.Sum(r => (long)r.wholesale) / history.Count;
                    float money = days == null ? 0 : (float)days.Sum(r => (double)r.retailSilver) / history.Count;
                    // External sales/purchases are separate trade legs, not new consumer or wholesale demand.
                    float externalMoney = days == null ? 0 : (float)days.Sum(r => (double)r.externalImportSilver + r.externalExportSilver) / history.Count;
                    if (history.Count == 0 && row != null)
                    {
                        // Cold start only: count actual transactions today, not extrapolated hourly activity.
                        sold = row.retail; wholesale = row.wholesale; money = row.retailSilver; externalMoney = row.externalImportSilver + row.externalExportSilver;
                    }
                    result.turnover += money + wholesale * unit + externalMoney;
                    float ordered = row?.ordered ?? 0;
                    float available = (row?.publicStock ?? 0) + (row?.retailStock ?? 0) +
                        Mathf.Max(0, (row?.exportStock ?? 0) - (row?.reservedExport ?? 0));
                    float gap = Mathf.Max(0, Mathf.Min(row?.solvent ?? 0, row?.unmet ?? 0) - ordered);
                    // Retail demand and replenishment often describe the same item. Use max, not sum.
                    float flow = Mathf.Max(sold, wholesale); // same unit can pass through wholesale and retail
                    float import = unit * Mathf.Max(Mathf.Max(gap, procurement), Mathf.Max(0, flow - available - ordered) + flow * .15f);
                    cheap.TryGetValue(def, out float discountStock);
                    float listedStock = (row?.retailStock ?? 0) + Mathf.Max(0, (row?.exportStock ?? 0) - (row?.reservedExport ?? 0));
                    float spare = Mathf.Max(0, listedStock - Mathf.Max(flow * 2f, row?.needed ?? 0) - ordered);
                    float cheapSurplus = Mathf.Min(spare, discountStock + Mathf.Max(0, (row?.exportStock ?? 0) -
                        (row?.reservedExport ?? 0)) * Mathf.Clamp01(1f - IndexOf(def)));
                    float export = unit * cheapSurplus;
                    if (import <= 0 && export <= 0) continue;
                    foreach (TraderInterest trader in byKind)
                    {
                        var cap = ExternalTradeRules.Capability(trader.kind, def);
                        bool actual = observed.Contains((trader.kind, def));
                        trader.known |= cap.known || actual;
                        // Actual observed stock supplements unknown/custom generation, with lower confidence.
                        float incoming = cap.buy ? import : actual ? import * .5f : 0f;
                        float outgoing = cap.sell ? export : 0f;
                        trader.imports += incoming;
                        trader.exports += outgoing;
                        if (incoming > trader.bestImport) { trader.bestImport = incoming; trader.topImport = def; }
                        if (outgoing > trader.bestExport) { trader.bestExport = outgoing; trader.topExport = def; }
                    }
                }
                foreach (TraderInterest trader in byKind)
                    trader.weight = 1f + 2f * (1f - Mathf.Exp(-(trader.imports + trader.exports) / 400f));
                float opportunity = byKind.Count == 0 ? 0f : byKind.Max(t => t.imports + t.exports);
                // No multiplication by the number of loaded mods or duplicate traders.
                result.extraChance = byKind.Count == 0 ? 0f :
                    .25f * (1f - Mathf.Exp(-(result.turnover + opportunity) / 600f));
            }
            catch (Exception e)
            {
                Log.Warning("[PrivateProperty] v25 external forecast unavailable: " + e.GetBaseException().Message);
                result = new ExternalMarketSnapshot { tick = now };
            }
            externalSnapshots[map.uniqueID] = result;
            return result;
        }

        internal float ExternalWeight(Map map, TraderKindDef kind)
        {
            if (map == null || kind == null) return 1f;
            return ExternalInterest(map).traders.Find(t => t.kind == kind)?.weight ?? 1f;
        }

        private void TickExternalMarket(int now)
        {
            ObserveVisitingStock(now);
            // One opportunity per game day, no forced incident, no modification of storyteller settings.
            if (now % GenDate.TicksPerDay != GenDate.TicksPerDay / 2 || lastExternalCheck == now) return;
            lastExternalCheck = now;
            var maps = Find.Maps.Where(m => m.IsPlayerHome).OrderBy(m => m.uniqueID).ToList();
            var active = new HashSet<int>(maps.Select(m => m.uniqueID));
            foreach (int id in lastMarketArrival.Keys.Where(id => !active.Contains(id)).ToList()) lastMarketArrival.Remove(id);
            foreach (int id in externalSnapshots.Keys.Where(id => !active.Contains(id)).ToList()) externalSnapshots.Remove(id);
            if (!CaravanInterestPatch.Available || !CaravanArrivalPatch.Available) return;
            var incident = DefDatabase<IncidentDef>.GetNamedSilentFail("TraderCaravanArrival");
            if (incident == null) return;
            foreach (Map map in maps)
            {
                if (lastMarketArrival.TryGetValue(map.uniqueID, out int last) && now - last < 2 * GenDate.TicksPerDay) continue;
                try
                {
                    // Do not pile up caravans: a non-player spawned trader may already be visiting.
                    if (map.mapPawns.AllPawnsSpawned.Any(p => p.Faction != Faction.OfPlayer && CaravanArrivalPatch.HasTrader(p))) continue;
                    if (ExternalInterest(map).extraChance <= 0f) continue;
                    var parms = StorytellerUtility.DefaultParmsNow(incident.category, map);
                    if (!incident.Worker.CanFireNow(parms) || !Rand.Chance(ExternalInterest(map).extraChance)) continue;
                    if (incident.Worker.TryExecute(parms)) ObserveCaravanArrival(map);
                }
                catch (Exception e) { Log.Warning("[PrivateProperty] v25 extra caravan skipped: " + e.GetBaseException().Message); }
            }
        }
    }

    [HarmonyPatch]
    internal static class CaravanArrivalPatch
    {
        [ThreadStatic] internal static Map currentMap;
        private static MethodInfo Target() => AccessTools.Method(typeof(IncidentWorker_TraderCaravanArrival), "TryExecuteWorker", new[] { typeof(IncidentParms) });
        internal static bool Available => Target() != null;
        static bool Prepare() => Available;
        static MethodBase TargetMethod() => Target();
        static void Prefix(IncidentParms __0, out Map __state)
        {
            __state = currentMap;
            currentMap = __0?.target as Map;
        }
        static void Postfix(IncidentParms __0, bool __result)
        {
            if (__result && __0?.target is Map map) GameComponent_Market.Instance?.ObserveCaravanArrival(map);
        }
        static Exception Finalizer(Map __state, Exception __exception)
        {
            currentMap = __state;
            return __exception;
        }

        internal static bool HasTrader(Pawn pawn)
        {
            // Query the vanilla trader property without assuming Pawn's ITrader implementation.
            PropertyInfo prop = AccessTools.Property(typeof(Pawn), "TraderKind");
            if (prop != null) return prop.GetValue(pawn) is TraderKindDef;
            if ((object)pawn is ITrader trader) return trader.TraderKind != null;
            FieldInfo trackerField = AccessTools.Field(typeof(Pawn), "trader");
            object tracker = trackerField?.GetValue(pawn);
            if (tracker == null) return false;
            return AccessTools.Field(tracker.GetType(), "traderKind")?.GetValue(tracker) is TraderKindDef;
        }
    }

    [HarmonyPatch]
    internal static class CaravanInterestPatch
    {
        private static MethodInfo Target() => typeof(IncidentWorker_TraderCaravanArrival)
            .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "TraderKindCommonality" && m.ReturnType == typeof(float) &&
                m.GetParameters().Any(p => p.ParameterType == typeof(TraderKindDef)));
        internal static bool Available => Target() != null;
        static bool Prepare()
        {
            if (!Available) Log.Warning("[PrivateProperty] v25 trader weighting API unavailable; vanilla arrivals unchanged.");
            return Available;
        }
        static MethodBase TargetMethod() => Target();
        static void Postfix(object[] __args, ref float __result)
        {
            if (__result <= 0f || float.IsNaN(__result) || float.IsInfinity(__result)) return;
            var kind = __args.OfType<TraderKindDef>().FirstOrDefault();
            var map = __args.OfType<Map>().FirstOrDefault() ?? (__args.OfType<IncidentParms>().FirstOrDefault()?.target as Map) ?? CaravanArrivalPatch.currentMap;
            if (kind == null || map == null || !map.IsPlayerHome) return;
            __result *= GameComponent_Market.Instance?.ExternalWeight(map, kind) ?? 1f;
        }
    }
}
