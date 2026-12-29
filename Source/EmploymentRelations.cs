using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public static class EmploymentRelations
    {
        public static float EmployerRating(PropertyArea area) =>
            GameComponent_Reputation.Instance?.EmployerRating(area?.Owner) ?? 50f;

        public static ThoughtState ExperienceStage(float score)
        {
            if (score <= -50f) return ThoughtState.ActiveAtStage(0);
            if (score <= -10f) return ThoughtState.ActiveAtStage(1);
            if (score >= 50f) return ThoughtState.ActiveAtStage(3);
            if (score >= 10f) return ThoughtState.ActiveAtStage(2);
            return ThoughtState.Inactive;
        }

        public static float OfferAppeal(Pawn p, PropertyArea area, int wage)
        {
            float opinion = p.relations == null || area.Owner == null ? 0f : p.relations.OpinionOf(area.Owner) / 100f;
            float reputation = (EmployerRating(area) - 50f) / 50f;
            return wage * Mathf.Clamp(1f + .15f * opinion * EconomicBehavior.Factor(p, EconomicFactor.Social) +
                .15f * reputation * EconomicBehavior.Factor(p, EconomicFactor.ReputationImportance), .65f, 1.4f);
        }

        public static float WageRatio(Contract c)
        {
            float market = GameComponent_Labor.Instance?.marketWage ?? GameComponent_Labor.BaseWage;
            return c.wagePerHour / Mathf.Max(.1f, market * Mathf.Clamp(EconomicBehavior.Factor(c.pawn, EconomicFactor.WageSensitivity), .5f, 2f));
        }

        public static void Observe(PropertyArea area, Contract c, bool paid)
        {
            float target = paid ? Mathf.Clamp((WageRatio(c) - 1f) * 100f, -100f, 100f) : -100f;
            if (paid) target = Mathf.Clamp(target + WorkplaceExperience(area, c.pawn), -100f, 100f);
            float factor = Mathf.Clamp(EconomicBehavior.Factor(c.pawn, EconomicFactor.EmployerLoyalty), .25f, 2f);
            float speed = paid ? .04f * (target >= c.loyalty ? factor : 1f / factor) : .12f;
            c.loyalty = Mathf.Clamp(Mathf.Lerp(c.loyalty, target, speed), -100f, 100f);
            c.observedHours++;
        }

        private static float WorkplaceExperience(PropertyArea area, Pawn pawn)
        {
            if (area?.map == null || pawn?.Map != area.map || !area.cells.Contains(pawn.Position)) return 0f;
            Room room = pawn.Position.GetRoom(area.map);
            if (room == null || !room.ProperRoom || room.PsychologicallyOutdoors) return 0f;
            var beauty = DefDatabase<RoomStatDef>.GetNamedSilentFail("Beauty");
            var clean = DefDatabase<RoomStatDef>.GetNamedSilentFail("Cleanliness");
            float b = beauty == null ? 0f : room.GetStat(beauty);
            float c = clean == null ? 0f : room.GetStat(clean);
            if (float.IsNaN(b) || float.IsInfinity(b)) b = 0f;
            if (float.IsNaN(c) || float.IsInfinity(c)) c = 0f;
            return Mathf.Clamp(b * 2f * EconomicBehavior.Factor(pawn, EconomicFactor.WorkplaceBeauty), -15f, 15f) +
                Mathf.Clamp(c * 10f * EconomicBehavior.Factor(pawn, EconomicFactor.WorkplaceComfort), -15f, 5f);
        }

        public static bool WantsQuit(Contract c)
        {
            float desire = Mathf.Clamp(EconomicBehavior.Factor(c.pawn, EconomicFactor.JobChangeDesire), .5f, 2f);
            return c.observedHours >= 16 && c.loyalty <= -55f / desire;
        }

        public static int Stage(Contract c)
        {
            if (c.unpaidHours > 0) return 0;
            float ratio = WageRatio(c);
            return ratio < .5f ? 1 : ratio < .8f ? 2 : ratio <= 1.2f ? 3 : ratio < 1.5f ? 4 : ratio < 2f ? 5 : 6;
        }
    }

    public class ThoughtWorker_EmploymentWage : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            var area = EmploymentUtility.EmployerAreaOf(p);
            var contract = area?.Employees.Find(c => c.pawn == p);
            if (contract == null || contract.observedHours == 0) return ThoughtState.Inactive;
            return ThoughtState.ActiveAtStage(EmploymentRelations.Stage(contract));
        }
    }

    public class ThoughtWorker_EmployerOpinion : ThoughtWorker
    {
        protected override ThoughtState CurrentSocialStateInternal(Pawn p, Pawn otherPawn)
        {
            var area = EmploymentUtility.EmployerAreaOf(p);
            if (area == null || otherPawn == null || area.Owner != otherPawn || EconomicBehavior.Factor(p, EconomicFactor.Social) <= 0f) return ThoughtState.Inactive;
            var contract = area?.Employees.Find(c => c.pawn == p);
            if (contract == null || contract.observedHours == 0) return ThoughtState.Inactive;
            return ThoughtState.ActiveAtStage(EmploymentRelations.Stage(contract));
        }
    }
}
