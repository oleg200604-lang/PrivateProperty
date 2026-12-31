"""v48: market cadence and physical supplier fallback, export-boundary and filter safety."""
from pathlib import Path
s=Path("Source")
a=(s/"AutoProduction.cs").read_text()
o=(s/"Orders.cs").read_text()
m=(s/"MarketDemand.cs").read_text()
d=(s/"Window_Diagnostics.cs").read_text()
r=(s/"StorageRoles.cs").read_text()
t=(s/"SupplyResponseRules.cs").read_text()
assert "market.SampleDemand(now)" in a and "if (lastDemandSample == now) return" in m
assert "SupplyResponseRules.RetailPass(regular, basicsFirst)" in a
assert "SupplyResponseRules.RetailProduct(regular, FoodPriority.Basic(r.def))" in a
assert "if (!regular) continue; // ordinary workshop forecasts" in a
assert "SupplyResponseRules.Investment(" in a and "necessaryFood" in a
assert "AutoProduction.RefreshUrgentRawInputs(this, now)" in o
assert o.index("RefreshUrgentRawInputs(this, now)") < o.index("RefreshWorkshopInputs(this, now)")
assert "ProductionRecovery.Manufacturing(parent)" in a and "urgent: true" in a
assert "UrgentRawSwapDelay = 500" in t and "!inTransit" in t and "allocated == 0" in t
assert "OrderUtility.AllocatedFor(o, t) > 0" in a and "SupplierCompetition.Uncommitted(comp, map, o.def)" in a
assert "price > o.agreedPerUnit" in a and "GameComponent_Bank.Instance?.CanReceiveSale" in a
assert "replacement.parentOrderId = o.parentOrderId" in a and "PP_DeliveryResourced" in a
assert "ExportBlocker(t, area, cropDefs) == null" in o
for key in ["PP_StockExportBoundary","PP_StockExportFilter","PP_StockForbidden","PP_StockWrongOwner"]:
    assert key in o
assert "store.GetStoreSettings()?.AllowedToAccept(t) != true" in o
assert "OrderUtility.ExportBlocker(t, plot)" in d and "PP_StockAlternativeEligible" in d
assert "s.filter.SetDisallowAll()" not in r
assert "SupplyResponseRules.MayAddRetailLot(necessaryFood, active.Count" in a
assert "active.All(o => o.automatic && o.status == OrderStatus.Accepted)" in a
assert "active.Any(o => o.InTransit), row.procurement" in a
assert "active == 1" in t and "netProcurement > 0" in t
assert "PP_StockExportDefFilter" in o and "PP_StockExportSettingsReject" in o
print("v48 physical stock fallback, hourly staple response, canonical export blockers and retained filters checked.")
