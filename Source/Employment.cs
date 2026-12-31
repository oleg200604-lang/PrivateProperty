using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    /// <summary>Трудовий контракт: працівник власності, погодинна ставка, борг із зарплати.</summary>
    public class Contract : IExposable
    {
        public Pawn pawn;
        public int wagePerHour;
        public int unpaidHours;
        public int hiredTick;
        public float loyalty;
        public int observedHours;
        public int lastWageChangeTick = -1;
        public int lastWageDelta;
        public int lastWorkSampleTick = -1;
        public int workCreditTicks;
        public int sampledDutyTicks;
        public float recentDutyHours;

        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref wagePerHour, "wagePerHour");
            Scribe_Values.Look(ref unpaidHours, "unpaidHours");
            Scribe_Values.Look(ref hiredTick, "hiredTick");
            Scribe_Values.Look(ref loyalty, "loyalty", 0f);
            Scribe_Values.Look(ref observedHours, "observedHours", 0);
            Scribe_Values.Look(ref lastWageChangeTick, "lastWageChangeTickV35", -1);
            Scribe_Values.Look(ref lastWageDelta, "lastWageDeltaV35", 0);
            Scribe_Values.Look(ref lastWorkSampleTick, "lastWorkSampleTickV35", -1);
            Scribe_Values.Look(ref workCreditTicks, "workCreditTicksV35", 0);
            Scribe_Values.Look(ref sampledDutyTicks, "sampledDutyTicksV35", 0);
            Scribe_Values.Look(ref recentDutyHours, "recentDutyHoursV35", 0f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                workCreditTicks = Mathf.Clamp(workCreditTicks, 0, GenDate.TicksPerHour * 2 - 1);
                sampledDutyTicks = Mathf.Clamp(sampledDutyTicks, 0, GenDate.TicksPerDay);
                recentDutyHours = float.IsNaN(recentDutyHours) ? 0f : Mathf.Clamp(recentDutyHours, 0f, 24f);
            }
        }
    }

    /// <summary>
    /// Ринок праці: загальна ставка за годину. Дорожчає, коли роботодавці не можуть найняти (ставки замалі),
    /// дешевшає, коли звільняють через брак роботи, і повільно тягнеться до базової.
    /// </summary>
    public class GameComponent_Labor : GameComponent
    {
        public const float BaseWage = 2f;
        public float marketWage = BaseWage;
        private int failedHires;
        private int layoffs;
        // Last real recruitment round, not persisted and never used for decisions.
        private sealed class RecruitmentTrace
        {
            internal Pawn owner;
            internal int tick;
            internal string shortlist, outcome;
        }
        private readonly Dictionary<PropertyArea, RecruitmentTrace> recruitmentTrace = new Dictionary<PropertyArea, RecruitmentTrace>();

        internal void PruneRecruitmentTrace(IEnumerable<PropertyArea> live)
        {
            var set = new HashSet<PropertyArea>(live);
            foreach (var old in recruitmentTrace.Keys.Where(a => !set.Contains(a)).ToList()) recruitmentTrace.Remove(old);
        }
        internal void RecordShortlist(PropertyArea area, string shortlist)
        {
            recruitmentTrace[area] = new RecruitmentTrace { owner = area.Owner, tick = Find.TickManager.TicksGame,
                shortlist = shortlist, outcome = "PP_HireTraceNotMatched".Translate().ToString() };
        }
        internal void RecordHire(PropertyArea area, string outcome)
        {
            if (recruitmentTrace.TryGetValue(area, out var trace)) trace.outcome = outcome;
        }
        internal string LastRecruitment(PropertyArea area)
        {
            if (!recruitmentTrace.TryGetValue(area, out var t) || t.owner != area.Owner) return "";
            return "\n  " + "PP_HireTrace".Translate(t.tick, t.outcome).ToString() + t.shortlist;
        }

        public GameComponent_Labor(Game game) { }

        public static GameComponent_Labor Instance => Current.Game?.GetComponent<GameComponent_Labor>();

        public void NoteFailedHire() { failedHires++; }
        public void NoteLayoff() { layoffs++; }

        public void DailyUpdate()
        {
            if (failedHires > 0) marketWage *= 1.05f;
            if (layoffs > 0) marketWage *= 0.97f;
            marketWage += (BaseWage - marketWage) * 0.03f;
            marketWage = Mathf.Clamp(marketWage, 1f, 8f);
            failedHires = 0;
            layoffs = 0;
        }

        /// <summary>Скільки срібла за годину пропонує цей роботодавець: ринкова ставка, трохи вища для заможних.</summary>
        public int OfferFor(PropertyArea area) => EmploymentPolicy.Offer(area, marketWage);

        public override void ExposeData()
        {
            Scribe_Values.Look(ref marketWage, "marketWage", BaseWage);
            Scribe_Values.Look(ref failedHires, "failedHires");
            Scribe_Values.Look(ref layoffs, "layoffs");
        }
    }

    public static class EmploymentUtility
    {
        public const int QuitAfterUnpaidHours = 24;   // ~3 робочі доби без зарплати
        public const int MaxEmployeesLimit = 5;       // стеля штату у вікні власності
        public const float HireBacklog = 2f;          // черга роботи, від якої потрібні люди
        public const float HireBusy = 0.7f;           // працівники зайняті понад 70% — потрібні ще
        public const float FireBusy = 0.2f;           // зайняті менше 20% і черги немає — зайві

        public static PropertyArea EmployerAreaOf(Pawn pawn)
        {
            if (pawn == null || pawn.Faction != Faction.OfPlayer) return null;
            foreach (Map map in Find.Maps)
            {
                MapComponent_Properties comp = MapComponent_Properties.Of(map);
                if (comp == null) continue;
                foreach (PropertyArea a in comp.properties)
                    if (a.IsEmployee(pawn)) return a;
            }
            return null;
        }

        /// <summary>Робоча година за розкладом: саме за такі години роботодавець платить.</summary>
        public static bool OnDuty(Pawn p, PropertyArea area)
        {
            if (p == null || !p.Spawned || p.Map != area.map || p.Downed || !p.Awake() || p.timetable == null) return false;
            // A scheduled shift is paid even when the employer temporarily has no task.
            if (p.timetable.CurrentAssignment == TimeAssignmentDefOf.Work) return true;
            // Ordinary vanilla Anything schedules are eligible for actual employer work as well.
            Job job = p.CurJob;
            if (job?.def == null) return false;
            // Direct contract delivery and output hauling are real employer work
            // even when a mod-created job has no vanilla workGiverDef.
            string name = job.def.defName;
            if (job.workGiverDef == null)
                return (name == "PP_DeliverOrder" || name == "PP_ResumeDelivery" ||
                    name == "PP_ResumeCarriedDelivery" || name == "HaulToCell") &&
                    EmployerTarget(p, area, job.targetB);
            return EmployerTarget(p, area, job.targetA) || EmployerTarget(p, area, job.targetB) || EmployerTarget(p, area, job.targetC);
        }

        private static bool EmployerTarget(Pawn p, PropertyArea area, LocalTargetInfo target)
        {
            if (!target.IsValid) return false;
            if (target.Thing != null && (!target.Thing.Spawned || target.Thing.Map != p.Map)) return false;
            IntVec3 cell = target.Cell;
            return cell.InBounds(p.Map) && PrivateZoneUtility.GetAt(cell, p.Map) == area;
        }

        private static void SampleDuty(PropertyArea area)
        {
            int now = Find.TickManager.TicksGame;
            foreach (Contract c in area.Employees)
            {
                int start = Math.Max(c.hiredTick, c.lastWorkSampleTick);
                int elapsed = c.lastWorkSampleTick < 0 ? 0 : Math.Min(250, Math.Max(0, now - start));
                c.lastWorkSampleTick = now;
                if (elapsed > 0 && OnDuty(c.pawn, area))
                {
                    c.workCreditTicks = Math.Min(GenDate.TicksPerHour * 2 - 1, c.workCreditTicks + elapsed);
                    c.sampledDutyTicks = Math.Min(GenDate.TicksPerDay, c.sampledDutyTicks + elapsed);
                }
            }
        }

        public static bool IsCandidate(Pawn p, PropertyArea area, bool allowEmployed = false)
        {
            if (p == null || p.Dead || p.Downed || !p.Spawned || p.Faction != Faction.OfPlayer) return false;
            if (!p.RaceProps.Humanlike || p.IsPrisoner || p.IsSlaveOfColony || p == area.Owner || area.IsResident(p)) return false;
            if (p.ageTracker == null || p.ageTracker.AgeBiologicalYears < 18) return false;
            if (p.workSettings == null || !p.workSettings.EverWork) return false;
            return allowEmployed || EmployerAreaOf(p) == null;
        }

        /// <summary>Мінімальна ставка, за яку колоніст погодиться: ринкова + надбавка за найкращий навик.</summary>
        public static float Reservation(Pawn p)
        {
            int best = p.skills != null && p.skills.skills.Count > 0 ? p.skills.skills.Max(s => s.Level) : 0;
            GameComponent_Labor labor = GameComponent_Labor.Instance;
            return ((labor != null ? labor.marketWage : GameComponent_Labor.BaseWage) * 0.8f + 0.05f * best) * Mathf.Clamp(EconomicBehavior.Factor(p, EconomicFactor.WageSensitivity), .5f, 2f);
        }

        private static float Reservation(Pawn p, PropertyArea area)
        {
            float former = GameComponent_Reputation.Instance?.FormerLoyalty(p, area.Owner) ?? 0f;
            return Reservation(p) * (1f + Mathf.Clamp(-former / 100f, 0f, 1f) * .35f);
        }

        // ---------- Метрики навантаження ----------

        /// <summary>
        /// Черга роботи у власності: верстати з активними замовленнями, що простоюють, речі, не складені на склад,
        /// і напівпорожня вітрина за наявності чого виставити.
        /// </summary>
        public static float SampleBacklog(PropertyArea area)
        {
            Map map = area.map;
            if (map == null) return 0f;

            var usedTargets = new HashSet<Thing>();
            foreach (Pawn p in map.mapPawns.FreeColonistsSpawned)
            {
                Thing t = p.CurJob?.targetA.Thing;
                if (t != null) usedTargets.Add(t);
            }

            int idleBenches = 0, loose = 0;
            var seen = new HashSet<Thing>();
            foreach (IntVec3 c in area.cells)
            {
                if (!c.InBounds(map)) continue;
                List<Thing> things = map.thingGrid.ThingsListAt(c);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t is Building_WorkTable bench)
                    {
                        if (seen.Add(bench) && bench.BillStack != null && bench.BillStack.AnyShouldDoNow && !usedTargets.Contains(bench))
                            idleBenches++;
                    }
                    else if (t.def.category == ThingCategory.Item && t.def.EverHaulable
                             && !t.IsInAnyStorage() && !t.IsForbidden(Faction.OfPlayer))
                        loose++;
                }
            }

            float restock = 0f;
            if (loose > 0)
                foreach (ISlotGroupParent store in StorageRoles.StoresWithRole(map, StorageRole.Shop))
                {
                    SlotGroup g = store.GetSlotGroup();
                    if (g == null || g.CellsList.Count == 0 || PrivateZoneUtility.GetAt(g.CellsList[0], map) != area) continue;
                    int filled = g.CellsList.Count(c => map.thingGrid.ThingsListAt(c).Any(t => t.def.category == ThingCategory.Item));
                    if (filled < g.CellsList.Count * 0.25f) restock += 2f;
                }

            return idleBenches * 2f + Math.Min(loose, 20) * 0.25f + restock + RawSupply.Backlog(area);
        }

        // ---------- Цикл роботодавця ----------

        /// <summary>Викликається раз на 250 тіків для кожної власності. true, якщо змінились контракти.</summary>
        public static bool Tick(PropertyArea area, bool hourly)
        {
            Pawn owner = area.Owner;
            bool removed = area.Employees.RemoveAll(c => c == null || c.pawn == null || c.pawn.Dead || c.pawn.Destroyed ||
                c.pawn.Faction != Faction.OfPlayer || c.pawn.IsPrisoner || c.pawn.IsSlaveOfColony) > 0;
            if (owner == null || owner.Dead || area.map == null) return removed;
            if (area.type == PrivateZoneType.Residence ||
                (area.type == PrivateZoneType.Public && !area.chargeAdmission))
            {
                if (area.Employees.Count > 0) { EndAll(area); return true; }
                return removed;
            } // житло працівників не наймає
            if (area.maxEmployees <= 0 && area.Employees.Count == 0) return false;

            area.backlogEma = Mathf.Lerp(area.backlogEma, SampleBacklog(area), 0.006f);

            bool changed = removed;
            SampleDuty(area);
            if (hourly) changed |= PayHour(area);
            return changed;
        }

        private static bool PayHour(PropertyArea area)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            Pawn owner = area.Owner;
            if (bank == null) return false;

            bool changed = false;
            foreach (Contract c in area.Employees.ToList())
            {
                // A new contract cannot be paid at the same hour boundary as an old contract.
                if (c.hiredTick >= Find.TickManager.TicksGame || c.workCreditTicks < GenDate.TicksPerHour ||
                    c.wagePerHour <= 0) continue;
                c.workCreditTicks -= GenDate.TicksPerHour; // one observed hour, one attempted transfer
                if (bank.TryTransfer(owner, c.pawn, ThingDefOf.Silver, c.wagePerHour))
                {
                    GameComponent_Market.Instance?.ObservePrivateWage(area, c.wagePerHour);
                    c.unpaidHours = 0;
                    EmploymentRelations.Observe(area, c, true);
                    if (EmploymentRelations.WantsQuit(c)) { Fire(area, c, "PP_EmployeeQuitLowWage"); changed = true; }
                    continue;
                }
                c.unpaidHours++;
                EmploymentRelations.Observe(area, c, false);
                if (c.unpaidHours >= QuitAfterUnpaidHours)
                {
                    Fire(area, c, "PP_EmployeeFiredUnpaid");
                    changed = true;
                }
            }
            return changed;
        }

        private static bool DailyPrepare(PropertyArea area)
        {
            if (!area.autoHire) return false;
            var labor = GameComponent_Labor.Instance;
            int now = Find.TickManager.TicksGame;
            bool changed = false;
            int limit = Math.Max(0, Math.Min(MaxEmployeesLimit, area.maxEmployees));
            while (area.Employees.Count > limit)
            {
                Fire(area, area.Employees[area.Employees.Count - 1], "PP_EmployeeFiredIdle");
                labor?.NoteLayoff();
                changed = true;
            }
            if (area.Employees.Count > 0 && area.busyEma <= FireBusy && area.backlogEma < 1f &&
                RecruitmentPlan.Build(area).Count == 0)
            {
                Contract last = area.Employees[area.Employees.Count - 1];
                if (now - last.hiredTick >= GenDate.TicksPerDay * 2)
                {
                    Fire(area, last, "PP_EmployeeFiredIdle");
                    labor?.NoteLayoff();
                    changed = true;
                }
            }
            return changed;
        }

        private static bool Vacancy(PropertyArea area, RecruitmentPlan plan) =>
            HiringCapacity.Vacancy(area.autoHire, area.Employees.Count,
                Math.Max(0, Math.Min(MaxEmployeesLimit, area.maxEmployees)), plan.Count, plan.Covered());

        internal static bool RecruitmentDue(int now) => now % (GenDate.TicksPerHour * 2) == 0;

        private sealed class HireOffer
        {
            internal PropertyArea area;
            internal Pawn pawn;
            internal int wage, business;
            internal double utility, merit;
            internal RecruitmentPlan.Assessment assessment;

            internal string Describe() => "PP_HireCandidateScore".Translate(pawn.LabelShort,
                assessment.fit.role, assessment.fit.skill.NullOrEmpty() ? "—" : assessment.fit.skill,
                assessment.fit.level < 0 ? "—" : assessment.fit.level.ToString("0.#"),
                assessment.fit.speed.ToString("0.00"), assessment.fit.passion.ToString("0.#"),
                wage, merit.ToString("0.00"), utility.ToString("0.00")).ToString();
        }

        private static double ApplicantMerit(PropertyArea area, Pawn pawn, int wage,
            RecruitmentPlan.Assessment assessment, float market)
        {
            double opinion = (area.Owner.relations?.OpinionOf(pawn) ?? 0) / 100d;
            double past = (GameComponent_Reputation.Instance?.FormerLoyalty(pawn, area.Owner) ?? 0f) / 100d;
            return HiringJudgment.EmployerMerit(assessment.marginal, wage, market,
                EconomicBehavior.Factor(area.Owner, EconomicFactor.Wage), opinion,
                EconomicBehavior.Factor(area.Owner, EconomicFactor.Social), past);
        }

        // All properties finish payroll first. Then everyone reviews wages; only then compare vacancies.
        // No order-of-map or order-of-plot preference for a worker's choice.
        public static void RunDaily()
        {
            var labor = GameComponent_Labor.Instance;
            if (labor == null) return;
            var businesses = EmploymentPolicy.Businesses();
            foreach (var area in businesses)
            {
                foreach (var c in area.Employees)
                {
                    float hours = c.sampledDutyTicks / (float)GenDate.TicksPerHour;
                    if (Find.TickManager.TicksGame - c.hiredTick >= GenDate.TicksPerDay)
                        c.recentDutyHours = Mathf.Max(hours, c.recentDutyHours * .8f);
                    c.sampledDutyTicks = 0;
                }
                DailyPrepare(area);
                if (area.Employees.Count == 0) area.payrollStressDays = 0;
            }
            // No money moves in this daily matching pass; take one backing snapshot.
            bool backed = BankUtility.Backed(ThingDefOf.Silver);
            foreach (var area in businesses.OrderBy(a => a.Owner.thingIDNumber).ThenBy(a => a.map.uniqueID).ThenBy(a => a.id))
                EmploymentPolicy.Review(area, businesses, backed);

        }

        // Two-hour recruitment, daily wage reviews and layoff policy remain separate.
        // Offers use one live plan per area and one common owner payroll reserve.
        internal static void RunRecruitment()
        {
            var labor = GameComponent_Labor.Instance;
            if (labor == null) return;
            var businesses = EmploymentPolicy.Businesses().OrderBy(a => a.map.uniqueID).ThenBy(a => a.id).ToList();
            var plans = businesses.ToDictionary(a => a, RecruitmentPlan.Build);
            labor.PruneRecruitmentTrace(businesses);
            bool backed = BankUtility.Backed(ThingDefOf.Silver);
            var activeOwners = new HashSet<Pawn>(plans.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key.Owner));
            var offers = new List<HireOffer>();
            var affordableVacancies = new HashSet<PropertyArea>();
            for (int business = 0; business < businesses.Count; business++)
            {
                var area = businesses[business];
                if (!Vacancy(area, plans[area]))
                {
                    area.recruitmentPressure = Mathf.Max(0f, area.recruitmentPressure - .0125f);
                    continue;
                }
                int baseOffer = labor.OfferFor(area);
                long payroll = EmploymentPolicy.DailyPayroll(businesses, area.Owner);
                // Current workers are part of the same owner-wide reserve; new offers cannot double-spend it.
                var candidates = area.map.mapPawns.FreeColonistsSpawned.Where(p => IsCandidate(p, area, true))
                    .Where(p => CanConsider(p, area)).Where(p => !activeOwners.Contains(p) && plans[area].Useful(p)).ToList();
                var viable = new List<HireOffer>();
                foreach (var pawn in candidates)
                {
                    // Whole-silver rounding often makes 2.1 silver reservation
                    // impossible at an integer 2 quote. Permit a modest, affordable
                    // local counteroffer, not a colony-wide forced wage increase.
                    int wage = Math.Max(baseOffer, Mathf.CeilToInt(Reservation(pawn, area)));
                    int premium = Math.Max(1, Mathf.CeilToInt(baseOffer * .25f *
                        Mathf.Clamp(EconomicBehavior.Factor(area.Owner, EconomicFactor.Generosity), .5f, 2f)));
                    if (wage > Math.Min(EmploymentPolicy.MaxOffer, baseOffer + premium))
                    {
                        if (EmploymentPolicy.CanAfford(area.Owner, payroll + (long)baseOffer *
                            EmploymentPolicy.ForecastHours(pawn, EmployerAreaOf(pawn)?.ContractOf(pawn)), backed))
                            affordableVacancies.Add(area);
                        continue;
                    }
                    if (!EmploymentPolicy.CanAfford(area.Owner, payroll + (long)wage * EmploymentPolicy.ForecastHours(pawn, EmployerAreaOf(pawn)?.ContractOf(pawn)), backed)) continue;
                    affordableVacancies.Add(area);
                    if (wage < Reservation(pawn, area) || !CanSwitch(pawn, area, wage)) continue;
                    var previous = EmployerAreaOf(pawn);
                    float minimum = Mathf.Max(1f, Reservation(pawn, area));
                    if (previous != null)
                    {
                        var old = previous.ContractOf(pawn);
                        if (old != null)
                            minimum = Mathf.Max(minimum, EmploymentRelations.OfferAppeal(pawn, previous, old.wagePerHour));
                    }
                    var assessment = plans[area].Evaluate(pawn);
                    if (assessment == null) continue;
                    viable.Add(new HireOffer { area = area, pawn = pawn, wage = wage, business = business,
                        assessment = assessment, merit = ApplicantMerit(area, pawn, wage, assessment, labor.marketWage),
                        utility = EmploymentRelations.OfferAppeal(pawn, area, wage) / minimum });
                }
                offers.AddRange(viable);
                labor.RecordShortlist(area, "\n  " + "PP_HireTraceCounts".Translate(candidates.Count, viable.Count).ToString() +
                    string.Concat(viable.OrderByDescending(o => o.merit).ThenBy(o => o.pawn.thingIDNumber)
                        .Take(3).Select(o => "\n    " + o.Describe())));
            }
            var hiredAreas = new HashSet<PropertyArea>();
            var moved = new HashSet<Pawn>();
            // Employers propose to their best remaining candidate. A worker
            // may decline in favour of a better actual offer; do not let the
            // applicant's wage sensitivity alone select the employer's recruit.
            // If shared payroll reserves prevent a matched hire, remove that
            // failed offer and rematch the remaining candidates this round.
            while (offers.Count > 0)
            {
                var matches = HiringJudgment.Match(offers, o => o.business, o => o.pawn.thingIDNumber,
                    o => o.merit, o => o.utility);
                if (matches.Count == 0) break;
                foreach (var o in matches.OrderByDescending(o => o.merit).ThenBy(o => o.business)
                    .ThenBy(o => o.pawn.thingIDNumber))
                {
                    offers.Remove(o);
                    if (hiredAreas.Contains(o.area) || moved.Contains(o.pawn) ||
                        !Vacancy(o.area, plans[o.area]) || !plans[o.area].Useful(o.pawn) || !IsCandidate(o.pawn, o.area, true) ||
                        o.wage < Reservation(o.pawn, o.area) || !CanSwitch(o.pawn, o.area, o.wage)) continue;
                    long payroll = EmploymentPolicy.DailyPayroll(businesses, o.area.Owner);
                    if (!EmploymentPolicy.CanAfford(o.area.Owner, payroll + (long)o.wage * EmploymentPolicy.ForecastHours(o.pawn, EmployerAreaOf(o.pawn)?.ContractOf(o.pawn)), backed))
                    {
                        labor.RecordHire(o.area, "PP_HireTraceBudgetChanged".Translate().ToString());
                        continue;
                    }
                    var assessment = plans[o.area].Evaluate(o.pawn);
                    if (assessment == null) continue;
                    o.assessment = assessment;
                    o.merit = ApplicantMerit(o.area, o.pawn, o.wage, assessment, labor.marketWage);
                    var previous = EmployerAreaOf(o.pawn);
                    float recentHours = 0f;
                    if (previous != null)
                    {
                        var old = previous.ContractOf(o.pawn);
                        if (old == null) continue;
                        recentHours = old.recentDutyHours;
                        Fire(previous, old, "PP_EmployeeSwitch");
                    }
                    int now = Find.TickManager.TicksGame;
                    o.area.Employees.Add(new Contract { pawn = o.pawn, wagePerHour = o.wage, hiredTick = now,
                        lastWorkSampleTick = now, recentDutyHours = recentHours, loyalty = GameComponent_Reputation.Instance?.FormerLoyalty(o.pawn, o.area.Owner) ?? 0f });
                    o.area.map?.reachability.ClearCache();
                    o.area.busyEma = .5f;
                    hiredAreas.Add(o.area);
                    moved.Add(o.pawn);
                    labor.RecordHire(o.area, "PP_HireTraceSelected".Translate(o.Describe()).ToString());
                    Messages.Message("PP_EmployeeHired".Translate(o.area.Owner.LabelShort, o.pawn.LabelShort, o.wage),
                        new LookTargets(o.pawn), MessageTypeDefOf.PositiveEvent, false);
                }
                offers.RemoveAll(o => hiredAreas.Contains(o.area) || moved.Contains(o.pawn) || !Vacancy(o.area, plans[o.area]));
            }
            foreach (var area in businesses.Where(a => a.autoHire && (Vacancy(a, plans[a]) || hiredAreas.Contains(a))))
            {
                if (hiredAreas.Contains(area))
                    area.recruitmentPressure = Mathf.Max(0f, area.recruitmentPressure - .2f / 12f);
                else if (affordableVacancies.Contains(area))
                {
                    // If the shared owner budget was spent on another vacancy, don't mistake poverty for labour scarcity.
                    long payroll = EmploymentPolicy.DailyPayroll(businesses, area.Owner);
                    if (EmploymentPolicy.CanAfford(area.Owner, payroll + (long)labor.OfferFor(area) * 8, backed))
                    {
                        area.recruitmentPressure = Mathf.Min(1f, area.recruitmentPressure + .2f / 12f);
                        labor.NoteFailedHire();
                    }
                    else area.recruitmentPressure = Mathf.Max(0f, area.recruitmentPressure - .1f / 12f);
                }
                else area.recruitmentPressure = Mathf.Max(0f, area.recruitmentPressure - .1f / 12f);
            }
        }

        internal static string RecruitmentStatus(PropertyArea area, RecruitmentPlan plan, HashSet<Pawn> activeOwners)
        {
            int covered = plan.Covered();
            int fit = area.map.mapPawns.FreeColonistsSpawned.Count(p => IsCandidate(p, area, true) &&
                CanConsider(p, area) && !activeOwners.Contains(p) && plan.Useful(p));
            int offer = GameComponent_Labor.Instance?.OfferFor(area) ?? 0;
            long payroll = EmploymentPolicy.DailyPayroll(EmploymentPolicy.Businesses(), area.Owner);
            string reason = !area.autoHire ? "PP_HireDisabled" :
                area.Employees.Count >= area.maxEmployees ? "PP_HireLimit" :
                plan.Count <= covered ? "PP_HireCovered" : fit == 0 ? "PP_HireNoCandidate" :
                !EmploymentPolicy.CanAfford(area.Owner, payroll + (long)offer * 8, BankUtility.Backed(ThingDefOf.Silver)) ?
                "PP_HireBudget" : "PP_HireSearching";
            return "PP_HireDiagnostics".Translate(area.label, area.Owner.LabelShort, area.Employees.Count,
                area.maxEmployees, plan.Count, covered, plan.cooks, plan.raw, plan.deliveries, plan.hauling,
                fit, offer, reason.Translate()).ToString() +
                (GameComponent_Labor.Instance?.LastRecruitment(area) ?? "");
        }

        private static bool CanConsider(Pawn p, PropertyArea target)
        {
            var previous = EmployerAreaOf(p);
            if (previous == null) return true;
            if (previous == target || previous.Owner == target.Owner || previous.map != target.map) return false;
            var old = previous.ContractOf(p);
            return old != null && (old.unpaidHours > 0 ||
                Find.TickManager.TicksGame - old.hiredTick >= 3 * GenDate.TicksPerDay);
        }

        private static bool CanSwitch(Pawn p, PropertyArea target, int offer)
        {
            if (!CanConsider(p, target)) return false;
            var previous = EmployerAreaOf(p);
            if (previous == null) return true;
            var old = previous.ContractOf(p);
            if (old == null) return false;
            float loyalty = Mathf.Clamp(old.loyalty / 100f, -1f, 1f);
            float desire = Mathf.Clamp(EconomicBehavior.Factor(p, EconomicFactor.JobChangeDesire), .5f, 2f);
            float threshold = Mathf.Clamp(1f + (.2f + .35f * loyalty) / desire, 1.05f, 2f);
            return EmploymentRelations.OfferAppeal(p, target, offer) >
                EmploymentRelations.OfferAppeal(p, previous, old.wagePerHour) * threshold;
        }

        public static void EndAll(PropertyArea area)
        {
            foreach (var c in area.Employees)
                GameComponent_Reputation.Instance?.RecordDeparture(area.Owner, c);
            area.Employees.Clear();
            area.map?.reachability.ClearCache();
        }

        public static void Fire(PropertyArea area, Contract c, string reasonKey)
        {
            if (c == null || !area.Employees.Remove(c)) return;
            GameComponent_Reputation.Instance?.RecordDeparture(area.Owner, c);
            area.map?.reachability.ClearCache();
            Pawn owner = area.Owner;
            if (owner != null && c.pawn != null)
                Messages.Message(reasonKey.Translate(owner.LabelShort, c.pawn.LabelShort),
                    new LookTargets(c.pawn), MessageTypeDefOf.NeutralEvent, false);
        }

        // ---------- Робота на роботодавця ----------

        /// <summary>
        /// Знайти працівнику роботу всередині власності роботодавця тими ж робочими завданнями, що вмикнені
        /// в нього у пріоритетах (перенесення на склад, прибирання, верстати тощо).
        /// </summary>
        public static Job FindJob(Pawn pawn, PropertyArea area)
        {
            if (pawn?.workSettings == null || !pawn.workSettings.EverWork || area?.map == null || area.map != pawn.Map) return null;

            List<WorkGiver> givers = pawn.workSettings.WorkGiversInOrderNormal;
            for (int i = 0; i < givers.Count; i++)
            {
                WorkGiver_Scanner scanner = givers[i] as WorkGiver_Scanner;
                // Contract deliveries have their own scoped path/reservation check above this search.
                if (scanner == null || scanner is WorkGiver_DeliverOrders) continue;
                bool sowing = RawScannerTargets.IsGrowerSow(scanner);
                if (scanner.ShouldSkip(pawn, false))
                {
                    if (sowing) RawWorkSafety.NoteSowSearch(pawn, area, true, 0, 0, 0, 0, false);
                    continue;
                }

                if (scanner.def.scanThings)
                {
                    IEnumerable<Thing> things = scanner.PotentialWorkThingsGlobal(pawn);
                    if (things == null)
                    {
                        ThingRequest req = scanner.PotentialWorkThingRequest;
                        if (!req.IsUndefined) things = pawn.Map.listerThings.ThingsMatching(req);
                    }
                    if (things != null)
                        foreach (Thing t in things.ToList())
                        {
                            if (t == null || !t.Spawned || t.Map != pawn.Map || PrivateZoneUtility.GetAt(t.Position, t.Map) != area) continue;
                            if (!AssetOwnership.CanUse(t, pawn) || t.IsForbidden(pawn)) continue;
                            if (!scanner.AllowUnreachable && !pawn.CanReach(t, scanner.PathEndMode, scanner.MaxPathDanger(pawn))) continue;
                            if (!scanner.HasJobOnThing(pawn, t, false)) continue;
                            Job job = scanner.JobOnThing(pawn, t, false);
                            if (job != null && RawWorkSafety.CandidateAllowed(pawn, job))
                            { if (job.workGiverDef == null) job.workGiverDef = scanner.def; return job; }
                        }
                }

                int scoped = 0, allowed = 0, reachable = 0, available = 0;
                if (scanner.def.scanCells)
                {
                    IEnumerable<IntVec3> cells = scanner.PotentialWorkCellsGlobal(pawn);
                    if (cells != null)
                        foreach (IntVec3 c in cells.ToList())
                        {
                            if (!c.InBounds(pawn.Map) || PrivateZoneUtility.GetAt(c, pawn.Map) != area) continue;
                            scoped++;
                            if (!ForbidUtility.InAllowedArea(c, pawn)) continue;
                            allowed++;
                            if (!scanner.AllowUnreachable && !pawn.CanReach(c, scanner.PathEndMode, scanner.MaxPathDanger(pawn))) continue;
                            reachable++;
                            if (!scanner.HasJobOnCell(pawn, c, false)) continue;
                            available++;
                            Job job = scanner.JobOnCell(pawn, c, false);
                            // Do not stop scanning at a phantom Harvest (no target)
                            // or another invalid/blocked raw candidate.
                            if (job == null || !RawWorkSafety.CandidateAllowed(pawn, job)) continue;
                            if (job.workGiverDef == null) job.workGiverDef = scanner.def;
                            if (sowing) RawWorkSafety.NoteSowSearch(pawn, area, false, scoped, allowed, reachable, available, true);
                            return job;
                        }
                }
                if (sowing) RawWorkSafety.NoteSowSearch(pawn, area, false, scoped, allowed, reachable, available, false);
            }
            return null;
        }
    }

    /// <summary>
    /// Працівник спершу шукає роботу у власності роботодавця; якщо там нічого, працює на колонію як звичайно.
    /// Термінові роботи (гасіння, лікування тощо) не чіпаємо.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_JobGiver_Work_PreferEmployer
    {
        private static readonly FieldInfo EmergencyField = AccessTools.Field(typeof(JobGiver_Work), "emergency");

        private static MethodBase FindTarget()
        {
            try { return AccessTools.Method(typeof(JobGiver_Work), "TryIssueJobPackage"); }
            catch (Exception) { return null; }
        }

        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null && EmergencyField?.FieldType == typeof(bool)) return true;
            Log.Warning("[PrivateProperty] Work priority adapter unavailable; normal and emergency vanilla AI are unchanged.");
            return false;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() { return FindTarget(); }

        // A stale workload EMA is useful for ranking, not proof of an executable bill.
        // Once no actual production/raw workload exists, vanilla chooses the next job.
        private static bool HasLiveProduction(PropertyArea area) =>
            OrderUtility.BenchesIn(area).Any(b => b.BillStack?.AnyShouldDoNow == true) || RawSupply.Backlog(area) > 0f;

        private static Job PrivateJob(Pawn pawn)
        {
            PropertyArea area = EmploymentUtility.EmployerAreaOf(pawn);
            if (area != null)
            {
                Job job = EmploymentUtility.FindJob(pawn, area);
                area.RecordWorkCheck(job != null);
                return job;
            }
            foreach (var own in OrderUtility.Enterprises().Where(a => a.map == pawn.Map && a.Owner == pawn &&
                AutoProduction.Enabled(a) && HasLiveProduction(a))
                .OrderByDescending(a => a.backlogEma).ThenBy(a => a.id))
            {
                Job job = EmploymentUtility.FindJob(pawn, own);
                if (job != null) return job;
            }
            return null;
        }

        public static bool Prefix(JobGiver_Work __instance, Pawn pawn, ref ThinkResult __result)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Faction != Faction.OfPlayer ||
                !pawn.RaceProps.Humanlike || pawn.IsPrisoner || pawn.Downed || pawn.Drafted || pawn.InMentalState) return true;
            // If compatibility detection fails, never assume that the job giver is non-emergency.
            if (EmergencyField == null || (bool)EmergencyField.GetValue(__instance)) return true;

            Job job = WorkDecisionTrace.Try(pawn, "food", () => ShopConsumer.FoodFallback(pawn)) ??
                WorkDecisionTrace.Try(pawn, "delivery", () => OrderUtility.TryDeliveryJob(pawn)) ??
                WorkDecisionTrace.Try(pawn, "output-routing", () => ProductionRouting.TryHaulOutput(pawn)) ??
                WorkDecisionTrace.Try(pawn, "external", () => ExternalJobs.WorkJob(pawn)) ??
                WorkDecisionTrace.Try(pawn, "private-work", () => PrivateJob(pawn));
            if (job == null)
            {
                WorkDecisionTrace.Vanilla(pawn);
                return true;
            }
            __result = new ThinkResult(job, __instance);
            return false;
        }

        // Last line of defense for vanilla/modded work givers not covered by the
        // raw scanners. Never interfere with emergency jobs or non-resource work.
        public static void Postfix(JobGiver_Work __instance, Pawn pawn, ref ThinkResult __result)
        {
            if (EmergencyField == null || (bool)EmergencyField.GetValue(__instance)) return;
            if (!RawWorkSafety.TryIssue(pawn, __result.Job)) __result = ThinkResult.NoJob;
        }
    }
}
