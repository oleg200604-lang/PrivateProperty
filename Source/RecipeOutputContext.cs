using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Recipe identity, not pawn/plot proximity. Both scopes exist only during
    // synchronous vanilla recipe execution, and are restored on failure.
    internal static class RecipeOutputContext
    {
        internal sealed class Context
        {
            internal Thing bench;
            internal Pawn worker, owner;
            internal Bill bill;
            internal RecipeDef recipe;
            internal ProductionOrder order;
            internal Map map;
            internal string source;
        }

        [ThreadStatic] internal static Context Finish;
        [ThreadStatic] internal static Context Generator;

        private static bool ValidTable(Building_WorkTable bench) =>
            bench != null && bench.Spawned && !bench.Destroyed && bench.Faction == Faction.OfPlayer &&
            AssetOwnership.Trackable(bench);

        private static Context Make(Thing bench, Pawn worker, Bill bill, RecipeDef recipe, string source)
        {
            if (bench == null || !bench.Spawned || bench.Faction != Faction.OfPlayer ||
                !AssetOwnership.Trackable(bench) || recipe == null) return null;
            var order = ProductionRouting.ForBill(bench, bill, recipe);
            return new Context { bench = bench, worker = worker, bill = bill, recipe = recipe,
                owner = OutputOwnership.Resolve(bench, bill, recipe, worker, order), order = order,
                map = bench.Map, source = source };
        }

        // Exact executing DoBill: a pawn supports IBillGiver for surgery too,
        // but the physical worktable is the target of the current production bill.
        internal static Context FromJob(Pawn worker, RecipeDef recipe)
        {
            var job = worker?.CurJob;
            if (worker?.Faction != Faction.OfPlayer || job?.bill == null ||
                !(job.targetA.Thing is Building_WorkTable table) || !ValidTable(table) ||
                job.bill.recipe == null || (recipe != null && job.bill.recipe != recipe) ||
                !OutputOwnership.HasBill(table, job.bill)) return null;
            return Make(table, worker, job.bill, job.bill.recipe, "job");
        }

        internal static Context Resolve(object[] args)
        {
            if (Scribe.mode != LoadSaveMode.Inactive || args == null) return null;
            var recipe = args.OfType<RecipeDef>().FirstOrDefault();
            var explicitBench = args.OfType<Building_WorkTable>().FirstOrDefault();
            var explicitBill = args.OfType<Bill>().FirstOrDefault();
            // The worker is NEVER a candidate workbench, even when it implements IBillGiver.
            foreach (Pawn worker in args.OfType<Pawn>())
            {
                var job = FromJob(worker, recipe);
                if (job != null && (explicitBench == null || job.bench == explicitBench) &&
                    (explicitBill == null || explicitBill == job.bill)) return job;
            }

            // Nested recipe adapters may not forward every argument; allow a
            // pre-established exact bill only if no supplied identity conflicts.
            foreach (var context in new[] { Generator, Finish })
            {
                if (context == null || (recipe != null && context.recipe != recipe) ||
                    (explicitBench != null && explicitBench != context.bench) ||
                    (explicitBill != null && explicitBill != context.bill) ||
                    (args.OfType<Pawn>().Any() && !args.OfType<Pawn>().Contains(context.worker))) continue;
                return context;
            }

            Pawn actualWorker = args.OfType<Pawn>().FirstOrDefault();
            if (ValidTable(explicitBench))
            {
                Bill bill = OutputOwnership.HasBill(explicitBench, explicitBill) ? explicitBill : null;
                return Make(explicitBench, actualWorker, bill, recipe ?? bill?.recipe, "worktable");
            }

            // Preserve old non-worktable production, but not surgery on a Pawn
            // or an unrelated item from the recipe's ingredient arguments.
            Thing otherBench = args.OfType<Thing>().FirstOrDefault(t => !(t is Pawn) &&
                t.def.category == ThingCategory.Building && t is IBillGiver && AssetOwnership.Trackable(t));
            return otherBench == null ? null : Make(otherBench, actualWorker, explicitBill, recipe, "building");
        }

        internal static bool ExplicitProduct(Context context, Thing t) =>
            context?.recipe?.products?.Any(p => p.thingDef == t?.def) == true;

        // A generator-local creation hook is restricted to declared output defs,
        // and excludes defs that might be split from ingredients. The exact yielded
        // physical objects below remain authoritative, including special products.
        internal static bool EarlyProduct(Context context, Thing t) => t != null && !t.Destroyed &&
            ExplicitProduct(context, t) &&
            context.recipe.ingredients?.Any(i => i.filter.Allows(t.def)) != true;

        internal static void Assign(Thing t, Context context, bool yielded)
        {
            if (context == null || t == null || t.Destroyed || !AssetOwnership.Trackable(t)) return;
            AssetOwnership.SetOwner(t, context.owner);
            if (!yielded) return; // count only the real recipe result, not intermediate creation
            ProductionRouting.RecordOutput(t, context.order);
            GameComponent_Assets.Instance?.RecordRecipeOutput(context, t);
        }

        internal static IEnumerable<Thing> Wrap(IEnumerable<Thing> products, Context context)
        {
            using (var iterator = products.GetEnumerator())
            {
                while (true)
                {
                    bool more;
                    Thing item = null;
                    var before = Generator;
                    Generator = context;
                    try
                    {
                        more = iterator.MoveNext();
                        if (more) item = iterator.Current;
                    }
                    finally { Generator = before; }
                    if (!more) yield break;
                    Assign(item, context, true);
                    yield return item;
                }
            }
        }

        internal static Action WrapFinishAction(Toil toil, Action original)
        {
            if (original == null) return null;
            return () =>
            {
                var previous = Finish;
                Finish = FromJob(toil.actor, null);
                try { original(); }
                finally { Finish = previous; }
            };
        }
    }

    // Captures the exact executing bill from the vanilla finishing toil, before
    // GenRecipe can lose the worker/worktable arguments in a compatibility overload.
    [HarmonyPatch]
    public static class Patch_RecipeFinishToil
    {
        private static IEnumerable<MethodBase> Targets() => typeof(Toils_Recipe)
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m.Name == "FinishRecipeAndStartStoringProduct" && m.ReturnType == typeof(Toil));
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (Targets().Any()) return true;
            Log.Warning("[PrivateProperty] Recipe finish toil adapter unavailable; explicit recipe arguments still used.");
            return false;
        }
        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => Targets();
        public static void Postfix(Toil __result)
        {
            if (__result == null) return;
            __result.initAction = RecipeOutputContext.WrapFinishAction(__result, __result.initAction);
            __result.tickAction = RecipeOutputContext.WrapFinishAction(__result, __result.tickAction);
        }
    }

    [HarmonyPatch]
    public static class Patch_RecipeEarlyProduct
    {
        private static MethodBase Target() => AccessTools.Method(typeof(ThingMaker), "MakeThing",
            new[] { typeof(ThingDef), typeof(ThingDef) });
        [HarmonyPrepare]
        public static bool Prepare() => Target() != null;
        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target();
        public static void Postfix(Thing __result)
        {
            var context = RecipeOutputContext.Generator;
            if (RecipeOutputContext.EarlyProduct(context, __result))
                RecipeOutputContext.Assign(__result, context, false);
        }
    }

    // Optional direct hook on the actual product object where supported by the
    // loaded game API. Never infer ownership of arbitrary spawned objects.
    [HarmonyPatch]
    public static class Patch_RecipePostProcessProduct
    {
        private static IEnumerable<MethodBase> Targets() => typeof(GenRecipe)
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m.Name == "PostProcessProduct" && m.ReturnType == typeof(Thing));
        [HarmonyPrepare]
        public static bool Prepare() => Targets().Any();
        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => Targets();
        public static void Postfix(object[] __args, Thing __result)
        {
            var context = RecipeOutputContext.Resolve(__args);
            if (RecipeOutputContext.ExplicitProduct(context, __result))
                RecipeOutputContext.Assign(__result, context, false);
        }
    }
}
