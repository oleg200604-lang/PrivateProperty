"""v41 guardrails: work qualification, safe cancellation, and staples-first forecasting."""
from pathlib import Path
src = Path("Source")
a = (src / "AutoProduction.cs").read_text()
m = (src / "MarketDemand.cs").read_text()
w = (src / "ProductionWorkforce.cs").read_text()
d = (src / "Window_Diagnostics.cs").read_text()
assert "ProductionWorkforce.CanMake(area, bench, recipe" in a
assert "read.CanMake(area, bench, recipe" in a
assert "recipe.skillRequirements" in w and "requirement.minLevel" in w and "WorkIsActive(w)" in w
assert "area.Employees" in w and "area.Owner" in w
guard = a[a.index("private static bool BlockedByWorkforce"):a.index("internal static void Tick")]
for token in ("o.automatic", "o.delivered == 0", "o.ready == 0", "!o.InTransit", "!o.rawProduction", "!o.stockOnly", "o.buyerAreaId < 0", "SourceThings(o)", "child.InTransit"):
    assert token in guard, token
assert "BlockedByWorkforce(o, out string workforceWhy) && !HasPaidShipmentBelow(comp, o)" in a
assert "FoodSelection.BasicsFirst" in m and "FoodPriority.Rank(e.def, basicsFirst)" in m
assert "needBasic && FoodPriority.Premium(row.def)" in a
assert "allRows.Any(r => r.scope" in a and "FoodPriority.Basic(o.def) && CanFood(o.def)" in a
assert "ProductionWorkforce.ContractBills(o)" in d and "PP_DiagnosticsBasicFood" in d
assert "QualifiedRecipes(a)" in a
print("v41 skill checks, limited cancellation, staples-first demand and diagnostics checked.")
