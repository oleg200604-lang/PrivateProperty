using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // A read-only hiring snapshot derived from existing contracts, real active bills
    // and owned stock. No invented orders, shifts, wages or second payroll.
    internal sealed class RecruitmentPlan
    {
        internal sealed class Fit
        {
            internal string role, skill;
            internal double level, passion, speed, quality;
        }
        internal sealed class Assessment
        {
            internal Fit fit;
            internal double marginal;
        }
        private readonly PropertyArea area;
        private readonly List<Func<Pawn, Fit>> slots = new List<Func<Pawn, Fit>>();
        // One snapshot per recruitment round. A newly hired worker uses their
        // same qualification rows; actual current staff are read each comparison.
        private readonly Dictionary<Pawn, Fit[]> scores = new Dictionary<Pawn, Fit[]>();
        internal int cooks, raw, deliveries, hauling;
        internal int Count => slots.Count;
        private RecruitmentPlan(PropertyArea area) { this.area = area; }

        private bool Available(Pawn p) => p != null && !p.Dead && !p.Downed && p.Spawned && p.Map == area.map &&
            p.Faction == Faction.OfPlayer && p.RaceProps.Humanlike && !p.IsPrisoner && p.workSettings?.EverWork == true &&
            p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);
        private static bool Work(Pawn p, WorkTypeDef type) => type != null && !p.WorkTypeIsDisabled(type) &&
            p.workSettings?.WorkIsActive(type) == true;
        private static bool Haul(Pawn p) => Work(p, WorkTypeDefOf.Hauling) && p.carryTracker != null &&
            p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);
        private void Add(int number, Func<Pawn, Fit> fit)
        {
            for (int i = 0; i < number; i++) slots.Add(fit);
        }
        private List<Pawn> People(Pawn extra = null) =>
            new[] { area.Owner }.Concat(area.Employees.Select(c => c.pawn)).Concat(new[] { extra })
                .Where(Available).Distinct().ToList();
        private Fit[] Scores(Pawn p) => ReadMemo.Get(scores, p, () => slots.Select(s => s(p)).ToArray());
        internal int Covered(Pawn extra = null)
        {
            var people = People(extra);
            var fit = new bool[people.Count, slots.Count];
            for (int w = 0; w < people.Count; w++)
                for (int s = 0; s < slots.Count; s++) fit[w, s] = Scores(people[w])[s] != null;
            return HiringCapacity.Covered(fit);
        }
        internal bool Useful(Pawn pawn) => Available(pawn) && Covered(pawn) > Covered();
        private HiringCapacity.Assignment Best(List<Pawn> people, int focus = -1)
        {
            var fit = new double[people.Count, slots.Count];
            for (int w = 0; w < people.Count; w++)
                for (int s = 0; s < slots.Count; s++) fit[w, s] = Scores(people[w])[s]?.quality ?? 0;
            return HiringCapacity.Best(fit, focus);
        }
        internal Assessment Evaluate(Pawn candidate)
        {
            if (!Available(candidate)) return null;
            var people = People();
            if (people.Contains(candidate)) return null;
            var before = Best(people);
            people.Add(candidate);
            var after = Best(people, people.Count - 1);
            if (after.covered <= before.covered || after.focusSlot < 0) return null;
            return new Assessment { fit = Scores(candidate)[after.focusSlot], marginal = after.quality - before.quality };
        }

        private static double Speed(Pawn pawn, StatDef stat, double normal = 1)
        {
            if (stat == null) return 1;
            try
            {
                double speed = pawn.GetStatValue(stat) / normal;
                return double.IsNaN(speed) || double.IsInfinity(speed) ? 1 : Math.Max(.2, Math.Min(2.5, speed));
            }
            catch (Exception) { return 1; }
        }
        private static StatDef Stat(string name) =>
            name == null ? null : DefDatabase<StatDef>.GetNamedSilentFail(name);
        private static Fit Rate(Pawn pawn, string role, IEnumerable<SkillDef> relevant, StatDef speedStat, double normal = 1)
        {
            var skills = (relevant ?? Enumerable.Empty<SkillDef>()).Where(d => d != null).Distinct()
                .Select(d => pawn.skills?.GetSkill(d)).Where(k => k != null && !k.TotallyDisabled).ToList();
            double level = skills.Count == 0 ? -1 : skills.Average(k => k.Level);
            double passion = skills.Count == 0 ? 0 : skills.Average(k => (double)(int)k.passion);
            double speed = Speed(pawn, speedStat, normal);
            return new Fit { role = role, skill = string.Join(", ", skills.Select(k => k.def.LabelCap.ToString())),
                level = level, passion = passion, speed = speed, quality = HiringJudgment.Quality(level, passion, speed) };
        }
        private static Fit RateBill(PropertyArea area, Building_WorkTable bench, List<Bill_Production> bills, Pawn p)
        {
            return bills.Where(b => b.PawnAllowedToStartAnew(p) &&
                    ProductionWorkforce.PawnCanMake(area, bench, b.recipe, p, out _))
                .Select(b => Rate(p, b.recipe.LabelCap.ToString(),
                    b.recipe.workSkill != null ? new[] { b.recipe.workSkill } :
                        (b.recipe.skillRequirements?.Select(req => req.skill) ?? Enumerable.Empty<SkillDef>()),
                    b.recipe.workSpeedStat))
                .OrderByDescending(f => f.quality).FirstOrDefault();
        }
        private static Fit RateWork(Pawn p, WorkTypeDef type, string statName)
        {
            if (!Work(p, type)) return null;
            IEnumerable<SkillDef> relevant = type.relevantSkills;
            if (relevant == null || !relevant.Any())
            {
                string fallback = type.defName == "Mining" ? "Mining" :
                    type.defName == "Growing" || type.defName == "PlantCutting" ? "Plants" : null;
                if (fallback != null) relevant = new[] { DefDatabase<SkillDef>.GetNamedSilentFail(fallback) };
            }
            return Rate(p, type.LabelCap.ToString(), relevant, Stat(statName));
        }
        private static Fit RateHaul(Pawn p, string role) =>
            Haul(p) ? Rate(p, role, null, Stat("MoveSpeed"), 4.6) : null;

        internal static RecruitmentPlan Build(PropertyArea area)
        {
            var plan = new RecruitmentPlan(area);
            if (!EmploymentPolicy.IsBusiness(area)) return plan;
            var orders = GameComponent_Orders.Instance?.Orders ?? new List<ProductionOrder>();
            if (area.type == PrivateZoneType.Workshop)
            {
                foreach (var bench in OrderUtility.BenchesIn(area))
                {
                    var bills = bench.BillStack?.Bills.OfType<Bill_Production>().Where(b => b.ShouldDoNow()).ToList();
                    if (bills == null || bills.Count == 0) continue;
                    plan.cooks++;
                    // A worker must fit at least one actual live bill on this bench.
                    plan.Add(1, p => RateBill(area, bench, bills, p));
                }
                foreach (var workload in RawSupply.RecruitmentWork(area))
                {
                    var type = DefDatabase<WorkTypeDef>.GetNamedSilentFail(workload.workType);
                    string speed = workload.workType == "Mining" ? "MiningSpeed" : "PlantWorkSpeed";
                    int n = HiringCapacity.RawSlots(workload.tasks);
                    plan.raw += n;
                    plan.Add(n, p => RateWork(p, type, speed));
                }
            }
            // Count separate READY or paid shipments, not speculative purchase forecasts.
            plan.deliveries = Math.Min(3, orders.Count(o => o.status == OrderStatus.Accepted &&
                (o.ready > 0 || o.InTransit) && o.buyerPawn == area.Owner &&
                OrderUtility.BuyerShopArea(o) == area && OrderUtility.BuyerStoreValid(o)));
            plan.Add(plan.deliveries, p => RateHaul(p, "PP_HireRoleDelivery".Translate().ToString()));
            // Real haul work to a fitting destination. Foreign/forbidden goods do not create vacancies.
            var stores = OrderUtility.StoresIn(area, StorageRole.None).Concat(OrderUtility.StoresIn(area, StorageRole.Export))
                .Concat(OrderUtility.StoresIn(area, StorageRole.Shop)).ToList();
            if (stores.Count > 0)
            {
                int loose = AssetOwnership.InArea(area).Count(t => t.def.category == ThingCategory.Item &&
                    AssetOwnership.OwnerOf(t) == area.Owner && t.def.EverHaulable && !t.IsInAnyStorage() &&
                    !t.IsForbidden(Faction.OfPlayer) && stores.Any(s =>
                        s.GetStoreSettings()?.AllowedToAccept(t) == true && AutoProduction.HasRoom(s, t.def)));
                plan.hauling = loose >= 3 ? 1 : 0;
                plan.Add(plan.hauling, p => RateHaul(p, WorkTypeDefOf.Hauling.LabelCap.ToString()));
            }
            if (area.type == PrivateZoneType.Public)
            {
                int dirt = area.cells.Where(c => c.InBounds(area.map)).SelectMany(c => area.map.thingGrid.ThingsListAt(c))
                    .OfType<Filth>().Distinct().Take(3).Count();
                if (dirt >= 3)
                {
                    plan.hauling++;
                    var cleaning = DefDatabase<WorkTypeDef>.GetNamedSilentFail("Cleaning");
                    plan.Add(1, p => RateWork(p, cleaning, "CleaningSpeed"));
                }
            }
            return plan;
        }
    }
}
