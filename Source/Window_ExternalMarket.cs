using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public sealed class Window_ExternalMarket : Window
    {
        private readonly Map map;
        private Vector2 scroll;
        private bool showUnavailable;
        public Window_ExternalMarket(Map map)
        {
            this.map = map;
            doCloseX = true; draggable = true; absorbInputAroundWindow = false;
        }
        public override Vector2 InitialSize => new Vector2(870f, 600f);
        public override void DoWindowContents(Rect rect)
        {
            var market = GameComponent_Market.Instance;
            if (market == null || map == null || !Find.Maps.Contains(map)) { Close(); return; }
            var snapshot = market.ExternalInterest(map);
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, 0, rect.width, 32), "PP_ExternalTitle".Translate());
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0, 36, rect.width, 30), "PP_ExternalSummary".Translate(
                snapshot.turnover.ToString("0"), (snapshot.extraChance * 100f).ToString("0.0")));
            var today = market.CurrentDemand(map).Where(r => r.scope == "").ToList();
            Widgets.Label(new Rect(0, 65, rect.width, 28), "PP_ExternalActual".Translate(
                today.Sum(r => r.externalImportSilver), today.Sum(r => r.externalExportSilver)));
            Widgets.Label(new Rect(0, 94, rect.width, 56), "PP_ExternalHint".Translate());
            Widgets.CheckboxLabeled(new Rect(0, 150, 390, 26), "PP_ExternalShowAll".Translate(), ref showUnavailable);
            Widgets.CheckboxLabeled(new Rect(0, 182, 390, 26), "PP_ExternalAuto".Translate(), ref market.autonomousExternalTrades);
            if (!ExternalQuote.Available) Widgets.Label(new Rect(400, 182, rect.width - 400, 36), "PP_ExternalQuoteUnavailable".Translate());
            if (!CaravanInterestPatch.Available || !CaravanArrivalPatch.Available)
                Widgets.Label(new Rect(400, 150, rect.width - 400, 38), "PP_ExternalInactive".Translate());
            var rows = snapshot.traders.Where(t => showUnavailable || t.factions > 0)
                .OrderByDescending(t => t.factions > 0).ThenByDescending(t => t.weight).ThenBy(t => t.kind.defName).ToList();
            float name = (rect.width - 18) * .34f, w = (rect.width - 18 - name) / 4f;
            string[] headings = {"PP_ExternalImport", "PP_ExternalExport", "PP_ExternalWeight", "PP_ExternalFactions"};
            for (int j = 0; j < headings.Length; j++) Widgets.Label(new Rect(name + j*w, 220, w, 42), headings[j].Translate());
            Rect outRect = new Rect(0, 264, rect.width, rect.height - 264);
            Widgets.BeginScrollView(outRect, ref scroll, new Rect(0, 0, rect.width - 18, Mathf.Max(1f, rows.Count * 32f)));
            for (int i = 0; i < rows.Count; i++)
            {
                TraderInterest t = rows[i]; float y = i * 32f;
                if (i % 2 == 0) Widgets.DrawAltRect(new Rect(0, y, rect.width - 18, 32));
                Widgets.Label(new Rect(0, y, name, 32), (t.kind.label ?? t.kind.defName).Truncate(name));
                TooltipHandler.TipRegion(new Rect(0, y, name, 32), t.kind.defName);
                string[] cells = { t.known ? t.imports.ToString("0") : "—", t.known ? t.exports.ToString("0") : "—",
                    t.factions > 0 ? t.weight.ToString("0.00") + "×" : "—", t.factions.ToString() };
                for (int j = 0; j < cells.Length; j++) Widgets.Label(new Rect(name+j*w, y, w, 32), cells[j]);
                if (t.topImport != null) TooltipHandler.TipRegion(new Rect(name, y, w, 32), "PP_ExternalTop".Translate(t.topImport.LabelCap));
                if (t.topExport != null) TooltipHandler.TipRegion(new Rect(name+w, y, w, 32), "PP_ExternalTop".Translate(t.topExport.LabelCap));
            }
            Widgets.EndScrollView();
        }
    }
}
