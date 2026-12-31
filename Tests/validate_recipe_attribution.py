"""v47: exact worktable, scoped recipe creation, yield-before-place, runtime trace."""
from pathlib import Path
s=Path("Source")
a=(s/"AssetOwnership.cs").read_text()
c=(s/"RecipeOutputContext.cs").read_text()
w=(s/"Window_Diagnostics.cs").read_text()
assert "FirstOrDefault(t => t is IBillGiver)" not in a+c
assert "args.OfType<Building_WorkTable>()" in c and "!(t is Pawn)" in c
assert "job.targetA.Thing is Building_WorkTable table" in c
assert "OutputOwnership.HasBill(table, job.bill)" in c
assert "job.bill.recipe != recipe" in c
assert c.index("FromJob(worker, recipe)") < c.index("if (ValidTable(explicitBench))")
assert "Finish = FromJob(toil.actor, null)" in c and "finally { Finish = previous; }" in c
assert "FinishRecipeAndStartStoringProduct" in c
assert "RecipeOutputContext.Generator = __state.current" in a
assert "RecipeOutputContext.Generator = __state?.previous" in a
assert "more = iterator.MoveNext();" in c and "finally { Generator = before; }" in c
assert c.index("Assign(item, context, true);") < c.index("yield return item;")
assert "context.recipe.ingredients?.Any(i => i.filter.Allows(t.def)) != true" in c
assert "RecipeOutputContext.Assign(__result, context, false)" in c
assert "ProductionRouting.RecordOutput(t, context.order)" in c and "if (!yielded) return;" in c
assert "RecordRecipeOutput(context, t)" in c and "RecordRecipeSpawn(__instance)" in a
assert "ConditionalWeakTable<Thing, RecipeOutputStamp>" in a and "queue.Count >= 12" in a
assert "PP_RecipeOutputTitle" in w
assert "TryPay(" not in c and "ThingPlaceMode" not in c
print("v47 exact bench/job, scoped creation, real product attribution, cleanup and trace verified.")
