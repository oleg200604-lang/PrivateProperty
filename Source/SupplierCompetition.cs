using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // Quote ranking only. Offers never create orders, reserves, bills, goods or money.
    internal static class SupplierCompetition
    {
        internal sealed class Quote
        {
            public float score;
            public bool physical;
            public int units, price;
            public string key;
            public Func<bool> commit;
        }

        internal static DemandRow Preference(ProductionOrder o, Map map)
        {
            string scope = o.destKey == null ? "" : o.buyerAreaId >= 0 ? "W:" + o.buyerAreaId : "S:" + o.destKey;
            var rows = GameComponent_Market.Instance?.CurrentDemand(map);
            var row = rows?.FirstOrDefault(r => r.def == o.def && r.scope == scope && r.preferenceCount > 0);
            return row ?? rows?.FirstOrDefault(r => r.def == o.def && r.scope == "");
        }

        internal static int Quality(Thing t) => t is ThingWithComps c && c.GetComp<CompQuality>() is CompQuality q ? (int)q.Quality : -1;
        internal static int Condition(Thing t) => t.def.useHitPoints && t.MaxHitPoints > 0
            ? Mathf.Clamp(Mathf.FloorToInt(5f * t.HitPoints / t.MaxHitPoints), 0, 5) : 5;
        internal static int ExportPrice(Thing t) => AutoProduction.Price(t.MarketValue *
            (GameComponent_Market.Instance?.IndexOf(t.def) ?? 1f) * .8f);

        internal static float ActualFit(DemandRow row, Thing item)
        {
            float fit = ConsumerPreferences.MaterialPreference(row, item.def, item.Stuff);
            if (item is Apparel && row != null && row.preferenceCount > 0)
            {
                float cold = row.coldWish / row.preferenceCount, heat = row.heatWish / row.preferenceCount;
                float thermal = Mathf.Min(cold, Mathf.Max(0, ConsumerPreferences.Actual(item, "Insulation_Cold"))) +
                    Mathf.Min(heat, Mathf.Max(0, ConsumerPreferences.Actual(item, "Insulation_Heat")));
                fit *= 1f + Mathf.Clamp(thermal * .025f, 0f, .65f);
            }
            int q = Quality(item);
            if (q >= 0) fit *= Mathf.Clamp(1f + .12f * (q - 2), .65f, 1.65f);
            // Quality and condition are observed, never assumed for unmade products.
            fit *= Mathf.Lerp(.45f, 1f, Condition(item) / 5f);
            return Mathf.Clamp(fit, .2f, 3f);
        }

        internal static float Score(ProductionOrder order, int units, int price, float fit, float distance, float delay)
        {
            float fill = Mathf.Clamp01(units / (float)Math.Max(1, order.Remaining));
            float reference = Mathf.Max(1f, AutoProduction.Value(order.def));
            float pricePenalty = order.internalTransfer ? 0f : Mathf.Max(0, price) / reference;
            // Small orders can still be worthwhile; readiness and distance are costs, not absolute priorities.
            return fit * (.4f + .6f * fill) /
                (1f + pricePenalty + Mathf.Max(0, distance) / 80f + Mathf.Max(0, delay));
        }

        internal static float Distance(ProductionOrder o, IntVec3 source)
        {
            var cells = StorageRoles.FindByKey(o.destKey)?.GetSlotGroup()?.CellsList;
            if (cells == null || cells.Count == 0) return 0f;
            IntVec3 to = cells[0];
            return Math.Abs(to.x - source.x) + Math.Abs(to.z - source.z);
        }

        // Match the physical variant priced during acceptance, without binding a fragile Thing ID.
        internal static bool Matches(ProductionOrder o, Thing t) => !o.quotedVariant ||
            t.Stuff == o.quotedStuff && Quality(t) == o.quotedQuality && Condition(t) >= o.quotedCondition;
        internal static void Bind(ProductionOrder o, Thing example)
        {
            o.quotedVariant = true; o.quotedStuff = example.Stuff;
            o.quotedQuality = Quality(example); o.quotedCondition = Condition(example);
        }

        internal static int RetailAvailable(ShopStore shop, Thing item)
        {
            var comp = GameComponent_Orders.Instance;
            if (comp == null || !comp.Orders.Any(o => AutoProduction.Active(o) && o.status == OrderStatus.Accepted &&
                o.sourceStoreKey == shop.Key && o.def == item.def)) return item.stackCount;
            return Uncommitted(comp, shop.Map, item.def).TryGetValue(item, out int left) ? left : item.stackCount;
        }

        // A short-lived read-only snapshot for an uninterrupted analysis pass.
        // Never pass this to a checkout, delivery, reservation or payment.
        internal sealed class RetailSample
        {
            private readonly Map map;
            private readonly GameComponent_Orders comp;
            private readonly HashSet<(string key, ThingDef def)> committed;
            private readonly Dictionary<ThingDef, Dictionary<Thing, int>> byDef =
                new Dictionary<ThingDef, Dictionary<Thing, int>>();
            internal RetailSample(Map map)
            {
                this.map = map;
                comp = GameComponent_Orders.Instance;
                committed = new HashSet<(string, ThingDef)>();
                if (comp != null)
                    foreach (var o in comp.Orders)
                        if (AutoProduction.Active(o) && o.status == OrderStatus.Accepted &&
                            o.sourceStoreKey != null && o.supplierMapId == map.uniqueID && o.def != null)
                            committed.Add((o.sourceStoreKey, o.def));
            }
            internal int Available(ShopStore shop, Thing item)
            {
                if (!committed.Contains((shop.Key, item.def))) return item.stackCount;
                if (!byDef.TryGetValue(item.def, out var left))
                    byDef[item.def] = left = Uncommitted(comp, map, item.def);
                return left.TryGetValue(item, out int n) ? n : item.stackCount;
            }
        }

        // Mirror the same FIFO allocation as OrderUtility.Reallocate; no second reservation system.
        internal static Dictionary<Thing, int> Uncommitted(GameComponent_Orders comp, Map map, ThingDef def)
        {
            var left = new Dictionary<Thing, int>();
            foreach (var o in comp.Orders.Where(x => AutoProduction.Active(x) && x.status == OrderStatus.Accepted &&
                x.def == def && x.supplierMapId == map.uniqueID).OrderBy(x => x.id))
            {
                int remaining = o.Remaining;
                foreach (var t in OrderUtility.SourceThings(o).Where(t => OrderUtility.AcceptsActual(o, t)).OrderBy(t => t.thingIDNumber))
                {
                    if (!left.TryGetValue(t, out int have)) have = t.stackCount;
                    int take = Math.Min(remaining, have);
                    left[t] = have - take; remaining -= take;
                    if (remaining <= 0) break;
                }
            }
            return left;
        }
    }
}
