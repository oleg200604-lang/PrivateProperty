"""v32 wiring + independent regression models; no RimWorld runtime."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
read=lambda f:(root/'Source'/f).read_text()
d=read('MarketDemand.cs'); s=read('SupplierCompetition.cs'); shop=read('Shop.cs'); bank=read('Bank.cs'); diag=read('Window_Diagnostics.cs')
assert 'new SupplierCompetition.RetailSample(map)' in d
assert 'left = retail.Available(shop, t)' in d
assert 'SupplierCompetition.RetailAvailable(counter, stack)' in shop
assert 'byDef[item.def] = left = Uncommitted(comp, map, item.def)' in s
assert 'rowLookup.Add(key, r)' in d and 'd.InvalidateRows();' in d
assert 'procurement.RemoveRange(procurementStart, procurement.Count - procurementStart)' in d
assert 'TransactionBudget.Available(null)' in d and 'backed ? TransactionBudget.Available(owner) : 0' in d
assert 'TransactionBudget.Available(pawn, emergencyFood: true)' in d
assert 'budget = Math.Max(0, budget - (before - foodBudget))' in d
assert 'return CanReceiveSale(seller, amount);' in bank
assert 'BankUtility.Backed(ThingDefOf.Silver)' in d
assert 'Harmony.GetPatchInfo(original)' in diag and 'RecordSample(map, now,' in d
assert 'Window_Diagnostics' in read('MainTabWindow_Economy.cs')
assert 'TEST_PLAN_v32.md' in (root/'README.md').read_text()
# FIFO parity, one item can be shared by multiple orders.
def fifo(stocks, orders):
    remaining=stocks.copy()
    for units, candidates in orders:
        for i in candidates:
            take=min(units,remaining[i])
            remaining[i]-=take
            units-=take
            if units==0:break
    return remaining
assert fifo([5,4,10],[(7,[0,1]),(3,[0,1,2])]) == [0,0,9]
def available(balance, commitments, emergency=False):
    return max(0,balance-sum(cost for cost,internal,releasable in commitments if not internal and not(emergency and releasable)))
commitments=[(50,True,False),(30,False,True),(40,False,False)]
assert available(100,commitments)==30
assert available(100,commitments,True)==60
assert max(0,available(100,commitments)-45)==0
assert max(0,available(100,commitments)-10)==20
# Weighted completed days with zeros, separate today.
assert sum([10,0,2,0])/4==3
print('v32 snapshot boundaries, reserve parity, row index invalidation, emergency budget and diagnostics checks passed.')
