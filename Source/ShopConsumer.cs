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

        internal static bool BabyFood(ThingDef def) => def?.defName == "BabyFood";
        internal static bool RoutineFood(Pawn pawn, ThingDef def) =>
            !BabyFood(def) || pawn?.DevelopmentalStage == DevelopmentalStage.Baby;

        internal static float FoodPreference(Pawn pawn, ThingDef def)
        {
            if (def?.ingestible == null) return 0f;
            // Real stock can still be eaten in a pinch. A cheap but unpleasant food
            // should not outrank a comparable normal meal automatically.
            if (!RoutineFood(pawn, def)) return .15f;
            var pref = def.ingestible.preferability;
            if (pref < FoodPreferability.MealSimple) return .75f;
            if (pref >= FoodPreferability.MealFine)
                return 1f + .15f * EconomicBehavior.Factor(pawn, EconomicFactor.FoodQuality);
            return 1f;
        }

        internal static float FoodValue(Pawn pawn, Thing thing, int units = 1, float missing = -1f)
        {
            if (pawn?.needs?.food == null || thing == null || !thing.def.IsNutritionGivingIngestible || thing.def.IsDrug ||
                thing.def.ingestible == null || !FoodUtility.WillEat(pawn, thing)) return 0f;
            float nutrition = Mathf.Max(0f, thing.GetStatValue(StatDefOf.Nutrition));
            float need = missing >= 0f ? missing : MissingNutrition(pawn);
            float satisfaction = Mathf.Clamp01(nutrition * Math.Max(0, units) / Mathf.Max(0.001f, need));
            float preference = Mathf.Clamp(1f + FoodMood(pawn, thing) * .05f, 0.05f, 2.5f);
            return satisfaction * preference * FoodPreference(pawn, thing.def);
        }

        private static IEnumerable<KeyValuePair<ShopStore, Thing>> Available(Pawn pawn, int budget)
        {
            foreach (ShopStore shop in StorageRoles.ShopStores(pawn.Map))
            {
                if (!shop.IsOpen || shop.Owner == pawn) continue;
                foreach (Thing t in shop.Stock())
                {
                    if (ShopUtility.UnitPrice(shop, t) > budget || SupplierCompetition.RetailAvailable(shop, t) <= 0) continue;
                    yield return new KeyValuePair<ShopStore, Thing>(shop, t);
                }
            }
        }

        internal static bool Hungry(Pawn pawn) => pawn?.needs?.food != null &&
            pawn.needs.food.CurLevelPercentage <= .65f;

        internal static float MissingNutrition(Pawn pawn) =>
            Mathf.Max(.05f, (1f - pawn.needs.food.CurLevelPercentage) * pawn.needs.food.MaxLevel);

        // A single edible object is not automatically an adequate meal.
        internal static float CarriedNutrition(Pawn pawn)
        {
            if (pawn?.inventory == null || pawn.needs?.food == null) return 0f;
            float amount = 0f;
            foreach (Thing t in pawn.inventory.innerContainer)
            {
                Pawn owner = AssetOwnership.OwnerOf(t);
                if ((owner == null || owner == pawn) && FoodValue(pawn, t) > 0f)
                    amount += Mathf.Max(0f, t.GetStatValue(StatDefOf.Nutrition)) * t.stackCount;
            }
            return amount;
        }
        internal static bool HasEnoughCarriedFood(Pawn pawn) => pawn?.needs?.food != null &&
            CarriedNutrition(pawn) >= MissingNutrition(pawn);

        internal static int FoodUnitsNeeded(Pawn pawn, Thing food, float remaining = -1f)
        {
            float missing = remaining >= 0f ? remaining : Mathf.Max(0f, MissingNutrition(pawn) - CarriedNutrition(pawn));
            return Mathf.Clamp(Mathf.CeilToInt(missing / Mathf.Max(.001f, food.GetStatValue(StatDefOf.Nutrition))),
                1, Mathf.Max(1, food.def.stackLimit));
        }

        internal static float FoodOfferValue(Pawn pawn, Thing t, ShopStore shop)
        {
            if (shop == null && ProductionRecovery.ReservedFood(t, pawn)) return 0f;
            using (RetailCheck.Enter(pawn, shop, t)) return FoodValue(pawn, t);
        }

        private static bool IsFreeFood(Pawn pawn, Thing t)
        {
            if (t == null || t.Destroyed || FoodValue(pawn, t) <= 0f ||
                !AssetOwnership.CanUse(t, pawn) || ProductionRecovery.ReservedFood(t, pawn)) return false;
            if (!t.Spawned) return pawn.inventory?.innerContainer.Contains(t) == true;
            return t.Map == pawn.Map && !t.IsForbidden(pawn) && !ShopUtility.BlockOrdinaryUse(t, pawn) &&
                !BankUtility.IsInVault(t) && pawn.CanReserve(t) && pawn.CanReach(t, PathEndMode.Touch, Danger.Some);
        }

        // Work fallback is deliberately conservative: only very hungry pawns whose food hook
        // has not evaluated recently, and no usable free food found. Never supersedes emergencies.
        internal static Job FoodFallback(Pawn pawn)
        {
            if (!ShopUtility.EligibleBuyer(pawn) || pawn.needs?.food == null ||
                pawn.needs.food.CurLevelPercentage > .30f || !FoodShoppingTrace.ShouldFallback(pawn)) return null;
            if (HasEnoughCarriedFood(pawn)) return NoFoodJob(pawn, "PP_FoodTraceInventory".Translate());
            foreach (Thing t in pawn.Map.listerThings.AllThings)
            {
                if (t.def.IsNutritionGivingIngestible && IsFreeFood(pawn, t))
                    return NoFoodJob(pawn, "PP_FoodTraceFree".Translate());
                // Leave paste dispensers, including custom variants using the vanilla class, to vanilla.
                if (t is Building_NutrientPasteDispenser && !t.IsForbidden(pawn) &&
                    pawn.CanReach(t, PathEndMode.Touch, Danger.Some))
                    return NoFoodJob(pawn, "PP_FoodTraceFree".Translate());
            }
            return FoodJob(pawn, null);
        }

        private static Job NoFoodJob(Pawn pawn, string reason)
        {
            FoodShoppingTrace.Decision(pawn, reason);
            return null;
        }

        public static Job FoodJob(Pawn pawn, Job original)
        {
            if (!ShopUtility.EligibleBuyer(pawn) || !Hungry(pawn)) return null;
            if (HasEnoughCarriedFood(pawn))
                return NoFoodJob(pawn, "PP_FoodTraceInventory".Translate());
            bool emergencyFood = pawn.needs.food.CurLevelPercentage <= .30f;
            int budget = (int)TransactionBudget.Available(pawn, emergencyFood: emergencyFood);
            if (budget <= 0) return NoFoodJob(pawn, "PP_FoodTraceMoney".Translate());
            if (!BankUtility.Backed(ThingDefOf.Silver)) return NoFoodJob(pawn, "PP_ShopUnbacked".Translate());
            // Only a genuinely usable free ingest target competes against a paid offer.
            // A vanilla desperate attempt to eat listed stock, or a search/hunt fallback, is NOT free food.
            Thing vanilla = original?.def == JobDefOf.Ingest ? original.targetA.Thing : null;
            bool free = IsFreeFood(pawn, vanilla);
            float missing = Mathf.Max(.001f, MissingNutrition(pawn) - CarriedNutrition(pawn));
            float best = free ? ConsumerPreferences.Score(pawn, vanilla, 0, budget, units: Math.Min(vanilla.stackCount,
                FoodUnitsNeeded(pawn, vanilla, missing)), missing: missing) * 1.05f : 0f;
            Thing selected = null;
            int count = 0, listed = 0, edible = 0, affordable = 0, reachable = 0;
            foreach (ShopStore shop in StorageRoles.ShopStores(pawn.Map))
            {
                if (!shop.IsOpen || shop.Owner == pawn) continue;
                foreach (Thing t in shop.Stock())
                {
                    if (!shop.Lists(t) || !t.def.IsNutritionGivingIngestible || t.def.IsDrug) continue;
                    listed++;
                    if (FoodOfferValue(pawn, t, shop) <= 0f) continue;
                    edible++;
                    int price = ShopUtility.UnitPrice(shop, t);
                    if (price > budget) continue;
                    int needed = FoodUnitsNeeded(pawn, t);
                    int units = Mathf.Min(needed, SupplierCompetition.RetailAvailable(shop, t), budget / price);
                    if (units < 1 || ShopUtility.PurchaseProblem(pawn, shop, t, units) != null) continue;
                    affordable++;
                    if (!ShopUtility.CanVisitOffer(pawn, shop, t, units)) continue;
                    reachable++;
                    float utility = ConsumerPreferences.Score(pawn, t, price, budget, shop, units, missing);
                    if (utility <= best) continue;
                    best = utility; selected = t; count = units;
                }
            }
            // Same need scoring for visiting offers. Food policy and real external budget still constrain buys.
            long externalBudget = ExternalJobs.PersonalBudget(pawn, emergencyFood);
            Pawn visitor = null;
            foreach (var offer in externalBudget > 0 ? ExternalJobs.Offers(pawn, t => t.def.IsNutritionGivingIngestible && !t.def.IsDrug) : Enumerable.Empty<(Pawn trader, Thing item, int price)>())
            {
                Thing t = offer.item;
                if (FoodValue(pawn, t) <= 0f || offer.price > externalBudget) continue;
                int needed = FoodUnitsNeeded(pawn, t);
                int units = (int)Math.Min(Math.Min(needed, t.stackCount), externalBudget / offer.price);
                if (units <= 0) continue;
                float utility = ConsumerPreferences.Score(pawn, t, offer.price, budget, units: units, missing: missing);
                if (utility <= best) continue;
                best = utility; selected = t; visitor = offer.trader; count = units;
            }
            if (selected == null)
            {
                if (free) return NoFoodJob(pawn, "PP_FoodTraceFree".Translate());
                return NoFoodJob(pawn, "PP_FoodTraceOffers".Translate(listed, edible, affordable, reachable));
            }
            FoodShoppingTrace.Decision(pawn, "PP_FoodTraceSelected".Translate(selected.LabelCap, count));
            return visitor == null ? ShopUtility.MakeShoppingJob(selected, count, false) : ExternalJobs.PersonalJob(visitor, selected, count);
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
            int budget = (int)TransactionBudget.Available(pawn);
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
            int budget = (int)TransactionBudget.Available(pawn);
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
