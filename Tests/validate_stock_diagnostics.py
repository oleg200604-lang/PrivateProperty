"""v40 scoped read caching, physical ownership visibility and live contract checks."""
from pathlib import Path
r=Path(__file__).resolve().parents[1]
read=lambda f:(r/'Source'/f).read_text()
a=read('AutoProduction.cs'); m=read('MarketDemand.cs'); o=read('Orders.cs'); d=read('Window_Diagnostics.cs'); s=read('PlanningReadSnapshot.cs')
assert 'new PlanningReadSnapshot(GameComponent_Orders.Instance, map)' in m
assert 'out _, planning)' in m and 'preview.calls++' in m
assert 'read ??= new PlanningReadSnapshot(comp, map)' in a
assert 'PlanInputs(comp, o, area, recipe, bill, runs, out float cost, out string failure)' in a
assert 'OrderUtility.ExportThings(a, def, FarmCrops(a)).ToList()' in s
assert 'SupplierCompetition.Uncommitted(comp, map, def)' in s
assert 'map.listerThings.ThingsOfDef(def)' in o and 'if (ExportEligible(t, sup, cropDefs)) yield return t;' in o
assert 'AssetOwnership.OwnerOf(t) != area.Owner' in o
assert 'if (!r.TryGet(__instance, out _))' in read('AssetOwnership.cs')
assert 'ThingCategory.Building ? AssetOwnership.LegacyOwner(__instance) : null' in read('AssetOwnership.cs')
assert 'PP_StockWrongOwner' in d and 'map.listerThings.ThingsOfDef(o.def)' in d
assert 'AssetOwnership.SetOwner' not in d and 'AssetOwnership.SetOwner' not in s
assert 'PP_DiagnosticsFoodTiming' in d
assert 'AssetOwnership.OwnerOf(t) == null) day.Row("", t.def).publicStock' in m
print('v40 live property guards, per-read cache and physical-stock explanations checked.')
