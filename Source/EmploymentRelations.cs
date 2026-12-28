using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public static class EmploymentRelations
    {
        public static float WageRatio(Contract c)
        {
            float market = GameComponent_Labor.Instance?.marketWage ?? GameComponent_Labor.BaseWage;
            return c.wagePerHour / Mathf.Max(.1f, market * Mathf.Clamp(EconomicBehavior.Factor(c.pawn, EconomicFactor.WageSensitivity), .5f, 2f));
        }

        public static void Observe(Contract c, bool paid)
        {
            float target = paid ? Mathf.Clamp((WageRatio(c) - 1f) * 100f, -100f, 100f) : -100f;
            float factor = Mathf.Clamp(EconomicBehavior.Factor(c.pawn, EconomicFactor.EmployerLoyalty), .25f, 2f);
            float speed = paid ? .04f * (target >= c.loyalty ? factor : 1f / factor) : .12f;
            c.loyalty = Mathf.Clamp(Mathf.Lerp(c.loyalty, target, speed), -100f, 100f);
            c.observedHours++;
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
            if (area?.Owner != otherPawn) return ThoughtState.Inactive;
            var contract = area?.Employees.Find(c => c.pawn == p);
            if (contract == null || contract.observedHours == 0) return ThoughtState.Inactive;
            return ThoughtState.ActiveAtStage(EmploymentRelations.Stage(contract));
        }
    }
}
