using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // Display projection ONLY. DemandRow and live ShopStore lists remain authoritative.
    internal static class EconomyMarket
    {
        internal sealed class Totals
        {
            public double needed, unmet, solvent, supply, listed, sold, soldSilver, offerSilver;
            public int sampleRows;
            public void Add(Totals t)
            {
                sampleRows += t.sampleRows;
                needed += t.needed; unmet += t.unmet; solvent += t.solvent; supply += t.supply;
                listed += t.listed; sold += t.sold; soldSilver += t.soldSilver; offerSilver += t.offerSilver;
            }
        }

        internal sealed class Offer
        {
            public ShopStore shop;
            public long units;
            public double silver;
            public int min = int.MaxValue, max;
            public double Average => units > 0 ? silver / units : 0;
            public void Add(Thing t)
            {
                int price = ShopUtility.UnitPrice(shop, t);
                units += t.stackCount; silver += (double)price * t.stackCount;
                min = Math.Min(min, price); max = Math.Max(max, price);
            }
        }

        internal sealed class Product
        {
            public ThingDef def;
            public string category;
            public readonly Totals totals = new Totals();
            public readonly List<DemandRow> samples = new List<DemandRow>();
            public readonly List<Offer> offers = new List<Offer>();
            public string Label => def?.LabelCap.ToString() ?? UnknownLabel(category);
            public void AddSample(DemandRow r, bool historical)
            {
                samples.Add(r);
                totals.sampleRows++;
                totals.needed += r.needed; totals.unmet += r.unmet; totals.solvent += r.solvent;
                totals.supply += r.publicStock + r.retailStock + Math.Max(0, r.exportStock - r.reservedExport);
                if (historical) totals.listed += r.retailStock;
                totals.sold += r.retail; totals.soldSilver += r.retailSilver;
            }
            public void AddOffer(Offer o)
            {
                offers.Add(o);
                totals.listed += o.units; totals.offerSilver += o.silver;
            }
        }

        internal sealed class Category
        {
            public string id, label;
            public readonly Totals totals = new Totals();
            public readonly Dictionary<string, Category> children = new Dictionary<string, Category>();
            public readonly List<Product> products = new List<Product>();
            public Category Child(string id, string label)
            {
                if (!children.TryGetValue(id, out Category c))
                    children[id] = c = new Category { id = id, label = label };
                return c;
            }
        }

        internal static string UnknownLabel(string category) =>
            (category == "Food" ? "PP_DemandFood" : category == "Apparel" ? "PP_DemandApparel" :
                category == "Drug" ? "PP_DemandDrug" : "PP_EconomyOther").Translate();

        internal static string ShopLabel(ShopStore shop)
        {
            string storage = shop.parent is Zone z ? z.label : shop.parent is Thing t ? t.LabelCap.ToString() : shop.Key;
            return shop.Shop == null ? storage : shop.Shop.label + " / " + storage;
        }

        internal static string OwnerLabel(ShopStore shop) => shop.Owner?.LabelShortCap.ToString() ??
            "PP_DemandColony".Translate().ToString();

        internal static List<ShopStore> Shops(Map map) => StorageRoles.ShopStores(map)
            .Where(s => s.Key != null).GroupBy(s => s.Key).Select(g => g.First()).ToList();

        private static List<ThingCategoryDef> Path(ThingCategoryDef category)
        {
            var path = new List<ThingCategoryDef>();
            var seen = new HashSet<ThingCategoryDef>();
            for (var c = category; c != null && seen.Add(c); c = c.parent)
                if (c.defName != "Root") path.Add(c);
            path.Reverse();
            return path;
        }

        // Every product follows exactly one actual stockpile category path. Multi-category
        // modded products cannot inflate totals. Nutrition-giving foods share Foods even if
        // a mod lacks a Foods assignment; retain their native subcategories when possible.
        private static List<ThingCategoryDef> CanonicalPath(Product p)
        {
            bool food = (p.def != null && p.def.category == ThingCategory.Item &&
                p.def.IsNutritionGivingIngestible && !p.def.IsDrug) || (p.def == null && p.category == "Food");
            string forced = food ? "Foods" :
                p.def == null && p.category == "Apparel" ? "Apparel" :
                p.def == null && p.category == "Drug" ? "Drugs" : null;
            var paths = (p.def?.thingCategories ?? new List<ThingCategoryDef>()).Where(c => c != null)
                .Select(Path).Where(x => x.Count > 0).ToList();
            if (forced != null)
            {
                var preferred = paths.Where(x => x.Any(c => c.defName == forced)).ToList();
                if (preferred.Count > 0) paths = preferred;
                else
                {
                    var category = DefDatabase<ThingCategoryDef>.GetNamedSilentFail(forced);
                    if (category != null) return Path(category);
                    if (forced == "Foods") return new List<ThingCategoryDef>();
                }
            }
            return paths.OrderByDescending(x => x.Count).ThenBy(x => string.Join("/", x.Select(c => c.defName)), StringComparer.Ordinal)
                .FirstOrDefault() ?? new List<ThingCategoryDef>();
        }

        private static void Put(Category root, Product p)
        {
            root.totals.Add(p.totals);
            Category node = root;
            var path = CanonicalPath(p);
            if (path.Count == 0)
            {
                bool food = p.def?.IsNutritionGivingIngestible == true && !p.def.IsDrug || p.category == "Food";
                string id = food ? "_food" : p.category == "Apparel" ? "_apparel" : p.category == "Drug" ? "_drug" : "_other";
                string label = (food ? "PP_EconomyFood" : p.category == "Apparel" ? "PP_DemandApparel" :
                    p.category == "Drug" ? "PP_DemandDrug" : "PP_EconomyOther").Translate();
                node = root.Child(id, label);
                node.totals.Add(p.totals);
            }
            else
                foreach (ThingCategoryDef c in path)
                {
                    node = node.Child(c.defName, c.LabelCap.ToString());
                    node.totals.Add(p.totals);
                }
            node.products.Add(p);
        }

        internal static List<(ThingDef def, Offer offer)> LiveOffers(Map map, string scope, ThingDef filter = null)
        {
            var result = new List<(ThingDef def, Offer offer)>();
            if (scope != "" && !scope.StartsWith("S:")) return result;
            var seen = new HashSet<Thing>();
            foreach (ShopStore shop in Shops(map).Where(s => s.IsOpen && (scope == "" || scope == "S:" + s.Key)))
                foreach (var group in shop.Stock().Where(t => t != null && t.stackCount > 0 &&
                    (filter == null || t.def == filter) && seen.Add(t)).GroupBy(t => t.def))
                {
                    var offer = new Offer { shop = shop };
                    foreach (Thing t in group) offer.Add(t);
                    result.Add((group.Key, offer));
                }
            return result;
        }

        internal static Category Build(Map map, string scope, int dayOffset)
        {
            var root = new Category { id = "", label = "" };
            var products = new Dictionary<ThingDef, Product>();
            var unspecified = new Dictionary<string, Product>();
            Product Get(ThingDef def, string category = "")
            {
                if (def != null)
                {
                    if (!products.TryGetValue(def, out Product p)) products[def] = p = new Product { def = def };
                    return p;
                }
                category = category ?? "";
                if (!unspecified.TryGetValue(category, out Product u)) unspecified[category] = u = new Product { category = category };
                return u;
            }

            var market = GameComponent_Market.Instance;
            int day = Find.TickManager.TicksGame / GenDate.TicksPerDay - dayOffset;
            var snapshot = market?.DemandHistory(map).FirstOrDefault(d => d.day == day);
            if (snapshot != null)
                foreach (DemandRow row in snapshot.rows.Where(r => r.scope == scope))
                    Get(row.def, row.category).AddSample(row, dayOffset != 0);

            if (dayOffset == 0)
                foreach (var item in LiveOffers(map, scope))
                    Get(item.def).AddOffer(item.offer);
            // Workshop scope has only sampled data (including historical) and no own live retail offers.
            if (dayOffset == 0 && scope.StartsWith("W:"))
                foreach (Product p in products.Values.Concat(unspecified.Values))
                    p.totals.listed = p.samples.Sum(r => (double)r.retailStock);
            foreach (Product p in products.Values.Concat(unspecified.Values)) Put(root, p);
            return root;
        }

        internal static string Qty(double n) => n.ToString("0.#");
        internal static string Average(double silver, double units) => silver > 0 && units > 0 ? (silver / units).ToString("0.00") : "—";

        internal static string Details(Product p)
        {
            var rows = p.samples;
            var parts = new List<string>
            {
                "PP_DemandUsed".Translate() + ": " + rows.Sum(r => (long)r.consumed),
                "PP_DemandRetail".Translate() + ": " + rows.Sum(r => (long)r.retail),
                "PP_DemandWholesale".Translate() + ": " + rows.Sum(r => (long)r.wholesale),
                "PP_DemandInternal".Translate() + ": " + rows.Sum(r => (long)r.internalMoved),
                "PP_DemandImported".Translate() + ": " + rows.Sum(r => (long)r.externalImported) + " / " + rows.Sum(r => (double)r.externalImportSilver),
                "PP_DemandExported".Translate() + ": " + rows.Sum(r => (long)r.externalExported) + " / " + rows.Sum(r => (double)r.externalExportSilver),
                "PP_DemandOrders".Translate() + ": " + Qty(rows.Sum(r => (double)r.ordered)),
                "PP_DemandWholesaleAvailable".Translate() + ": " + Qty(rows.Sum(r => Math.Max(0d, r.exportStock - r.reservedExport))),
                "PP_DemandPublicStock".Translate() + ": " + Qty(rows.Sum(r => (double)r.publicStock)),
                "PP_DemandProcure".Translate() + ": " + Qty(rows.Sum(r => (double)r.procurement)) + " / " + Qty(rows.Sum(r => (double)r.procurementSolvent)),
                "PP_DemandIndex".Translate() + ": " + (rows.Count > 0 && rows[0].priceIndex > 0 ? rows[0].priceIndex.ToString("0.00") : "—")
            };
            foreach (DemandRow r in rows.Where(r => r.preferenceCount > 0))
                parts.Add("PP_DemandPreference".Translate((r.coldWish / r.preferenceCount).ToString("0.0"),
                    (r.heatWish / r.preferenceCount).ToString("0.0"), r.preferredStuff?.label ?? "—"));
            return string.Join("\n", parts);
        }
    }

    // Shared view for the new Economy tab and legacy Demand window. No persisted UI state.
    internal sealed class EconomyDemandView
    {
        private string scope = "", query = "";
        private int dayOffset;
        private Vector2 scroll;
        private Map previousMap;
        private EconomyMarket.Category root;
        private long nextRefresh;
        private readonly HashSet<string> expanded = new HashSet<string>();
        internal EconomyDemandView(string initialScope = "") { scope = initialScope ?? ""; }
        private void Refresh() { root = null; scroll = Vector2.zero; }
        private static bool Match(string text, string filter) => string.IsNullOrEmpty(filter) ||
            (text ?? "").IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0;

        private static string ScopeLabel(Map map, string key)
        {
            if (key == "") return "PP_DemandColony".Translate();
            if (key.StartsWith("S:"))
            {
                var s = EconomyMarket.Shops(map).FirstOrDefault(x => x.Key == key.Substring(2));
                return s == null ? "PP_DemandShop".Translate(key.Substring(2), "—").ToString() :
                    EconomyMarket.ShopLabel(s) + " (" + EconomyMarket.OwnerLabel(s) + ")";
            }
            var a = MapComponent_Properties.Of(map)?.properties.FirstOrDefault(x => "W:" + x.id == key);
            return "PP_DemandWorkshop".Translate(a?.label ?? key);
        }

        private sealed class Row
        {
            public string path, label;
            public int depth;
            public EconomyMarket.Totals totals;
            public EconomyMarket.Product product;
            public bool category;
        }
        private bool Includes(EconomyMarket.Category category, bool ancestor)
        {
            return ancestor || Match(category.label, query) || category.products.Any(p => Match(p.Label, query) || Match(p.def?.defName, query)) ||
                category.children.Values.Any(c => Includes(c, false));
        }
        private void Flatten(EconomyMarket.Category node, string path, int depth, bool ancestor, List<Row> rows)
        {
            foreach (var c in node.children.Values.OrderBy(x => x.label))
            {
                if (!Includes(c, ancestor)) continue;
                string key = path + "/" + c.id;
                rows.Add(new Row { category = true, path = key, label = c.label, depth = depth, totals = c.totals });
                if (expanded.Contains(key) || !string.IsNullOrEmpty(query))
                    Flatten(c, key, depth + 1, ancestor || Match(c.label, query), rows);
            }
            foreach (var p in node.products.Where(p => ancestor || Match(p.Label, query) || Match(p.def?.defName, query)).OrderBy(p => p.Label))
                rows.Add(new Row { product = p, label = p.Label, depth = depth, totals = p.totals });
        }

        internal void Draw(Rect rect, Map map)
        {
            if (map == null || GameComponent_Market.Instance == null) return;
            if (previousMap != map)
            {
                if (previousMap != null) { scope = ""; dayOffset = 0; query = ""; expanded.Clear(); }
                previousMap = map; Refresh();
            }
            Text.Font = GameFont.Small;
            float scopeWidth = rect.width * .32f;
            if (Widgets.ButtonText(new Rect(rect.x, rect.y, scopeWidth, 32f), ScopeLabel(map, scope)))
            {
                var scopes = GameComponent_Market.Instance.DemandHistory(map).SelectMany(d => d.rows).Select(r => r.scope)
                    .Concat(EconomyMarket.Shops(map).Select(s => "S:" + s.Key))
                    .Concat(new[] { "", scope }).Distinct().OrderBy(k => k == "" ? "" : ScopeLabel(map, k)).ToList();
                Find.WindowStack.Add(new FloatMenu(scopes.Select(k => new FloatMenuOption(ScopeLabel(map, k), () => { scope = k; Refresh(); })).ToList()));
            }
            float x = rect.x + scopeWidth + 6;
            if (Widgets.ButtonText(new Rect(x, rect.y, 36, 32), "−")) { dayOffset = Math.Min(GameComponent_Market.DemandHistoryDays - 1, dayOffset + 1); Refresh(); }
            Widgets.Label(new Rect(x+40, rect.y+4, 116, 28), "PP_DemandDay".Translate(dayOffset));
            if (Widgets.ButtonText(new Rect(x+156, rect.y, 36, 32), "+")) { dayOffset = Math.Max(0, dayOffset - 1); Refresh(); }
            float searchX = x + 198f;
            Widgets.Label(new Rect(searchX, rect.y+4, 62, 28), "PP_PropertySearch".Translate());
            string next = Widgets.TextField(new Rect(searchX+64, rect.y, Math.Max(50, rect.xMax-searchX-64), 32), query);
            if (next != query) { query = next; scroll = Vector2.zero; }

            long now = Stopwatch.GetTimestamp();
            if (root == null || now >= nextRefresh)
            {
                root = EconomyMarket.Build(map, scope, dayOffset);
                nextRefresh = now + Stopwatch.Frequency;
            }
            Widgets.Label(new Rect(rect.x, rect.y+37, rect.width - 112, 42),
                (dayOffset == 0 ? "PP_EconomyHintToday" : "PP_EconomyHintHistory").Translate());
            if (Widgets.ButtonText(new Rect(rect.xMax-108, rect.y+39, 108, 30), "PP_EconomyCollapse".Translate()))
                { expanded.Clear(); query = ""; scroll = Vector2.zero; }
            var rows = new List<Row>();
            Flatten(root, "", 0, false, rows);
            float headerY = 80;
            const float headerH = 40, rowH = 32;
            var day = scope == "" ? GameComponent_Market.Instance.DemandHistory(map)
                .FirstOrDefault(d => d.day == Find.TickManager.TicksGame / GenDate.TicksPerDay - dayOffset) : null;
            if (day?.hasFoodSample == true)
            {
                Rect summary = new Rect(rect.x, rect.y + headerY, rect.width, 30f);
                Widgets.Label(summary, "PP_NutritionSummary".Translate(day.foodNutritionNeeded.ToString("F1"),
                    day.foodNutritionCovered.ToString("F1"), day.foodNutritionPaid.ToString("F1"),
                    Math.Max(0, day.foodNutritionNeeded - day.foodNutritionCovered).ToString("F1"),
                    day.foodNutritionSolventUnmet.ToString("F1")));
                TooltipHandler.TipRegion(summary, "PP_NutritionSummaryTip".Translate());
                headerY += 32;
            }
            float w = rect.width - 18, nameW = w * .32f, cellW = (w-nameW)/7f;
            string[] headings = {"PP_DemandNeeded","PP_DemandUnmet","PP_DemandSolvent","PP_DemandSupply",
                dayOffset == 0 && !scope.StartsWith("W:") ? "PP_EconomyListedNow" : "PP_EconomyListedSample","PP_EconomyAskAverage","PP_EconomySoldAverage"};
            Widgets.Label(new Rect(rect.x, rect.y+headerY, nameW, headerH), "PP_ShopItem".Translate());
            for (int j=0;j<headings.Length;j++)
            {
                Rect h = new Rect(rect.x+nameW+j*cellW, rect.y+headerY, cellW, headerH);
                Widgets.Label(h, headings[j].Translate());
                if (j >= 5) TooltipHandler.TipRegion(h, (j == 5 ? "PP_EconomyAskTip" : "PP_EconomySoldTip").Translate());
            }
            Rect outer = new Rect(rect.x, rect.y+headerY+headerH, rect.width, rect.height-headerY-headerH);
            if (rows.Count == 0) { Widgets.Label(outer, "PP_DemandEmpty".Translate()); return; }
            Widgets.BeginScrollView(outer, ref scroll, new Rect(0,0,w,Math.Max(1,rows.Count*rowH)));
            int start = Math.Max(0, (int)(scroll.y / rowH)), end = Math.Min(rows.Count, start+(int)(outer.height/rowH)+2);
            for (int i=start;i<end;i++)
            {
                var r = rows[i]; float y=i*rowH, indent=Math.Min(nameW-50, 16*r.depth);
                Rect line=new Rect(0,y,w,rowH);
                if (i%2==0) Widgets.DrawAltRect(line);
                Rect title = new Rect(indent+3,y+2,Math.Max(30,nameW-indent-8),rowH-4);
                if (r.category)
                {
                    bool open=expanded.Contains(r.path) || !string.IsNullOrEmpty(query);
                    if (Widgets.ButtonText(title, (open ? "− " : "+ ") + r.label.Truncate(title.width-30)))
                    {
                        if (!expanded.Remove(r.path)) expanded.Add(r.path);
                    }
                    TooltipHandler.TipRegion(title, "PP_EconomyCategoryTip".Translate());
                }
                else
                {
                    Widgets.Label(title, r.label.Truncate(title.width));
                    TooltipHandler.TipRegion(title, EconomyMarket.Details(r.product));
                    if (dayOffset == 0 && r.product.def != null && r.product.offers.Count > 0 &&
                        Widgets.ButtonInvisible(title))
                        Find.WindowStack.Add(new Window_EconomyOffers(map, r.product.def, scope));
                }
                var t=r.totals;
                string[] cells={t.sampleRows>0 ? EconomyMarket.Qty(t.needed) : "—",t.sampleRows>0 ? EconomyMarket.Qty(t.unmet) : "—",
                    t.sampleRows>0 ? EconomyMarket.Qty(t.solvent) : "—",t.sampleRows>0 ? EconomyMarket.Qty(t.supply) : "—", EconomyMarket.Qty(t.listed),
                    !r.category && dayOffset == 0 ? EconomyMarket.Average(t.offerSilver,t.listed) : "—",
                    !r.category ? EconomyMarket.Average(t.soldSilver,t.sold) : "—"};
                for(int j=0;j<cells.Length;j++) Widgets.Label(new Rect(nameW+j*cellW,y+5,cellW,rowH-5),cells[j]);
            }
            Widgets.EndScrollView();
        }
    }
}
