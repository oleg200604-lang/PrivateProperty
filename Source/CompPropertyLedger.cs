using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public class CompProperties_PropertyLedger : CompProperties
    {
        public CompProperties_PropertyLedger() { compClass = typeof(CompPropertyLedger); }
    }

    /// <summary>
    /// "Власність у голові" пішака: що саме він має — кількість нерухомості, клітинок, будівель
    /// і всі речі (ресурси), що лежать у його приватних територіях. Основа для майбутньої
    /// економіки (оренда, продаж, податки, спадок тощо).
    /// </summary>
    public class CompPropertyLedger : ThingComp
    {
        public int propertyCount;
        public int cellCount;
        public int buildingCount;
        public float wealth;                                   // сумарна ринкова вартість
        public int luxuryPoints;                               // розкіш понад норму (див. HouseUtility)
        public List<HouseEntry> houses = new List<HouseEntry>(); // не зберігається, перераховується
        public int lastRefreshTick = -99999;
        public Dictionary<ThingDef, int> resources = new Dictionary<ThingDef, int>();   // предмети
        public Dictionary<ThingDef, int> buildings = new Dictionary<ThingDef, int>();   // будівлі

        private List<ThingDef> resKeys, bldKeys;
        private List<int> resVals, bldVals;

        public Pawn Pawn => parent as Pawn;
        public bool OwnsAnything => propertyCount > 0 || resources.Count > 0 || buildingCount > 0 || wealth > 0f;

        /// <summary>Усі території, якими володіє цей пішак (на всіх мапах).</summary>
        public static List<PropertyArea> PropertiesOf(Pawn pawn)
        {
            var list = new List<PropertyArea>();
            if (pawn == null) return list;
            foreach (Map m in Find.Maps)
            {
                MapComponent_Properties comp = MapComponent_Properties.Of(m);
                if (comp == null) continue;
                foreach (PropertyArea a in comp.properties)
                    if (a.Owner == pawn) list.Add(a);
            }
            return list;
        }

        public void Refresh()
        {
            lastRefreshTick = Find.TickManager.TicksGame;
            resources.Clear();
            buildings.Clear();
            propertyCount = cellCount = buildingCount = 0;
            wealth = 0f;
            houses.Clear();
            luxuryPoints = 0;
            if (Pawn == null) return;

            foreach (PropertyArea area in PropertiesOf(Pawn))
            {
                propertyCount++;
                Map map = area.map;
                if (map == null) continue;
                cellCount += area.cells.Count;
            }
            GameComponent_Assets.Instance?.EnsureMigrated();
            foreach (Thing t in GameComponent_Assets.Instance?.OwnedBy(Pawn) ?? Enumerable.Empty<Thing>())
            {
                if (t.def.category == ThingCategory.Item)
                {
                    Add(resources, t.def, t.stackCount);
                    wealth += t.MarketValue * t.stackCount;
                }
                else
                {
                    Add(buildings, t.def, 1);
                    buildingCount++;
                    wealth += t.GetStatValue(StatDefOf.MarketValue);
                }
            }

            wealth += GameComponent_Bank.Instance?.WealthOf(Pawn) ?? 0f; // гроші на рахунку

            // Житлові власності -> будинки з кімнатами; розкіш рахується по власнику в сумі.
            foreach (PropertyArea area in PropertiesOf(Pawn))
            {
                if (area.type != PrivateZoneType.Residence || area.map == null) continue;
                houses.Add(new HouseEntry { area = area, rooms = HouseUtility.RoomsOf(area) });
            }
            luxuryPoints = HouseUtility.ComputeLuxury(houses);
        }

        public void RefreshIfStale(int maxAge = 120)
        {
            if (Find.TickManager.TicksGame - lastRefreshTick > maxAge) Refresh();
        }

        private static void Add(Dictionary<ThingDef, int> d, ThingDef def, int n)
        {
            d.TryGetValue(def, out int cur);
            d[def] = cur + n;
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref propertyCount, "propertyCount");
            Scribe_Values.Look(ref cellCount, "cellCount");
            Scribe_Values.Look(ref buildingCount, "buildingCount");
            Scribe_Values.Look(ref wealth, "wealth");
            Scribe_Values.Look(ref luxuryPoints, "luxuryPoints");
            Scribe_Collections.Look(ref resources, "resources", LookMode.Def, LookMode.Value, ref resKeys, ref resVals);
            Scribe_Collections.Look(ref buildings, "buildings", LookMode.Def, LookMode.Value, ref bldKeys, ref bldVals);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (resources == null) resources = new Dictionary<ThingDef, int>();
                if (buildings == null) buildings = new Dictionary<ThingDef, int>();
                lastRefreshTick = -99999;
            }
        }
    }

    public static class LedgerUtility
    {
        public static CompPropertyLedger Ledger(this Pawn p) => p?.GetComp<CompPropertyLedger>();

        public static void Invalidate(Pawn p)
        {
            CompPropertyLedger ledger = p.Ledger();
            if (ledger != null) ledger.lastRefreshTick = -99999;
        }

        public static void RefreshOwner(Pawn p)
        {
            if (p != null && !p.Destroyed) p.Ledger()?.Refresh();
        }
    }
}
