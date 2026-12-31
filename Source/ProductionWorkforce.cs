using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // Forecasts existing authorized people, not a fictional future hire. The vanilla
    // WorkGiver remains responsible for actual reachability, bill eligibility and job execution.
    internal static class ProductionWorkforce
    {
        private static readonly FieldInfo FixedBillGivers =
            AccessTools.Field(typeof(WorkGiverDef), "fixedBillGiverDefs");
        private static readonly PropertyInfo FixedBillGiversProperty =
            AccessTools.Property(typeof(WorkGiverDef), "fixedBillGiverDefs");
        private static IEnumerable<Pawn> Workers(PropertyArea area)
        {
            if (area?.map == null) yield break;
            if (area.Owner != null) yield return area.Owner;
            foreach (var contract in area.Employees)
                if (contract?.pawn != null && contract.pawn != area.Owner)
                    yield return contract.pawn;
        }

        private static bool IsWorker(Pawn pawn, PropertyArea area) =>
            pawn != null && !pawn.Dead && !pawn.Destroyed && pawn.Faction == Faction.OfPlayer &&
            pawn.RaceProps.Humanlike && !pawn.IsPrisoner && pawn.Spawned && pawn.Map == area.map &&
            pawn.workSettings?.EverWork == true;

        // A bill-capable work giver assigned to this bench is the strongest signal.
        // For custom work givers without a fixed list, use the recipe's relevant skill.
        private static readonly Dictionary<(ThingDef, SkillDef), List<WorkTypeDef>> workTypes =
            new Dictionary<(ThingDef, SkillDef), List<WorkTypeDef>>();
        private static IEnumerable<WorkTypeDef> WorkTypes(Building_WorkTable bench, RecipeDef recipe) =>
            ReadMemo.Get(workTypes, (bench.def, recipe.workSkill), () => ResolveWorkTypes(bench, recipe).ToList());
        private static IEnumerable<WorkTypeDef> ResolveWorkTypes(Building_WorkTable bench, RecipeDef recipe)
        {
            var givers = DefDatabase<WorkGiverDef>.AllDefsListForReading
                .Where(g => g.workType != null && g.giverClass != null && typeof(WorkGiver_DoBill).IsAssignableFrom(g.giverClass))
                .ToList();
            var fixedTypes = givers.Where(g =>
            {
                var defs = (FixedBillGivers?.GetValue(g) ?? FixedBillGiversProperty?.GetValue(g, null)) as IEnumerable<ThingDef>;
                return defs != null && defs.Contains(bench.def);
            }).Select(g => g.workType).Distinct().ToList();
            if (fixedTypes.Count > 0) return fixedTypes;
            if (recipe.workSkill != null)
            {
                var bySkill = givers.Select(g => g.workType).Distinct()
                    .Where(w => w.relevantSkills?.Contains(recipe.workSkill) == true).ToList();
                if (bySkill.Count > 0) return bySkill;
            }
            // Do not falsely reject custom benches with unknown work type wiring;
            // skill requirements are still checked, and actual vanilla execution is authoritative.
            return Enumerable.Empty<WorkTypeDef>();
        }

        internal static bool CanMake(PropertyArea area, Building_WorkTable bench, RecipeDef recipe, out string detail)
        {
            detail = null;
            if (area == null || bench == null || recipe == null)
            {
                detail = "PP_WorkforceNoWorker".Translate().ToString();
                return false;
            }
            var workers = Workers(area).Where(p => IsWorker(p, area)).Distinct().ToList();
            if (workers.Count == 0)
            {
                detail = "PP_WorkforceNoWorker".Translate().ToString();
                return false;
            }
            var reasons = new List<string>();
            foreach (Pawn pawn in workers)
            {
                if (PawnCanMake(area, bench, recipe, pawn, out string why)) return true;
                reasons.Add(why);
            }
            detail = string.Join("; ", reasons);
            return false;
        }

        // Candidate qualification is the same check as an existing authorized worker.
        // The applicant is not granted access until the actual contract is signed.
        internal static bool PawnCanMake(PropertyArea area, Building_WorkTable bench, RecipeDef recipe, Pawn pawn, out string detail)
        {
            detail = "PP_WorkforceNoWorker".Translate().ToString();
            if (area == null || bench == null || recipe == null || !IsWorker(pawn, area)) return false;
            var deficits = new List<string>();
            if (recipe.skillRequirements != null)
                foreach (var requirement in recipe.skillRequirements)
                {
                    if (requirement?.skill == null) continue;
                    var skill = pawn.skills?.GetSkill(requirement.skill);
                    if (!RecipeLaborRules.MeetsMinimum(skill?.Level ?? -1, requirement.minLevel, skill == null || skill.TotallyDisabled))
                        deficits.Add(requirement.skill.LabelCap + " " + (skill?.Level ?? 0) + "/" + requirement.minLevel);
                }
            if (recipe.workSkill != null)
            {
                var skill = pawn.skills?.GetSkill(recipe.workSkill);
                if (skill == null || skill.TotallyDisabled) deficits.Add(recipe.workSkill.LabelCap.ToString());
            }
            if (deficits.Count > 0)
            {
                detail = "PP_WorkforceSkills".Translate(pawn.LabelShort, string.Join(", ", deficits)).ToString();
                return false;
            }
            var types = WorkTypes(bench, recipe).ToList();
            if (types.Count > 0 && !types.Any(w => !pawn.WorkTypeIsDisabled(w) && pawn.workSettings.WorkIsActive(w)))
            {
                detail = "PP_WorkforceWorkType".Translate(pawn.LabelShort, string.Join(", ", types.Select(w => w.LabelCap.ToString()))).ToString();
                return false;
            }
            detail = null;
            return true;
        }

        // Used to inspect only the exact automatically installed bills, never arbitrary player bills.
        internal static IEnumerable<(Building_WorkTable bench, Bill_Production bill)> ContractBills(ProductionOrder order)
        {
            var area = order?.Supplier();
            if (area?.map == null) yield break;
            var benches = OrderUtility.BenchesIn(area);
            for (int i = 0; i < order.billIds.Count && i < order.benchIds.Count; i++)
            {
                var bench = benches.FirstOrDefault(b => b.thingIDNumber == order.benchIds[i]);
                var bill = bench?.BillStack?.Bills.FirstOrDefault(b => b.GetUniqueLoadID() == order.billIds[i]) as Bill_Production;
                if (bill != null) yield return (bench, bill);
            }
        }

        internal static bool NoQualifiedContractWorker(ProductionOrder order, out string detail)
        {
            var area = order?.Supplier();
            detail = null;
            if (area == null) return false;
            var bills = ContractBills(order).ToList();
            if (bills.Count == 0)
            {
                detail = "PP_WorkforceMissingBill".Translate().ToString();
                return false; // absence is diagnostic, not proof of insufficient skill
            }
            // A healthy member temporarily travelling may return to finish a signed order.
            if (Workers(area).Any(p => p != null && !p.Dead && !p.Destroyed && (!p.Spawned || p.Map != area.map))) return false;
            var reasons = new List<string>();
            foreach (var b in bills)
            {
                // A temporarily changed skill/work priority does not cancel an in-progress job.
                if (area.map.mapPawns.FreeColonistsSpawned.Any(p => p.CurJob?.def?.defName == "DoBill" &&
                    p.CurJob.targetA.Thing == b.bench)) return false;
                if (CanMake(area, b.bench, b.bill.recipe, out string why)) return false;
                reasons.Add(b.bill.recipe.LabelCap + " — " + why);
            }
            detail = string.Join("; ", reasons);
            return true;
        }
    }
}
