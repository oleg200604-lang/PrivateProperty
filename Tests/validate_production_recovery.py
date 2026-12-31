"""v43: physical shortage, original bill, scoped food protection and persistence."""
from pathlib import Path
s=Path("Source")
r=(s/"ProductionRecovery.cs").read_text()
o=(s/"Orders.cs").read_text()
p=(s/"Patches.cs").read_text()
f=(s/"ShopShopping.cs").read_text()
w=(s/"Window_Diagnostics.cs").read_text()
c=(s/"ShopConsumer.cs").read_text()
assert "o.ready = o.Remaining - remaining" in o and o.index("o.ready = o.Remaining - remaining") < o.index("ProductionRecovery.Reconcile(o,")
for x in ["o.automatic", "o.Remaining > 0", "!o.rawProduction", "!o.stockOnly", "o.InTransit", "o.ready >= o.Remaining", "b.bill.suspended", "b.bill.repeatCount > 0", 'p.CurJob?.def?.defName == "DoBill"', "ProductionWorkforce.CanMake", "ProductionWorkforce.ContractBills(o)", "OrderUtility.SourceValid", "OrderUtility.BuyerStoreValid"]:
    assert x in r, x
assert "MissingRuns(o.Remaining, o.ready, pending" in r and "b.bill.repeatCount = runs" in r
assert "o.lastProgressTick =" not in r and "o.delivered =" not in r and "TryPay(" not in r
assert "PP_OrderWaitingOutputRouting" in r
assert "rearmCountV43" in o and "lastRearmTickV43" in o
assert "PP_DiagnosticsProductionRecovery" in w
assert "ContractFoodSearch.Blocks(t, pawn)" in p
assert "ContractFoodSearch.Enter(__0)" in f and "ContractFoodSearch.Restore(__state)" in f
assert "pawn.needs.food.CurLevelPercentage <= .30f" in r
assert "OrderUtility.AllocatedFor(o, item) > 0" in r
assert "ProductionRecovery.ReservedFood(t, pawn)" in c
assert "ProductionRecovery.AllowsExportRouting(item, c, map)" in p
print("v43 real shortage, original bill, untouched payments, scoped consumption and routing checks passed.")
