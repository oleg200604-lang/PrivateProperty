using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // Local observed flows; the bank's claims are explicitly global.
    internal sealed class Window_Finances : Window
    {
        private readonly Map map;
        private Vector2 scroll;
        private int days = 7;
        private long nextRefresh;
        private List<BusinessCashRow> rows = new List<BusinessCashRow>();
        private List<CashFlowDay> history = new List<CashFlowDay>();
        public Window_Finances(Map map)
        {
            this.map = map;
            doCloseX = true; draggable = true; absorbInputAroundWindow = false;
        }
        public override Vector2 InitialSize => new Vector2(1020f, 580f);

        private void Refresh()
        {
            int today = Find.TickManager.TicksGame / GenDate.TicksPerDay;
            history = GameComponent_Market.Instance.DemandHistory(map)
                .Where(d => d.day > today - days && d.day <= today && d.cashFlow != null).Select(d => d.cashFlow).ToList();
            var totals = new Dictionary<(int, int), BusinessCashRow>();
            foreach (var day in history.AsEnumerable().Reverse())
                foreach (var row in day.businesses)
                {
                    var key = (row.areaId, row.ownerId);
                    if (!totals.TryGetValue(key, out var aggregate))
                        totals[key] = aggregate = new BusinessCashRow { areaId = row.areaId, ownerId = row.ownerId };
                    aggregate.name = row.name; aggregate.owner = row.owner; aggregate.Add(row);
                }
            // Current enterprises with no transactions are shown as zero, not silently hidden.
            foreach (var area in MapComponent_Properties.Of(map)?.properties ?? new List<PropertyArea>())
            {
                if (area.type != PrivateZoneType.Shop && area.type != PrivateZoneType.Workshop && area.type != PrivateZoneType.Service &&
                    area.type != PrivateZoneType.Public) continue;
                int ownerId = area.Owner?.thingIDNumber ?? -1;
                var key = (area.id, ownerId);
                if (!totals.TryGetValue(key, out var aggregate))
                    totals[key] = aggregate = new BusinessCashRow { areaId = area.id, ownerId = ownerId };
                aggregate.name = area.label;
                aggregate.owner = area.Owner?.LabelShortCap.ToString() ?? "PP_AssetColony".Translate().ToString();
            }
            rows = totals.Values.OrderByDescending(x => x.Net).ThenBy(x => x.name).ThenBy(x => x.areaId).ToList();
        }

        public override void DoWindowContents(Rect r)
        {
            var bank = GameComponent_Bank.Instance;
            var market = GameComponent_Market.Instance;
            var payroll = GameComponent_PublicPayroll.Instance;
            if (map == null || !Find.Maps.Contains(map) || bank == null || market == null) { Close(); return; }
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, 0, r.width - 44, 30), "PP_FinanceTitle".Translate());
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(new Rect(r.width - 340, 32, 160, 30), "PP_FinancePeriod".Translate(7)))
            { days = 7; nextRefresh = 0; scroll = Vector2.zero; }
            if (Widgets.ButtonText(new Rect(r.width - 175, 32, 160, 30), "PP_FinancePeriod".Translate(30)))
            { days = 30; nextRefresh = 0; scroll = Vector2.zero; }
            Widgets.Label(new Rect(0, 34, r.width - 350, 28), "PP_FinancePeriodActive".Translate(days));
            long now = Stopwatch.GetTimestamp();
            if (now >= nextRefresh) { Refresh(); nextRefresh = now + Stopwatch.Frequency; }

            Widgets.Label(new Rect(0, 68, r.width, 26), "PP_FinanceBank".Translate(bank.ColonySilver,
                TransactionBudget.Available(null), bank.TotalClaims(ThingDefOf.Silver) - bank.ColonySilver, BankUtility.PhysicalCount(ThingDefOf.Silver)));
            Widgets.Label(new Rect(0, 96, r.width, 26), "PP_FinanceTrade".Translate(
                history.Sum(d => d.retail), history.Sum(d => d.wholesale), history.Sum(d => d.imports), history.Sum(d => d.exports), history.Sum(d => d.admission)));
            Widgets.Label(new Rect(0, 124, r.width, 26), "PP_FinanceWages".Translate(
                history.Sum(d => d.privateWages), history.Sum(d => d.publicWages), history.Sum(d => (long)d.unpaidPublicHours)));
            if (payroll != null)
            {
                bool enabled = payroll.enabled;
                Widgets.CheckboxLabeled(new Rect(0, 154, 315, 28), "PP_PublicPayroll".Translate(), ref enabled);
                if (enabled != payroll.enabled) payroll.SetEnabled(enabled);
                Widgets.Label(new Rect(325, 154, 135, 28), "PP_PublicWageRate".Translate(payroll.hourlyWage));
                if (Widgets.ButtonText(new Rect(462, 154, 30, 26), "−")) payroll.hourlyWage = Math.Max(1, payroll.hourlyWage - 1);
                if (Widgets.ButtonText(new Rect(496, 154, 30, 26), "+")) payroll.hourlyWage = Math.Min(10, payroll.hourlyWage + 1);
                Widgets.Label(new Rect(540, 154, 220, 28), "PP_PublicReserve".Translate(payroll.treasuryReserve));
                if (Widgets.ButtonText(new Rect(768, 154, 46, 26), "−25")) payroll.treasuryReserve = Math.Max(0, payroll.treasuryReserve - 25);
                if (Widgets.ButtonText(new Rect(818, 154, 46, 26), "+25")) payroll.treasuryReserve = Math.Min(1000000, payroll.treasuryReserve + 25);
                TooltipHandler.TipRegion(new Rect(0, 154, r.width, 30), "PP_PublicPayrollTip".Translate());
            }
            Widgets.Label(new Rect(0, 187, r.width, 24), "PP_WageMarketRate".Translate(
                (GameComponent_Labor.Instance?.marketWage ?? GameComponent_Labor.BaseWage).ToString("0.0")));
            Widgets.Label(new Rect(0, 213, r.width, 42), "PP_FinanceHint".Translate(history.Count));
            float top = 259, width = r.width - 18, nameW = width * .27f, ownerW = width * .17f;
            float cellW = (width - nameW - ownerW) / 4f;
            var headings = new[] { "PP_FinanceRevenue", "PP_FinancePurchases", "PP_FinanceWageCost", "PP_FinanceNet" };
            Widgets.Label(new Rect(0, top, nameW, 34), "PP_PropertyTitle".Translate());
            Widgets.Label(new Rect(nameW, top, ownerW, 34), "PP_Owner".Translate());
            for (int j = 0; j < headings.Length; j++)
                Widgets.Label(new Rect(nameW + ownerW + j * cellW, top, cellW, 34), headings[j].Translate());
            Rect outer = new Rect(0, top + 36, r.width, r.height - top - 36);
            if (rows.Count == 0) { Widgets.Label(outer, "PP_FinanceEmpty".Translate()); return; }
            const float rowH = 36;
            Widgets.BeginScrollView(outer, ref scroll, new Rect(0, 0, width, rowH * rows.Count));
            for (int i = 0; i < rows.Count; i++)
            {
                var a = rows[i]; float y = i * rowH;
                if (i % 2 == 0) Widgets.DrawAltRect(new Rect(0, y, width, rowH));
                Rect label = new Rect(3, y + 3, nameW - 8, 30);
                Widgets.Label(label, (a.name ?? "").Truncate(label.width));
                TooltipHandler.TipRegion(label, "PP_FinanceDetails".Translate(a.retail, a.wholesale, a.export, a.procurement, a.imports, a.admission));
                Widgets.Label(new Rect(nameW, y + 3, ownerW - 4, 30), (a.owner ?? "").Truncate(ownerW - 4));
                long[] figures = { a.Income, a.procurement + a.imports, a.wages, a.Net };
                for (int j = 0; j < figures.Length; j++)
                {
                    Color previous = GUI.color;
                    if (j == 3 && a.Net != 0) GUI.color = a.Net > 0 ? new Color(.6f, 1f, .6f) : new Color(1f, .6f, .6f);
                    Widgets.Label(new Rect(nameW + ownerW + j * cellW, y + 3, cellW, 30), figures[j].ToString("N0"));
                    GUI.color = previous;
                }
            }
            Widgets.EndScrollView();
        }
    }
}
