using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public sealed class Window_Demand : Window
    {
        private readonly Map map;
        private readonly string initialScope;
        private string scope;
        private int dayOffset;
        private Vector2 scroll;
        public Window_Demand(Map map, string store = null)
        {
            this.map = map;
            initialScope = store == null ? "" : "S:" + store;
            scope = initialScope;
            doCloseX = true; draggable = true; absorbInputAroundWindow = false;
        }
        public override Vector2 InitialSize => new Vector2(1260f, 600f);
        private string ScopeLabel(string key)
        {
            if (key == "") return "PP_DemandColony".Translate();
            if (key.StartsWith("S:"))
            {
                var store = StorageRoles.FindByKey(key.Substring(2));
                return "PP_DemandShop".Translate(key.Substring(2), store == null ? "-" : new ShopStore(store).Owner?.LabelShort.ToString() ?? "PP_DemandColony".Translate().ToString());
            }
            var area = MapComponent_Properties.Of(map)?.properties.FirstOrDefault(a => "W:" + a.id == key);
            return "PP_DemandWorkshop".Translate(area?.label ?? key);
        }
        public override void DoWindowContents(Rect rect)
        {
            var market = GameComponent_Market.Instance;
            if (market == null || map == null) { Close(); return; }
            var days = market.DemandHistory(map).ToList();
            var d = days.FirstOrDefault(x => x.day == Find.TickManager.TicksGame / GenDate.TicksPerDay - dayOffset);
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, 0, rect.width, 32), "PP_DemandTitle".Translate());
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(new Rect(0, 36, 270, 30), ScopeLabel(scope)))
            {
                var scopes = days.SelectMany(x => x.rows).Select(r => r.scope).Concat(new[] { "", initialScope }).Distinct().OrderBy(x => x);
                Find.WindowStack.Add(new FloatMenu(scopes.Select(k => new FloatMenuOption(ScopeLabel(k), () => { scope = k; scroll = Vector2.zero; })).ToList()));
            }
            if (Widgets.ButtonText(new Rect(280, 36, 45, 30), "−")) dayOffset = Mathf.Min(GameComponent_Market.DemandHistoryDays - 1, dayOffset + 1);
            Widgets.Label(new Rect(335, 40, 160, 30), "PP_DemandDay".Translate(dayOffset));
            if (Widgets.ButtonText(new Rect(500, 36, 45, 30), "+")) dayOffset = Mathf.Max(0, dayOffset - 1);
            if (Widgets.ButtonText(new Rect(560, 36, 245, 30), "PP_ExternalTitle".Translate()))
                Find.WindowStack.Add(new Window_ExternalMarket(map));
            Widgets.Label(new Rect(0, 74, rect.width, 46), "PP_DemandHint".Translate());
            if (d == null) { Widgets.Label(new Rect(0, 125, rect.width, 30), "PP_DemandEmpty".Translate()); return; }
            var rows = d.rows.Where(r => r.scope == scope).OrderBy(r => r.def?.label ?? r.category).ToList();
            const float nameWidth = 160f;
            float w = (rect.width - 18 - nameWidth) / 13f;
            string[] headings = { "PP_DemandUsed", "PP_DemandRetail", "PP_DemandWholesale", "PP_DemandInternal", "PP_DemandImported", "PP_DemandExported", "PP_DemandNeeded", "PP_DemandUnmet", "PP_DemandSolvent", "PP_DemandSupply", "PP_DemandOrders", "PP_DemandProcure", "PP_DemandIndex" };
            for (int j = 0; j < headings.Length; j++) Widgets.Label(new Rect(nameWidth + j*w, 124, w, 44), headings[j].Translate());
            Rect outRect = new Rect(0, 170, rect.width, rect.height - 170);
            Widgets.BeginScrollView(outRect, ref scroll, new Rect(0, 0, rect.width - 18, rows.Count * 32f));
            for (int i = 0; i < rows.Count; i++)
            {
                DemandRow r = rows[i]; float y = i * 32f;
                if (i % 2 == 0) Widgets.DrawAltRect(new Rect(0, y, rect.width - 18, 32));
                string label = r.def?.label ?? (r.category == "Food" ? "PP_DemandFood".Translate().ToString() : r.category == "Drug" ? "PP_DemandDrug".Translate().ToString() : "PP_DemandApparel".Translate().ToString());
                Widgets.Label(new Rect(0, y, nameWidth, 32), label.Truncate(nameWidth));
                if (r.preferenceCount > 0)
                    TooltipHandler.TipRegion(new Rect(0, y, nameWidth, 32), "PP_DemandPreference".Translate(
                        (r.coldWish / r.preferenceCount).ToString("0.0"), (r.heatWish / r.preferenceCount).ToString("0.0"),
                        r.preferredStuff?.label ?? "—"));
                string[] values = { r.consumed.ToString(), r.retail.ToString(), r.wholesale.ToString(), r.internalMoved.ToString(), r.externalImported.ToString(), r.externalExported.ToString(), r.needed.ToString("0.#"),
                    r.unmet.ToString("0.#"), r.solvent.ToString("0.#"), (r.publicStock + r.retailStock + Mathf.Max(0, r.exportStock-r.reservedExport)).ToString("0.#"),
                    r.ordered.ToString("0.#"), r.procurement.ToString("0.#") + "/" + r.procurementSolvent.ToString("0.#"), r.priceIndex.ToString("0.00") };
                for (int j = 0; j < values.Length; j++) Widgets.Label(new Rect(nameWidth + j*w, y, w, 32), values[j]);
                TooltipHandler.TipRegion(new Rect(nameWidth + 4*w, y, w, 32), "PP_ExternalMoney".Translate(r.externalImportSilver));
                TooltipHandler.TipRegion(new Rect(nameWidth + 5*w, y, w, 32), "PP_ExternalMoney".Translate(r.externalExportSilver));
            }
            Widgets.EndScrollView();
        }
    }
}
