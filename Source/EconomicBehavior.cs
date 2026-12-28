using System;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    public enum EconomicFactor { SellPrice, Wage, PriceSensitivity, ShopAppeal, Distance, DrugDemand, Quality, Luxury, Reserve, Investment, Risk, Social, Clothing, Implant, FoodQuality, WageSensitivity, EmployerLoyalty, CustomerLoyalty, ReputationImportance, WorkplaceBeauty, WorkplaceComfort, SocialSensitivity, JobChangeDesire, Generosity, Forgiveness }
    public class EconomicBehaviorDef : Def
    {
        public string traitName;
        public int? degree;
        public EconomicFactor factor;
        public float multiplier = 1f;
    }
    public static class EconomicBehavior
    {
        public static float Factor(Pawn pawn, EconomicFactor factor)
        {
            var traits = pawn?.story?.traits;
            if (traits == null) return 1f;
            double result = 1;
            foreach (var rule in DefDatabase<EconomicBehaviorDef>.AllDefsListForReading)
            {
                if (rule.factor != factor || string.IsNullOrEmpty(rule.traitName) ||
                    float.IsNaN(rule.multiplier) || float.IsInfinity(rule.multiplier) || rule.multiplier < 0f) continue;
                var def = DefDatabase<TraitDef>.GetNamedSilentFail(rule.traitName);
                if (def == null) continue;
                var trait = traits.GetTrait(def);
                if (trait == null || (rule.degree.HasValue && trait.Degree != rule.degree.Value)) continue;
                result *= Math.Min(4f, rule.multiplier);
                if (result == 0) return 0f;
            }
            return (float)Math.Min(4d, Math.Max(0d, result));
        }
    }
}
