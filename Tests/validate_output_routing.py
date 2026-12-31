"""v44 regression guards for attribution, stack identity, contract routing and settlement."""
from pathlib import Path
s = Path("Source")
a = (s / "AssetOwnership.cs").read_text()
r = (s / "ProductionRouting.cs").read_text()
p = (s / "Patches.cs").read_text()
o = (s / "Orders.cs").read_text()
w = (s / "Employment.cs").read_text()
recovery = (s / "ProductionRecovery.cs").read_text()
for token in ["outputOrderIdV44", "RuntimeHelpers.GetHashCode", "worker?.CurJob?.targetA.Thing",
              "p.CurJob.bill.recipe == recipe", "ProductionRouting.ForBill(bench, bill, recipe)",
              "AssetOwnership.SetOwner(t, owner)", "ProductionRouting.RecordOutput(t, order)",
              "AssetOwnership.SetOutputOrderId(__result, __state.outputOrderId)"]:
    assert token in a, token
assert a.count("ProductionRouting.CanStack(__instance, __0)") == 2
assert "TargetMethods() => Targets()" in a and "TargetMethods() => Targets()" in p
assert "ProductionRouting.AllowsStore(item, c, map)" in p
for token in ["o.billIds.Select", "o.benchIds[p.i] == bench.thingIDNumber", "o.supplierPawn == seller",
              "o.supplierPawn == AssetOwnership.OwnerOf(t)", "StorageRole.Export",
              "AllowedToAccept(t)", "HaulAIUtility.HaulToCellStorageJob", "ForOutput(t) != o",
              "area.Owner != pawn && !area.IsEmployee(pawn)"]:
    assert token in r, token
routing = r[r.index("internal static bool AllowsStore"):r.index("internal static void RecordOutput")]
assert "Spawned" not in routing and "IsInAnyStorage" not in routing
assert "ProductionRouting.Matches(o, t)" in o
assert o.index("o.delivered += count;") < o.index("AssetOwnership.SetOutputOrderId(carried, -1);")
assert "ProductionRouting.ForOutput(t) == o" in recovery
assert 'WorkDecisionTrace.Try(pawn, "output-routing"' in w
assert "TryPay(" not in r and "SetOwner(" not in r
print("v44 ownership provenance, stack splitting, unspawned routing, physical recovery and settlement checks passed.")
