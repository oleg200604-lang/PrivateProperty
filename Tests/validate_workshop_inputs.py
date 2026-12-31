"""v46: exact contract input deficits, fast open bids, existing procurement safeguards."""
from pathlib import Path
s=Path("Source")
a=(s/"AutoProduction.cs").read_text()
o=(s/"Orders.cs").read_text()
m=(s/"MarketDemand.cs").read_text()
t=(s/"WorkshopInputTiming.cs").read_text()
w=(s/"Window_Diagnostics.cs").read_text()
assert "ScanInterval = 500" in t and "RetryInterval = 1000" in t
assert "if (hourly && !AutoProduction.FastWorkshopOrder(o))" in o
assert o.index("AutoProduction.TryAccept(o)") < o.index("AutoProduction.RefreshWorkshopInputs(this, now)") < o.index("WorkshopInputTiming.AttemptDue(now, o.lastInputAttemptTick)")
assert "o.lastInputAttemptTick = now" in o and "lastInputAttemptTickV46" in o
assert 'cancelledByPlayerV46' in o and 'OrderUtility.Cancel(o, playerRequested: true)' in (s/"Window_Orders.cs").read_text()
assert "comp.Orders.Any(o => ProductionRecovery.Manufacturing(o) && o.Supplier() == area)" in a
assert "DemandSampler.ContractInputShortages(parent, pool)" in a
assert "ProductionWorkforce.ContractBills(order)" in m and "SampleBills(scratch, scope" in m
assert "only != null && !only.Contains(bill)" in m
assert "allowed.Contains(pawn.CurJob.bill)" in m and "!pool.ContainsKey(carried)" in m
assert "o.Remaining + o.shipmentCount" in a and "missing <= 0 || existing.Count > 0" in a
assert "TryCreate(comp, area.Owner, store, area, parent, row," in a
assert "WorkshopInputTiming.CancelCooldown" in a and "same.Any(Active)" in a
assert "if (InChain(comp, parent, row.def)) continue" in a
assert "PP_InputLiveSummary" in w
fast=a[a.index("internal static void RefreshWorkshopInputs"):a.index("private static bool ObsoleteBabyFoodForecast")]
assert "TryPay(" not in fast and "SampleDemand(" not in fast and "comp.Create(" not in fast
assert "private const int Interval = GenDate.TicksPerHour * 6;" in a
print("v46 exact-bill live shortages, shared stock, fast input bids, no duplicate/paid orders and retail isolation checked.")
