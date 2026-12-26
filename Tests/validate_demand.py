"""Independent v22 arithmetic models and source integration checks (not C# execution)."""
from pathlib import Path
r = Path(__file__).resolve().parents[1]
src = (r/'Source/MarketDemand.cs').read_text()
shop = (r/'Source/Shop.cs').read_text()
orders = (r/'Source/Orders.cs').read_text()
assert shop.count('ObserveRetail(map, counter.Key, def, qty, total)') == 1
assert orders.count('ObserveWholesale(pawn.Map, o, count)') == 1
assert 'ExposeDemand();' in shop and 'SampleDemand(now);' in shop
assert 'GameComponent_Orders.Instance.Create(' not in src
assert 'AddBill(' not in src and 'TryPaySale(' not in src
assert 'lastDemandSample == now' in src and 'ResetSample()' in src
def procure(rate, today, solvent, stock, ordered):
    return max(0, max(rate,today,solvent)-stock-ordered)
assert procure(8,3,6,2,4)==2
assert procure(8,3,6,2,8)==0
assert procure(0,0,4,0,0)==4
def allocate(stock, requests):
    unmet=[]
    for n in requests:
        used=min(stock,n); stock-=used; unmet.append(n-used)
    return stock,unmet
assert allocate(5,[4,4])==(0,[0,3])
assert allocate(1,[1,1])==(0,[0,1])
# budget shared once; commitments reduce capacity
assert allocate(100-30,[60,60])==(0,[0,50])
assert max(0,10-min(10,8)-min(2,8))==0
assert len([d for d in range(100) if d>=99-30+1])==30
# Repeat selection cannot add all alternatives.
assert min([('steel',3),('wood',6)],key=lambda x:x[1])==('steel',3)
print('v22 source wiring and independent demand arithmetic checks passed.')
