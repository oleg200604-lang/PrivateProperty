using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // Decisions only: neither a new account nor a second payroll. Available silver is authoritative.
    internal static class EmploymentPolicy
    {
        internal const int ReviewDays = 3;
        internal const int MaxOffer = 24;
        internal const int HistoryDays = 7;

        internal sealed class CashSignal
        {
            public int days;
            public double netPerDay;
        }

        internal static bool IsBusiness(PropertyArea area) =>
            area?.map != null && area.Owner != null && AssetOwnership.ValidOwner(area.Owner) &&
            (area.type == PrivateZoneType.Shop || area.type == PrivateZoneType.Workshop || area.type == PrivateZoneType.Service ||
                (area.type == PrivateZoneType.Public && area.chargeAdmission));

        internal static List<PropertyArea> Businesses()
        {
            var result = new List<PropertyArea>();
            foreach (Map map in Find.Maps)
            {
                var comp = MapComponent_Properties.Of(map);
                if (comp != null) result.AddRange(comp.properties.Where(IsBusiness));
            }
            return result;
        }

        // Planned work can exceed eight hours; the minimum forecast also covers vanilla Anything work.
        internal static int ForecastHours(Pawn pawn, Contract contract = null)
        {
            if (pawn?.timetable == null) return Math.Min(24, Math.Max(8, Mathf.CeilToInt(contract?.recentDutyHours ?? 0f)));
            int explicitHours = 0;
            for (int h = 0; h < 24; h++)
                if (pawn.timetable.GetAssignment(h) == TimeAssignmentDefOf.Work) explicitHours++;
            return Math.Min(24, Math.Max(Math.Max(8, explicitHours), Mathf.CeilToInt(contract?.recentDutyHours ?? 0f)));
        }

        internal static long DailyPayroll(IEnumerable<PropertyArea> businesses, Pawn owner)
        {
            if (owner == null) return 0;
            return businesses.Where(a => a.Owner == owner).SelectMany(a => a.Employees)
                .Where(c => c?.pawn != null && !c.pawn.Dead)
                .Sum(c => (long)Math.Max(1, c.wagePerHour) * ForecastHours(c.pawn, c));
        }

        // A producer's estimates now reflect its own workforce. A sole proprietor uses the
        // market opportunity cost; this is an estimate, not the historical cash-flow ledger.
        internal static float EstimatedWage(PropertyArea area)
        {
            float market = GameComponent_Labor.Instance?.marketWage ?? GameComponent_Labor.BaseWage;
            if (area == null) return market;
            var workers = area.Employees.Where(c => c?.pawn != null && !c.pawn.Dead && c.wagePerHour > 0).ToList();
            return workers.Count == 0 ? market : (float)workers.Average(c => c.wagePerHour);
        }

        internal static double ReserveDays(Pawn owner) =>
            2d * Mathf.Clamp(EconomicBehavior.Factor(owner, EconomicFactor.Reserve), .5f, 3f);

        internal static bool CanAfford(Pawn owner, long proposedDailyPayroll, bool backed)
        {
            if (owner == null || !backed || proposedDailyPayroll < 0) return false;
            return TransactionBudget.Available(owner) >= Math.Ceiling(proposedDailyPayroll * ReserveDays(owner));
        }

        // Completed days only, keyed by plot AND current owner. Zero-cash days after the first observation count.
        // This is a cash signal, not accrual profit; stock purchases can make it temporarily negative.
        internal static CashSignal Signal(PropertyArea area)
        {
            var result = new CashSignal();
            var market = GameComponent_Market.Instance;
            if (market == null || !IsBusiness(area)) return result;
            int today = Find.TickManager.TicksGame / GenDate.TicksPerDay;
            int ownerId = area.Owner.thingIDNumber;
            var rows = market.DemandHistory(area.map)
                .Where(d => d.day < today && d.day >= today - HistoryDays)
                .SelectMany(d => (d.cashFlow?.businesses ?? new List<BusinessCashRow>())
                    .Where(r => r.areaId == area.id && r.ownerId == ownerId)
                    .Select(r => (day: d.day, net: (double)r.Net))).ToList();
            if (rows.Count == 0) return result;
            result.days = Math.Min(HistoryDays, today - rows.Min(r => r.day));
            result.netPerDay = rows.Sum(r => r.net) / Math.Max(1, result.days);
            return result;
        }

        internal static int Offer(PropertyArea area, float marketWage, CashSignal signal = null)
        {
            if (!IsBusiness(area)) return 0;
            signal = signal ?? Signal(area);
            long available = TransactionBudget.Available(area.Owner);
            float wealth = 1f + Mathf.Min(.4f, available / 10000f);
            float owner = Mathf.Clamp(EconomicBehavior.Factor(area.Owner, EconomicFactor.Wage), .5f, 2f);
            float pressure = Mathf.Clamp01(area.recruitmentPressure);
            float bonus = 0f;
            if (signal.days >= 3 && signal.netPerDay > 0)
            {
                float generosity = Mathf.Clamp(EconomicBehavior.Factor(area.Owner, EconomicFactor.Generosity), 0f, 2f);
                float pace = (float)(signal.netPerDay / Math.Max(8f, marketWage * 8f * (area.Employees.Count + 1)));
                bonus = marketWage * Mathf.Min(.35f, .20f * pace * generosity);
            }
            // Pressure is local to this employer, not an unconditional colony-wide wage spiral.
            return Mathf.Clamp(Mathf.RoundToInt(marketWage * wealth * owner + marketWage * .55f * pressure + bonus), 1, MaxOffer);
        }

        internal static bool Review(PropertyArea area, List<PropertyArea> businesses, bool backed)
        {
            if (!backed || !IsBusiness(area) || !area.autoHire || area.Employees.Count == 0) return false;
            var labor = GameComponent_Labor.Instance;
            if (labor == null) return false;
            int now = Find.TickManager.TicksGame;
            var signal = Signal(area);
            long available = TransactionBudget.Available(area.Owner);
            long payroll = DailyPayroll(businesses, area.Owner);
            bool stress = available < payroll || (signal.days >= 3 && signal.netPerDay < 0 && available < payroll * ReserveDays(area.Owner));
            area.payrollStressDays = stress ? Math.Min(30, area.payrollStressDays + 1) : 0;
            int offer = Offer(area, labor.marketWage, signal);
            bool changed = false;
            // Help unhappy workers first, but recalculate the shared owner-wide forecast after each change.
            foreach (Contract c in area.Employees.OrderBy(c => c.loyalty).ThenBy(c => c.pawn.thingIDNumber))
            {
                if (c.pawn == null || c.pawn.Dead || c.unpaidHours > 0 ||
                    now - Math.Max(c.hiredTick, c.lastWageChangeTick) < ReviewDays * GenDate.TicksPerDay) continue;
                int hours = ForecastHours(c.pawn, c);
                bool retention = c.observedHours >= 8 && c.loyalty < -15f && EmploymentRelations.WageRatio(c) < .95f;
                int target = offer;
                if (retention)
                {
                    // A dissatisfied employee can get a modest retention premium. Greedy owners still have a lower anchor.
                    float generosity = Mathf.Clamp(EconomicBehavior.Factor(area.Owner, EconomicFactor.Generosity), 0f, 2f);
                    if (generosity >= .75f) target = Math.Max(target, Math.Min(MaxOffer, c.wagePerHour + 1));
                }
                int delta = 0;
                if (target > c.wagePerHour && c.wagePerHour < MaxOffer && area.payrollStressDays == 0 &&
                    CanAfford(area.Owner, payroll + hours, backed)) delta = 1;
                // Do not cut wages because a single shipment was bought or a profitable day was missed.
                bool stillStressed = available < payroll || (signal.days >= 3 && signal.netPerDay < 0 && available < payroll * ReserveDays(area.Owner));
                if (area.payrollStressDays >= 3 && stillStressed && c.wagePerHour > 1 &&
                    (c.wagePerHour > offer || available < payroll)) delta = -1;
                if (delta == 0) continue;
                c.wagePerHour += delta;
                c.lastWageChangeTick = now;
                c.lastWageDelta = delta;
                payroll += (long)delta * hours;
                if (delta < 0)
                    c.loyalty = Mathf.Clamp(c.loyalty - 8f * Mathf.Clamp(EconomicBehavior.Factor(c.pawn, EconomicFactor.WageSensitivity), .5f, 2f), -100f, 100f);
                changed = true;
            }
            return changed;
        }
    }
}
