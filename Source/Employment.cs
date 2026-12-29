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

        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref wagePerHour, "wagePerHour");
            Scribe_Values.Look(ref unpaidHours, "unpaidHours");
            Scribe_Values.Look(ref hiredTick, "hiredTick");
            Scribe_Values.Look(ref loyalty, "loyalty", 0f);
            Scribe_Values.Look(ref observedHours, "observedHours", 0);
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
        public int OfferFor(PropertyArea area)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            int balance = bank != null && area.Owner != null ? bank.Balance(area.Owner, ThingDefOf.Silver) : 0;
            float factor = 1f + Mathf.Min(0.4f, balance / 10000f);
            return Mathf.Max(1, Mathf.RoundToInt(marketWage * factor * Mathf.Clamp(EconomicBehavior.Factor(area.Owner, EconomicFactor.Wage), .5f, 2f)));
        }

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
        public static bool OnDuty(Pawn p)
        {
            return p != null && p.Spawned && !p.Downed && p.timetable != null
                   && p.timetable.CurrentAssignment == TimeAssignmentDefOf.Work && p.Awake();
        }

        public static bool IsCandidate(Pawn p, PropertyArea area, bool allowEmployed = false)
        {
            if (p == null || p.Dead || p.Downed || !p.Spawned || p.Faction != Faction.OfPlayer) return false;
            if (!p.RaceProps.Humanlike || p.IsPrisoner || p == area.Owner || area.IsResident(p)) return false;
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
        public static bool Tick(PropertyArea area, bool hourly, bool daily)
        {
            Pawn owner = area.Owner;
            bool removed = area.Employees.RemoveAll(c => c == null || c.pawn == null || c.pawn.Dead || c.pawn.Destroyed ||
                c.pawn.Faction != Faction.OfPlayer) > 0;
            if (owner == null || owner.Dead || area.map == null) return removed;
            if (area.type == PrivateZoneType.Residence || area.type == PrivateZoneType.Public)
            {
                if (area.Employees.Count > 0) { EndAll(area); return true; }
                return removed;
            } // житло працівників не наймає
            if (area.maxEmployees <= 0 && area.Employees.Count == 0) return false;

            area.backlogEma = Mathf.Lerp(area.backlogEma, SampleBacklog(area), 0.006f);

            bool changed = removed;
            if (hourly) changed |= PayHour(area);
            if (daily) changed |= Daily(area);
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
                if (c.hiredTick >= Find.TickManager.TicksGame || c.pawn?.Map != area.map ||
                    !OnDuty(c.pawn) || c.wagePerHour <= 0) continue;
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

        private static bool Daily(PropertyArea area)
        {
            if (!area.autoHire) return false;
            GameComponent_Labor labor = GameComponent_Labor.Instance;
            int now = Find.TickManager.TicksGame;
            bool changed = false;

            // Ліміт знизили: зайвих звільняємо.
            while (area.Employees.Count > area.maxEmployees)
            {
                Fire(area, area.Employees[area.Employees.Count - 1], "PP_EmployeeFiredIdle");
                labor?.NoteLayoff();
                changed = true;
            }

            // Простій: працівники без роботи для роботодавця й черги немає — звільняємо останнього найнятого.
            if (area.Employees.Count > 0 && area.busyEma <= FireBusy && area.backlogEma < 1f)
            {
                Contract last = area.Employees[area.Employees.Count - 1];
                if (now - last.hiredTick >= GenDate.TicksPerDay * 2)
                {
                    Fire(area, last, "PP_EmployeeFiredIdle");
                    labor?.NoteLayoff();
                    return true;
                }
            }

            // Черга є, а працівників бракує (нема або всі зайняті) — наймаємо.
            if (area.Employees.Count < area.maxEmployees && area.backlogEma >= HireBacklog
                && (area.Employees.Count == 0 || area.busyEma >= HireBusy))
                changed |= TryHire(area);

            return changed;
        }

        private static bool TryHire(PropertyArea area)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            GameComponent_Labor labor = GameComponent_Labor.Instance;
            Pawn owner = area.Owner;
            if (bank == null || labor == null) return false;

            int offer = labor.OfferFor(area);
            if (TransactionBudget.Available(owner) < offer * 16L * Mathf.Clamp(EconomicBehavior.Factor(owner, EconomicFactor.Reserve), .5f, 3f)) return false; // не потягне навіть пару змін

            List<Pawn> candidates = area.map.mapPawns.FreeColonistsSpawned.Where(p => IsCandidate(p, area, true)).Where(p => EmployerAreaOf(p) != area).ToList();
            if (candidates.Count == 0) return false;

            List<Pawn> willing = candidates.Where(p => offer >= Reservation(p) && CanSwitch(p, area, offer)).ToList();
            if (willing.Count == 0)
            {
                labor.NoteFailedHire(); // ставка замала: ринок праці її підніме
                return false;
            }

            Pawn hire = willing.OrderByDescending(p => EmploymentRelations.OfferAppeal(p, area, offer) / Mathf.Max(1f, Reservation(p))).ThenBy(p => p.thingIDNumber).First();
            PropertyArea previous = EmployerAreaOf(hire);
            if (previous != null)
            {
                Contract old = previous.Employees.Find(c => c.pawn == hire);
                if (old == null || !CanSwitch(hire, area, offer)) return false;
                Fire(previous, old, "PP_EmployeeSwitch");
            }
            area.Employees.Add(new Contract { pawn = hire, wagePerHour = offer, hiredTick = Find.TickManager.TicksGame,
                loyalty = GameComponent_Reputation.Instance?.FormerLoyalty(hire, owner) ?? 0f });
            area.map?.reachability.ClearCache();
            area.busyEma = 0.5f; // новачка не судимо одразу
            Messages.Message("PP_EmployeeHired".Translate(owner.LabelShort, hire.LabelShort, offer),
                new LookTargets(hire), MessageTypeDefOf.PositiveEvent, false);
            return true;
        }

        private static bool CanSwitch(Pawn p, PropertyArea target, int offer)
        {
            var previous = EmployerAreaOf(p);
            if (previous == null) return true;
            if (previous == target || previous.Owner == target.Owner || previous.map != target.map) return false;
            var old = previous.Employees.Find(c => c.pawn == p);
            if (old == null || (old.unpaidHours == 0 && Find.TickManager.TicksGame - old.hiredTick < 3 * GenDate.TicksPerDay)) return false;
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
            if (pawn.workSettings == null || !pawn.workSettings.EverWork || area.map != pawn.Map) return null;

            List<WorkGiver> givers = pawn.workSettings.WorkGiversInOrderNormal;
            for (int i = 0; i < givers.Count; i++)
            {
                WorkGiver_Scanner scanner = givers[i] as WorkGiver_Scanner;
                if (scanner == null || scanner.ShouldSkip(pawn, false)) continue;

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
                            if (t == null || !t.Spawned || PrivateZoneUtility.GetAt(t.Position, t.Map) != area) continue;
                            if (!AssetOwnership.CanUse(t, pawn) || !scanner.HasJobOnThing(pawn, t, false)) continue;
                            Job job = scanner.JobOnThing(pawn, t, false);
                            if (job != null) return job;
                        }
                }

                if (scanner.def.scanCells)
                {
                    IEnumerable<IntVec3> cells = scanner.PotentialWorkCellsGlobal(pawn);
                    if (cells != null)
                        foreach (IntVec3 c in cells.ToList())
                        {
                            if (PrivateZoneUtility.GetAt(c, pawn.Map) != area) continue;
                            if (!scanner.HasJobOnCell(pawn, c, false)) continue;
                            Job job = scanner.JobOnCell(pawn, c, false);
                            if (job != null) return job;
                        }
                }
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
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] JobGiver_Work.TryIssueJobPackage not found: employees will not prioritize their employer.");
            return false;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() { return FindTarget(); }

        public static bool Prefix(JobGiver_Work __instance, Pawn pawn, ref ThinkResult __result)
        {
            if (pawn == null || pawn.Faction != Faction.OfPlayer) return true;
            if (EmergencyField != null && (bool)EmergencyField.GetValue(__instance)) return true;

            Job food = EmergencyField == null ? null : ShopConsumer.FoodFallback(pawn);
            if (food != null)
            {
                __result = new ThinkResult(food, __instance);
                return false;
            }
            Job delivery = OrderUtility.TryDeliveryJob(pawn);
            if (delivery != null)
            {
                __result = new ThinkResult(delivery, __instance);
                return false;
            }
            Job external = ExternalJobs.WorkJob(pawn);
            if (external != null)
            {
                __result = new ThinkResult(external, __instance);
                return false;
            }
            PropertyArea area = EmploymentUtility.EmployerAreaOf(pawn);
            if (area == null) return true;

            Job job = EmploymentUtility.FindJob(pawn, area);
            area.RecordWorkCheck(job != null);
            if (job == null) return true;

            __result = new ThinkResult(job, __instance);
            return false;
        }
    }
}
