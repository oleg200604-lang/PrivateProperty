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
    // One score for need jobs and demand sampling. All values are relative estimates, not forced uses.
    internal static class ConsumerPreferences
    {
        private static StatDef Stat(string name) => DefDatabase<StatDef>.GetNamedSilentFail(name);
        private static float Finite(float v, float fallback = 0f) => float.IsNaN(v) || float.IsInfinity(v) ? fallback : v;
        internal static float Actual(Thing t, string name)
        {
            var def = Stat(name);
            if (t == null || def == null) return 0f;
            try { return Finite(t.GetStatValue(def)); } catch (Exception) { return 0f; }
        }
        internal static float Base(ThingDef t, string name, float fallback = 0f)
        {
            var stat = Stat(name);
            return stat == null ? fallback : Finite(t?.statBases?.FirstOrDefault(s => s.stat == stat)?.value ?? fallback, fallback);
        }
        internal static (float cold, float heat) Climate(Pawn pawn)
        {
            if (pawn?.Map == null) return (0f, 0f);
            float outside = Finite(pawn.Map.mapTemperature.OutdoorTemp, 21f);
            float min = Actual(pawn, "ComfyTemperatureMin"), max = Actual(pawn, "ComfyTemperatureMax");
            if (max <= min) return (0f, 0f);
            // A small comfort buffer anticipates outdoor work. The observed recent low/high avoids noon/night oscillations.
            var days = GameComponent_Market.Instance?.DemandHistory(pawn.Map).Take(3).Where(d => d.hasTemperature).ToList();
            float low = days == null || days.Count == 0 ? outside : Mathf.Min(outside, days.Min(d => d.lowTemperature));
            float high = days == null || days.Count == 0 ? outside : Mathf.Max(outside, days.Max(d => d.highTemperature));
            return (Mathf.Clamp(min + 4f - low, 0f, 40f), Mathf.Clamp(high - max + 4f, 0f, 40f));
        }
        // Definition-level estimate for a missing item only, without generating a Thing or assuming its stuff.
        internal static float ApparelDefFit(Pawn pawn, ThingDef def)
        {
            if (def?.apparel == null) return 0f;
            var need = Climate(pawn);
            return Mathf.Min(need.cold, Mathf.Max(0, Base(def, "Insulation_Cold"))) +
                Mathf.Min(need.heat, Mathf.Max(0, Base(def, "Insulation_Heat")));
        }
        internal static float ThermalGain(Pawn pawn, Apparel item, IEnumerable<Apparel> replaced)
        {
            var need = Climate(pawn);
            float cold = Actual(item, "Insulation_Cold") - replaced.Sum(a => Actual(a, "Insulation_Cold"));
            float heat = Actual(item, "Insulation_Heat") - replaced.Sum(a => Actual(a, "Insulation_Heat"));
            // Reward reducing a real deficit, and penalize making it worse. No preference for infinite insulation.
            return .045f * (Mathf.Clamp(cold, -need.cold, need.cold) + Mathf.Clamp(heat, -need.heat, need.heat));
        }
        internal static bool Trait(Pawn p, string name)
        {
            var d = DefDatabase<TraitDef>.GetNamedSilentFail(name);
            return d != null && p?.story?.traits?.HasTrait(d) == true;
        }
        internal static float ChemicalInterest(Pawn pawn)
        {
            var def = DefDatabase<TraitDef>.GetNamedSilentFail("DrugDesire");
            int degree = def == null || pawn?.story?.traits == null ? 0 : pawn.story.traits.GetTrait(def)?.Degree ?? 0;
            return degree >= 2 || Trait(pawn, "ChemicalFascination") ? 1.8f :
                degree == 1 || Trait(pawn, "ChemicalInterest") ? 1.4f : 1f;
        }
        // Stable six-hour opportunity; chemical-interest pawns check more frequently,
        // without changing vanilla consumption rules or drawing RNG on each think-tree call.
        internal static bool DrugOpportunity(Pawn pawn)
        {
            if (pawn == null) return false;
            uint bucket = (uint)(Find.TickManager.TicksGame / (6 * GenDate.TicksPerHour));
            uint hash = unchecked((uint)pawn.thingIDNumber * 2654435761u + bucket * 2246822519u);
            hash ^= hash >> 16;
            return hash % 100 < (uint)Mathf.Min(100f, 55f * ChemicalInterest(pawn));
        }
        // Only replenish drugs vanilla explicitly permits this pawn to carry. Never schedule ingestion or bypass policies.
        internal static bool WantsDrug(Pawn pawn, Thing t)
        {
            if (pawn == null || t == null || !t.def.IsDrug || pawn.inventory == null ||
                pawn.inventory.innerContainer.Any(x => x.def == t.def)) return false;
            try
            {
                object tracker = AccessTools.Field(typeof(Pawn), "drugs")?.GetValue(pawn) ??
                    AccessTools.Property(typeof(Pawn), "drugs")?.GetValue(pawn);
                if (tracker == null) return false;
                var method = tracker.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(m => m.Name == "AllowedToTakeToInventory" && m.ReturnType == typeof(bool) &&
                        m.GetParameters().Length >= 1 && (m.GetParameters()[0].ParameterType == typeof(ThingDef) ||
                        m.GetParameters()[0].ParameterType == typeof(Thing)) && m.GetParameters().Skip(1).All(p => p.IsOptional));
                if (method == null) return false;
                var args = new[] { method.GetParameters()[0].ParameterType == typeof(ThingDef) ? (object)t.def : t }
                    .Concat(method.GetParameters().Skip(1).Select(p => p.DefaultValue)).ToArray();
                return (bool)method.Invoke(tracker, args);
            }
            catch (Exception) { return false; }
        }
        internal static float Value(Pawn pawn, Thing t)
        {
            if (t == null) return 0;
            if (t.def.IsDrug) return WantsDrug(pawn, t) ? ChemicalInterest(pawn) : 0f;
            if (t is Apparel a) return Mathf.Max(0f, ShopConsumer.ApparelGain(pawn, a));
            return ShopConsumer.FoodValue(pawn, t);
        }
        internal static float Score(Pawn pawn, Thing t, int price, int budget, ShopStore shop = null, int units = 1, float missing = -1f)
        {
            float value;
            using (RetailCheck.Enter(pawn, shop, t)) value = t != null && t.def.IsNutritionGivingIngestible && !t.def.IsDrug
                ? ShopConsumer.FoodValue(pawn, t, units, missing) : Value(pawn, t);
            if (value <= 0f) return 0f;
            float service = shop?.Attractiveness(pawn) ?? 1f;
            float distance = shop == null || !t.Spawned ? 1f :
                1f / (1f + .003f * (Math.Abs(pawn.Position.x - t.Position.x) + Math.Abs(pawn.Position.z - t.Position.z)));
            float totalPrice = (float)((long)Math.Max(0, price) * Math.Max(1, units));
            float denominator = 1f + 2f * totalPrice / Mathf.Max(1f, budget);
            if (!(t is Apparel) && !t.def.IsDrug)
            {
                float hunger = pawn.needs?.food?.CurLevelPercentage ?? .65f;
                denominator += totalPrice / Mathf.Lerp(100f, 40f, Mathf.Clamp01(hunger / .65f));
            }
            return value * service * distance / denominator;
        }
        internal static float RoomAppeal(ShopStore shop)
        {
            if (shop?.Map == null || shop.parent?.GetSlotGroup() == null) return 1f;
            try
            {
                float sum = 0; int n = 0;
                foreach (var group in shop.parent.GetSlotGroup().CellsList.GroupBy(c => c.GetRoom(shop.Map)))
                {
                    Room room = group.Key; int cells = group.Count();
                    float score = 1f;
                    if (room != null && room.ProperRoom && !room.PsychologicallyOutdoors)
                    {
                        float impress = Finite(room.GetStat(RoomStatDefOf.Impressiveness));
                        var beauty = DefDatabase<RoomStatDef>.GetNamedSilentFail("Beauty");
                        var clean = DefDatabase<RoomStatDef>.GetNamedSilentFail("Cleanliness");
                        score += Mathf.Clamp((impress - 40f) / 300f, -.15f, .22f);
                        if (beauty != null) score += Mathf.Clamp(Finite(room.GetStat(beauty)) / 20f, -.12f, .15f);
                        if (clean != null) score += Mathf.Clamp(Finite(room.GetStat(clean)) * .12f, -.22f, .08f);
                    }
                    sum += Mathf.Clamp(score, .65f, 1.45f) * cells; n += cells;
                }
                return n == 0 ? 1f : sum / n;
            }
            catch (Exception) { return 1f; }
        }
        internal static float PersonalAppeal(Pawn pawn, float room)
        {
            float weight = Trait(pawn, "Ascetic") ? .25f : Trait(pawn, "Greedy") || Trait(pawn, "Jealous") ? 1.25f : 1f;
            return Mathf.Clamp(1f + (room - 1f) * weight, .6f, 1.6f);
        }
        // Soft signal only: actual recipe compatibility, own stock, cost and affordability remain hard constraints.
        internal static float MaterialPreference(DemandRow row, ThingDef product, ThingDef stuff)
        {
            if (row == null || row.preferenceCount <= 0 || product?.apparel == null || stuff?.stuffProps == null ||
                product.stuffCategories == null || stuff.stuffProps.categories == null ||
                !stuff.stuffProps.categories.Any(c => product.stuffCategories.Contains(c))) return 1f;
            float cold = row.coldWish / row.preferenceCount, heat = row.heatWish / row.preferenceCount;
            float coldFactor = Base(stuff, "StuffPower_Insulation_Cold", 1f);
            float heatFactor = Base(stuff, "StuffPower_Insulation_Heat", 1f);
            float observed = row.preferredStuff == stuff ? .15f : 0;
            return Mathf.Clamp(1f + observed + .025f * (cold * (coldFactor - 1f) + heat * (heatFactor - 1f)), .65f, 1.8f);
        }
    }

    [HarmonyPatch]
    internal static class Patch_DrugPolicyShopping
    {
        static IEnumerable<MethodBase> Targets()
        {
            foreach (string name in new[] { "JobGiver_MoveDrugsToInventory", "JobGiver_SatisfyChemicalNeed", "JobGiver_TakeDrugsForDrugPolicy" })
            {
                Type type = AccessTools.TypeByName("RimWorld." + name);
                var method = type == null ? null : AccessTools.Method(type, "TryGiveJob", new[] { typeof(Pawn) });
                if (method != null && method.DeclaringType == type) yield return method;
            }
        }
        static bool Prepare() => Targets().Any();
        static IEnumerable<MethodBase> TargetMethods() => Targets();
        static void Postfix(Pawn __0, ref Job __result)
        {
            if (__result != null || !ShopUtility.EligibleBuyer(__0) || !ShoppingPoll.ShouldCheck(__0)) return;
            __result = ShopConsumer.DrugJob(__0);
        }
    }
}
