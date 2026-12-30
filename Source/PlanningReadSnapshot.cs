using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // One uninterrupted read-only preview. Never persisted, never reused for
    // accepting/reserving/paying orders. A later preview starts with fresh facts.
    internal sealed class PlanningReadSnapshot
    {
        private readonly GameComponent_Orders comp;
        private readonly Map map;
        internal readonly List<PropertyArea> Areas;
        internal readonly List<ShopStore> Shops;
        private readonly Dictionary<PropertyArea, List<Building_WorkTable>> benches = new Dictionary<PropertyArea, List<Building_WorkTable>>();
        private readonly Dictionary<(PropertyArea, StorageRole), List<ISlotGroupParent>> stores = new Dictionary<(PropertyArea, StorageRole), List<ISlotGroupParent>>();
        private readonly Dictionary<(PropertyArea, ThingDef), List<Thing>> exports = new Dictionary<(PropertyArea, ThingDef), List<Thing>>();
        private readonly Dictionary<string, List<Thing>> retail = new Dictionary<string, List<Thing>>();
        private readonly Dictionary<PropertyArea, List<Thing>> inputs = new Dictionary<PropertyArea, List<Thing>>();
        private readonly Dictionary<PropertyArea, HashSet<ThingDef>> raw = new Dictionary<PropertyArea, HashSet<ThingDef>>();
        private readonly Dictionary<PropertyArea, HashSet<ThingDef>> crops = new Dictionary<PropertyArea, HashSet<ThingDef>>();
        private readonly Dictionary<PropertyArea, HashSet<ThingDef>> recipes = new Dictionary<PropertyArea, HashSet<ThingDef>>();
        private readonly Dictionary<PropertyArea, HashSet<ThingDef>> qualifiedRecipes = new Dictionary<PropertyArea, HashSet<ThingDef>>();
        private readonly Dictionary<(PropertyArea, Building_WorkTable, RecipeDef), (bool ok, string detail)> workforce =
            new Dictionary<(PropertyArea, Building_WorkTable, RecipeDef), (bool ok, string detail)>();
        private readonly Dictionary<ThingDef, Dictionary<Thing, int>> free = new Dictionary<ThingDef, Dictionary<Thing, int>>();
        private readonly Dictionary<(ISlotGroupParent, ThingDef), bool> room = new Dictionary<(ISlotGroupParent, ThingDef), bool>();
        private readonly Dictionary<(PropertyArea, ThingDef), bool> import = new Dictionary<(PropertyArea, ThingDef), bool>();
        private readonly Dictionary<(PropertyArea, ThingDef), bool> local = new Dictionary<(PropertyArea, ThingDef), bool>();
        private readonly Dictionary<(PropertyArea, ThingDef), int> prices = new Dictionary<(PropertyArea, ThingDef), int>();

        internal PlanningReadSnapshot(GameComponent_Orders comp, Map map)
        {
            this.comp = comp; this.map = map;
            Areas = OrderUtility.Enterprises().Where(a => a.map == map).ToList();
            Shops = StorageRoles.ShopStores(map).Where(s => s.IsOpen && s.Key != null)
                .GroupBy(s => s.Key).Select(g => g.First()).OrderBy(s => s.Key).ToList();
        }

        internal List<Building_WorkTable> Benches(PropertyArea a) =>
            ReadMemo.Get(benches, a, () => OrderUtility.BenchesIn(a));
        internal List<ISlotGroupParent> Stores(PropertyArea a, StorageRole role) =>
            ReadMemo.Get(stores, (a, role), () => OrderUtility.StoresIn(a, role));
        internal List<Thing> Exports(PropertyArea a, ThingDef def) =>
            ReadMemo.Get(exports, (a, def), () => OrderUtility.ExportThings(a, def, FarmCrops(a)).ToList());
        internal List<Thing> Retail(ShopStore shop) =>
            ReadMemo.Get(retail, shop.Key, () => shop.Stock().ToList());
        internal List<Thing> Inputs(PropertyArea a) =>
            ReadMemo.Get(inputs, a, () => AutoProduction.InputThings(a).ToList());
        internal HashSet<ThingDef> Raw(PropertyArea a) =>
            ReadMemo.Get(raw, a, () => new HashSet<ThingDef>(RawSupply.PotentialProducts(a)));
        internal HashSet<ThingDef> FarmCrops(PropertyArea a) => a == null ? null :
            ReadMemo.Get(crops, a, () => RawSupply.FarmCropDefs(a, Benches(a).Count == 0));
        internal HashSet<ThingDef> Recipes(PropertyArea a) =>
            ReadMemo.Get(recipes, a, () => new HashSet<ThingDef>(Benches(a)
                .SelectMany(b => b.def.AllRecipes ?? new List<RecipeDef>())
                .Where(r => r.AvailableNow && r.products != null && r.products.Count == 1)
                .Select(r => r.products[0].thingDef)));
        internal bool CanMake(PropertyArea area, Building_WorkTable bench, RecipeDef recipe, out string detail)
        {
            var result = ReadMemo.Get(workforce, (area, bench, recipe), () =>
            {
                bool ok = ProductionWorkforce.CanMake(area, bench, recipe, out string why);
                return (ok: ok, detail: why);
            });
            detail = result.detail;
            return result.ok;
        }
        internal HashSet<ThingDef> QualifiedRecipes(PropertyArea a) =>
            ReadMemo.Get(qualifiedRecipes, a, () => new HashSet<ThingDef>(Benches(a)
                .SelectMany(b => (b.def.AllRecipes ?? new List<RecipeDef>())
                    .Where(r => r.AvailableNow && r.products != null && r.products.Count == 1 && CanMake(a, b, r, out _)))
                .Select(r => r.products[0].thingDef)));
        internal Dictionary<Thing, int> Uncommitted(ThingDef def) =>
            ReadMemo.Get(free, def, () => comp == null ? new Dictionary<Thing, int>() :
                SupplierCompetition.Uncommitted(comp, map, def));
        internal bool HasRoom(ISlotGroupParent store, ThingDef def) =>
            ReadMemo.Get(room, (store, def), () => AutoProduction.HasRoom(store, def));
        internal bool HasImport(PropertyArea a, ThingDef def) =>
            ReadMemo.Get(import, (a, def), () => ExternalJobs.HasImportOffer(a, def));
        internal bool Local(PropertyArea a, ThingDef def, Func<bool> calculate) =>
            ReadMemo.Get(local, (a, def), calculate);
        internal int Price(PropertyArea a, ThingDef def, Func<int> calculate) =>
            ReadMemo.Get(prices, (a, def), calculate);
    }
}
