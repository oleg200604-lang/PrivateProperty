using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    public enum EconomicFactor { SellPrice, Wage, PriceSensitivity, ShopAppeal, Distance, DrugDemand, Quality, Luxury, Reserve, Investment, Risk, Social, Clothing, Implant, FoodQuality, WageSensitivity, EmployerLoyalty, CustomerLoyalty, ReputationImportance, WorkplaceBeauty, WorkplaceComfort, SocialSensitivity, JobChangeDesire, Generosity, Forgiveness }
    public class EconomicBehaviorDef : Def
    {
        public string traitName;
        public int degree = int.MinValue; // omitted degree matches every degree of this trait
        public EconomicFactor factor;
        public float multiplier = 1f;
    }
    public static class EconomicBehavior
    {
        private static Dictionary<EconomicFactor, List<(EconomicBehaviorDef rule, TraitDef trait)>> rules;

        private static void EnsureRules()
        {
            if (rules != null) return;
            rules = new Dictionary<EconomicFactor, List<(EconomicBehaviorDef, TraitDef)>>();
            foreach (var rule in DefDatabase<EconomicBehaviorDef>.AllDefsListForReading)
            {
                if (string.IsNullOrEmpty(rule.traitName) || float.IsNaN(rule.multiplier) ||
                    float.IsInfinity(rule.multiplier) || rule.multiplier < 0f) continue;
                var def = DefDatabase<TraitDef>.GetNamedSilentFail(rule.traitName);
                if (def == null) continue;
                if (!rules.TryGetValue(rule.factor, out var list))
                    rules[rule.factor] = list = new List<(EconomicBehaviorDef, TraitDef)>();
                list.Add((rule, def));
            }
        }

        public static float Factor(Pawn pawn, EconomicFactor factor)
        {
            var traits = pawn?.story?.traits;
            if (traits == null) return 1f;
            EnsureRules();
            if (!rules.TryGetValue(factor, out var list)) return 1f;
            double result = 1;
            foreach (var entry in list)
            {
                var trait = traits.GetTrait(entry.trait);
                var rule = entry.rule;
                if (trait == null || (rule.degree != int.MinValue && trait.Degree != rule.degree)) continue;
                result *= Math.Min(4f, rule.multiplier);
                if (result == 0) return 0f;
            }
            return (float)Math.Min(4d, Math.Max(0d, result));
        }
    }
}
