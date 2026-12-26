using System;
using System.Collections;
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
    // One consumer selection path; food and apparel are vanilla need evaluators, not store types.
    public static class ShopConsumer
    {
        private static readonly MethodInfo FoodThoughts = typeof(FoodUtility).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "ThoughtsFromIngesting" && typeof(IEnumerable).IsAssignableFrom(m.ReturnType)
                && m.GetParameters().Any(p => p.ParameterType == typeof(Pawn)) &&
                m.GetParameters().All(p => p.ParameterType == typeof(Pawn) || p.ParameterType == typeof(Thing) ||
                    p.ParameterType == typeof(ThingDef) || p.IsOptional));
        private static bool foodThoughtsFailed;
        private static readonly Type OptimizeType = AccessTools.TypeByName("RimWorld.JobGiver_OptimizeApparel");
        private static readonly MethodInfo RawScore = OptimizeType == null ? null :
            AccessTools.Method(OptimizeType, "ApparelScoreRaw", new[] { typeof(Pawn), typeof(Apparel) });
        private static readonly MethodInfo Parts = AccessTools.Method(typeof(ApparelUtility), "HasPartsToWear", new[] { typeof(Pawn), typeof(ThingDef) });
        private static readonly MethodInfo Together = AccessTools.Method(typeof(ApparelUtility), "CanWearTogether",
            new[] { typeof(ThingDef), typeof(ThingDef), typeof(BodyDef) });
        private static bool apparelFailed;
        private static bool missingApparelAdapterLogged;

        private static float FoodMood(Pawn pawn, Thing food)
        {
            if (FoodThoughts == null || foodThoughtsFailed) return 0f;
            try
            {
                object[] args = FoodThoughts.GetParameters().Select(p =>
                    p.ParameterType == typeof(Pawn) ? (object)pawn :
                    p.ParameterType == typeof(Thing) ? food :
                    p.ParameterType == typeof(ThingDef) ? food.def : p.DefaultValue).ToArray();
                var thoughts = FoodThoughts.Invoke(null, args) as IEnumerable;
                if (thoughts == null) return 0f;
                float mood = 0f;
                foreach (var entry in thoughts)
                {
                    ThoughtDef thought = entry as ThoughtDef ?? Member(entry, "thought") as ThoughtDef;
                    int stage = Member(entry, "stageIndex") is int index ? index : 0;
                    if (thought?.stages != null && stage >= 0 && stage < thought.stages.Count)
                        mood += thought.stages[stage].baseMoodEffect;
                }
                return mood;
            }
            catch (Exception e)
            {
                foodThoughtsFailed = true;
                Log.Warning("[PrivateProperty] Food opinion helper unavailable: " + e.GetBaseException().Message);
                return 0f;
            }
        }

        internal static float FoodValue(Pawn pawn, Thing thing)
        {
            if (thing == null || !thing.def.IsNutritionGivingIngestible || thing.def.IsDrug ||
                thing.def.ingestible == null || !FoodUtility.WillEat(pawn, thing)) return 0f;
            float nutrition = Mathf.Max(0.01f, thing.GetStatValue(StatDefOf.Nutrition));
            float need = (1f - pawn.needs.food.CurLevelPercentage) * pawn.needs.food.MaxLevel;
            float satisfaction = Mathf.Clamp01(nutrition / Mathf.Max(0.05f, need));
            float preference = Mathf.Clamp(1f + FoodMood(pawn, thing) * .05f, 0.05f, 2.5f);
            if (thing.def.ingestible.preferability >= FoodPreferability.MealFine) preference *= 1.15f;
            return satisfaction * preference;
        }

        private static IEnumerable<KeyValuePair<ShopStore, Thing>> Available(Pawn pawn, int budget)
        {
            foreach (ShopStore shop in StorageRoles.ShopStores(pawn.Map))
            {
                if (!shop.IsOpen || shop.Owner == pawn) continue;
                foreach (Thing t in shop.Stock())
                {
                    if (ShopUtility.UnitPrice(shop, t) > budget) continue;
                    yield return new KeyValuePair<ShopStore, Thing>(shop, t);
                }
            }
        }

        // If a normal vanilla food job can satisfy the need, keep it unless a paid alternative
        // has clearly greater utility. No store = the original job, unmodified.
        public static Job FoodJob(Pawn pawn, Job original)
        {
            if (!ShopUtility.EligibleBuyer(pawn) || pawn.needs?.food == null ||
                pawn.needs.food.CurLevelPercentage > 0.65f) return null;
            if (pawn.inventory.innerContainer.Any(t => t.def.IsNutritionGivingIngestible && !t.def.IsDrug && FoodUtility.WillEat(pawn, t)))
                return null;
            if (original != null && original.def != JobDefOf.Ingest) return null;
            int budget = GameComponent_Bank.Instance?.Balance(pawn, ThingDefOf.Silver) ?? 0;
            if (budget <= 0) return null;
            Thing vanilla = original?.targetA.Thing;
            float best = vanilla == null ? 0f : FoodValue(pawn, vanilla) * 1.05f;
            Thing selected = null;
            int count = 0;
            foreach (var offer in Available(pawn, budget))
            {
                Thing t = offer.Value;
                if (t.def.ingestible == null || t.def.ingestible.preferability < FoodPreferability.MealSimple) continue;
                int price = ShopUtility.UnitPrice(offer.Key, t);
                float utility = ConsumerPreferences.Score(pawn, t, price, budget, offer.Key);
                if (utility <= best || !pawn.CanReserve(t) || !pawn.CanReach(t, PathEndMode.Touch, Danger.Some)) continue;
                float nut = Mathf.Max(0.05f, t.GetStatValue(StatDefOf.Nutrition));
                int needed = Mathf.Clamp(Mathf.CeilToInt((1f - pawn.needs.food.CurLevelPercentage) * pawn.needs.food.MaxLevel / nut), 1, 3);
                count = Mathf.Min(needed, t.stackCount, budget / price);
                if (count < 1) continue;
                best = utility;
                selected = t;
            }
            // Same need scoring, local and visiting offers compete; preserve free vanilla choice.
            long externalBudget = ExternalJobs.PersonalBudget(pawn);
            Pawn visitor = null;
            foreach (var offer in externalBudget > 0 ? ExternalJobs.Offers(pawn, t => t.def.IsNutritionGivingIngestible && !t.def.IsDrug) : Enumerable.Empty<(Pawn trader, Thing item, int price)>())
            {
                Thing t = offer.item;
                if (offer.price > externalBudget || t.def.ingestible == null || t.def.ingestible.preferability < FoodPreferability.MealSimple) continue;
                float utility = ConsumerPreferences.Score(pawn, t, offer.price, budget);
                if (utility <= best) continue;
                float nut = Mathf.Max(.05f, t.GetStatValue(StatDefOf.Nutrition));
                int needed = Mathf.Clamp(Mathf.CeilToInt((1f - pawn.needs.food.CurLevelPercentage) * pawn.needs.food.MaxLevel / nut), 1, 3);
                int units = (int)Math.Min(Math.Min(needed, t.stackCount), externalBudget / offer.price);
                if (units <= 0) continue;
                best = utility; selected = t; visitor = offer.trader; count = units;
            }
            return selected == null ? null : visitor == null ? ShopUtility.MakeShoppingJob(selected, count, false) :
                ExternalJobs.PersonalJob(visitor, selected, count);
        }

        private static object Member(object instance, string name)
        {
            if (instance == null) return null;
            Type type = instance.GetType();
            return AccessTools.Property(type, name)?.GetValue(instance, null) ??
                AccessTools.Field(type, name)?.GetValue(instance);
        }

        // Policy, locked/forced apparel and body-part eligibility are hard constraints.
        // Missing vanilla adapter means no autonomous apparel shopping, not a bypass.
        internal static float ApparelGain(Pawn pawn, Apparel item)
        {
            if (apparelFailed || RawScore == null || !RawScore.IsStatic || Parts == null || Together == null ||
                pawn.apparel == null || pawn.story?.traits == null || pawn.story.traits.HasTrait(TraitDefOf.Nudist)) return 0f;
            try
            {
                object outfits = Member(pawn, "outfits") ?? Member(pawn, "apparelPolicy") ?? Member(pawn, "apparelPolicyTracker");
                object policy = Member(outfits, "CurrentApparelPolicy") ?? Member(outfits, "CurrentOutfit");
                ThingFilter filter = Member(policy, "filter") as ThingFilter;
                if (filter == null || !filter.Allows(item) || !(bool)Parts.Invoke(null, new object[] { pawn, item.def })) return 0f;
                object forced = Member(outfits, "forcedHandler");
                MethodInfo forcedMethod = forced == null ? null : AccessTools.Method(forced.GetType(), "IsForced", new[] { typeof(Apparel) });
                MethodInfo locked = AccessTools.Method(pawn.apparel.GetType(), "IsLocked", new[] { typeof(Apparel) });
                if (forcedMethod == null || locked == null) return 0f;
                float gain = Convert.ToSingle(RawScore.Invoke(null, new object[] { pawn, item }));
                var replaced = new List<Apparel>();
                foreach (Apparel worn in pawn.apparel.WornApparel)
                {
                    if ((bool)Together.Invoke(null, new object[] { worn.def, item.def, pawn.RaceProps.body })) continue;
                    if ((bool)forcedMethod.Invoke(forced, new object[] { worn }) ||
                        (bool)locked.Invoke(pawn.apparel, new object[] { worn })) return 0f;
                    replaced.Add(worn);
                    gain -= Convert.ToSingle(RawScore.Invoke(null, new object[] { pawn, worn }));
                    // A replacement for tattered apparel has additional urgency.
                    if (worn.MaxHitPoints > 0 && worn.HitPoints * 2 <= worn.MaxHitPoints &&
                        item.MaxHitPoints > 0 && item.HitPoints * 2 > item.MaxHitPoints) gain += 0.25f;
                }
                return gain + ConsumerPreferences.ThermalGain(pawn, item, replaced);
            }
            catch (Exception e)
            {
                apparelFailed = true;
                Log.Warning("[PrivateProperty] Apparel evaluation unavailable: " + e.GetBaseException().Message);
                return 0f;
            }
        }

        public static Job ApparelJob(Pawn pawn)
        {
            if (!ShopUtility.EligibleBuyer(pawn)) return null;
            int budget = GameComponent_Bank.Instance?.Balance(pawn, ThingDefOf.Silver) ?? 0;
            if (budget <= 0) return null;
            // Do not repeatedly buy clothing that is already in the buyer's inventory.
            if (pawn.inventory.innerContainer.OfType<Apparel>().Any(t => ApparelGain(pawn, t) > 0.05f)) return null;
            if (RawScore == null || Parts == null || Together == null)
            {
                if (!missingApparelAdapterLogged)
                {
                    missingApparelAdapterLogged = true;
                    Log.Warning("[PrivateProperty] Missing vanilla apparel scoring adapter; autonomous clothing purchases disabled.");
                }
                return null;
            }
            float best = 0.08f;
            Apparel selected = null;
            foreach (var offer in Available(pawn, budget))
            {
                if (!(offer.Value is Apparel item)) continue;
                int price = ShopUtility.UnitPrice(offer.Key, item);
                float gain = ConsumerPreferences.Score(pawn, item, price, budget, offer.Key);
                if (gain <= best || !pawn.CanReserve(item) || !pawn.CanReach(item, PathEndMode.Touch, Danger.Some)) continue;
                best = gain;
                selected = item;
            }
            Pawn visitor = null;
            long externalBudget = ExternalJobs.PersonalBudget(pawn);
            foreach (var offer in externalBudget > 0 ? ExternalJobs.Offers(pawn, t => t is Apparel) : Enumerable.Empty<(Pawn trader, Thing item, int price)>())
            {
                if (!(offer.item is Apparel item) || offer.price > externalBudget) continue;
                float gain = ConsumerPreferences.Score(pawn, item, offer.price, budget);
                if (gain <= best) continue;
                best = gain; selected = item; visitor = offer.trader;
            }
            return selected == null ? null : visitor == null ? ShopUtility.MakeShoppingJob(selected, 1, true) :
                ExternalJobs.PersonalJob(visitor, selected, 1);
        }

        internal static bool WantsApparelDef(Pawn pawn, ThingDef def)
        {
            if (def?.apparel == null || pawn?.apparel == null || ConsumerPreferences.Trait(pawn, "Nudist")) return false;
            try
            {
                object tracker = Member(pawn, "outfits") ?? Member(pawn, "apparelPolicy") ?? Member(pawn, "apparelPolicyTracker");
                var filter = Member(Member(tracker, "CurrentApparelPolicy") ?? Member(tracker, "CurrentOutfit"), "filter") as ThingFilter;
                if (filter?.Allows(def) != true || Parts == null || !(bool)Parts.Invoke(null, new object[] { pawn, def })) return false;
                var climate = ConsumerPreferences.Climate(pawn);
                return pawn.apparel.WornApparel.Any(a => a.def == def && a.MaxHitPoints > 0 && a.HitPoints * 2 <= a.MaxHitPoints) ||
                    climate.cold > 0 && ConsumerPreferences.Base(def, "Insulation_Cold") > 0 ||
                    climate.heat > 0 && ConsumerPreferences.Base(def, "Insulation_Heat") > 0;
            }
            catch (Exception) { return false; }
        }

        public static Job DrugJob(Pawn pawn)
        {
            if (!ShopUtility.EligibleBuyer(pawn) || !ConsumerPreferences.DrugOpportunity(pawn)) return null;
            int budget = GameComponent_Bank.Instance?.Balance(pawn, ThingDefOf.Silver) ?? 0;
            if (budget <= 0) return null;
            float best = 0f; Thing selected = null; Pawn visitor = null;
            foreach (var offer in Available(pawn, budget))
            {
                Thing t = offer.Value;
                if (!ConsumerPreferences.WantsDrug(pawn, t) || !pawn.CanReserve(t) || !pawn.CanReach(t, PathEndMode.Touch, Danger.Some)) continue;
                float score = ConsumerPreferences.Score(pawn, t, ShopUtility.UnitPrice(offer.Key, t), budget, offer.Key);
                if (score > best) { best = score; selected = t; }
            }
            long externalBudget = ExternalJobs.PersonalBudget(pawn);
            if (externalBudget > 0)
                foreach (var offer in ExternalJobs.Offers(pawn, t => ConsumerPreferences.WantsDrug(pawn, t)))
                {
                    if (offer.price > externalBudget) continue;
                    float score = ConsumerPreferences.Score(pawn, offer.item, offer.price, budget);
                    if (score > best) { best = score; selected = offer.item; visitor = offer.trader; }
                }
            return selected == null ? null : visitor == null ? ShopUtility.MakeShoppingJob(selected, 1, false) : ExternalJobs.PersonalJob(visitor, selected, 1);
        }
        public static bool WantsApparel(Pawn pawn, Thing item) => item is Apparel ap && ApparelGain(pawn, ap) > 0.05f;

        public static void WearPurchased(Pawn pawn, Thing purchased)
        {
            if (!(purchased is Apparel ap) || !WantsApparel(pawn, ap) || !pawn.inventory.innerContainer.Contains(ap)) return;
            Apparel detached = pawn.inventory.innerContainer.Take(ap, 1) as Apparel;
            if (detached == null) return;
            try
            {
                pawn.apparel.Wear(detached, true);
            }
            catch (Exception e)
            {
                Log.Warning("[PrivateProperty] Purchased clothing could not be worn: " + e.GetBaseException().Message);
            }
            if (!detached.Destroyed && !detached.Spawned && detached.holdingOwner == null)
                if (!pawn.inventory.innerContainer.TryAdd(detached, false))
                    GenPlace.TryPlaceThing(detached, pawn.Position, pawn.Map, ThingPlaceMode.Near);
        }
    }
}
