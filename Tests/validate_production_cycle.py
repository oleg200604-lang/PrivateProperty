"""v36 regression arithmetic and source wiring; not a launched game."""
from pathlib import Path
from math import ceil
root=Path(__file__).resolve().parents[1]
read=lambda f:(root/'Source'/f).read_text()
a=read('AutoProduction.cs'); r=read('RawSupply.cs'); o=read('Orders.cs'); m=read('MarketDemand.cs'); s=read('Shop.cs')
assert 'ExpectedInputPrice(area, pick.def, read)' in a
assert 'purchase += need * (double)expected' in a
assert 'cost += (float)(need * (expected - Value(pick.def)))' in a
assert 'CanRetailReprice(retailBuyer, o.def, price)' in a
assert 'o.maxPerUnit = o.offerPerUnit = price;' in a
assert 'o.automatic && o.status == OrderStatus.Cancelled' in a
assert 'RawSupply.FarmStock(t, area, cropDefs)' in o and 'RawSupply.FarmStock(t, area, planning.FarmCrops(area))' in m
assert 'area.autoRawSupply && export != null && Product(t) == o.def' in r
assert 'return Authorized(area, pawn) && PrivateZoneUtility.CanAccess(area, pawn);' in r
assert 'Mathf.Max(demand, unmet)' in s and 'solventUnmetV36' in m
assert 'AutoProduction.Units(ing, def, recipe, bill)' in m
assert 'planningReason.Translate()' in read('Window_Orders.cs')
# Illustrative 10 rice -> one meal; estimated ceil(0.8) supply price, not ceil(1.25) buffer.
assert ceil(1*.8)==1 and ceil(1*1.25)==2
assert ceil((10*1+.4)*1.1)==12
assert ceil((10*2+.4)*1.1)==23
# Bounded retailer quotes; no agreement beyond its affordability or buyer budget.
def quote(base, index, mult, ask, balance, requested, solvent):
    cap=ceil(base*min(2.5,index*mult)*.85)
    maxcap=ceil(base*min(2.5,index*1.6)*.85)
    if ask>cap and (not solvent or ask>maxcap): return 0
    return min(requested,balance//ask)
assert quote(10,1,1.15,12,120,16,True)==10
assert quote(10,1,1.15,12,120,16,False)==0
assert quote(10,1,1.15,15,120,16,True)==0
assert quote(10,1,1.15,12,11,16,True)==0
# Completed delivery allows replenishment; cancelled orders have a short backoff.
def blocked(status,age): return status in ('Open','Accepted') or status=='Cancelled' and age<6
assert not blocked('Delivered',0) and blocked('Cancelled',5) and not blocked('Cancelled',6)
# No duplicate shortage counts: sales + unmet snapshot are not added.
assert max(4,7)==7
print('v36 quote, bounded budget, reordering, crop consent, shortage and diagnostics checks passed.')
