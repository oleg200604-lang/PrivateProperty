"""v39 planning and single-allocation wiring; the executable test covers FoodSelection itself."""
from pathlib import Path
from xml.etree import ElementTree as ET
root=Path(__file__).resolve().parents[1]
read=lambda f:(root/'Source'/f).read_text()
a=read('AutoProduction.cs'); m=read('MarketDemand.cs'); f=read('FoodSelection.cs')
probe=a[a.index('internal static bool CanProcureFood('):a.index('// Fail closed on an unknown vanilla conversion')]
assert 'PlanInputs(comp, probe, area, recipe, bill, 1, out _, out string detail, read)' in probe
assert 'comp.Create(' not in probe and 'AddBill(' not in probe and 'TryPay' not in probe
assert 'OrderUtility.AcceptsActual(probe, t)' in probe
assert 'read.Uncommitted(def)' in probe
assert 'ExternalJobs.Offers(shop.Owner' in probe
assert 'FoodSelection.PreferFeasible(ranked' in m
assert 'foodSupply = new Dictionary<(string key, ThingDef def), bool>()' in m
assert 'if (affordable(candidate) && feasible(candidate)) return candidate;' in f
assert 'return first;' in f
assert 'if (row.def.IsNutritionGivingIngestible && !row.def.IsDrug && !CanFood(row.def)) continue;' in a
assert 'o.automatic && o.status == OrderStatus.Open' in a and 'o.parentOrderId < 0 && o.delivered == 0' in a
assert 'r.solventUnmet > 0 && CanFood(r.def)' in a
assert 'o.planningDetail = area.label + " / " + failure' in a
assert 'Buyable(Thing t)' in a and '(read == null ? OrderUtility.ExportThings(a, def) : read.Exports(a, def)).Any(Buyable)' in a
assert 'PP_DiagnosticsFoodPlans' in read('Window_Diagnostics.cs')
for lang in ['English','Ukrainian (Українська)']:
    keys={x.tag for x in ET.parse(root/'Languages'/lang/'Keyed/Keys.xml').getroot()}
    assert {'PP_InputNoOptions','PP_InputNoStore','PP_InputNoSupply','PP_InputNoBudget','PP_OrderFoodSubstituted'}<=keys
print('v39 food recipe feasibility, alternative demand, safe open-order release and diagnosis wiring checked.')
