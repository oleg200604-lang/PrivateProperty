"""Independent v24 forecasts and source wiring; not RimWorld/C# execution."""
from pathlib import Path
r=Path(__file__).resolve().parents[1]
read=lambda p:(r/'Source'/p).read_text()
raw=read('RawSupply.cs'); own=read('RawOwnership.cs'); order=read('Orders.cs'); auto=read('AutoProduction.cs'); market=read('MarketDemand.cs')
assert 'RawSupply.TryAccept(comp, o, area, rawCapacity, wholesale, ceiling:' in auto
assert 'RawSupply.Tick(this)' in order and 'RawSupply.ClearMarks(order)' in order
assert 'Scribe_Values.Look(ref autoRawSupply, "autoRawSupply", false)' in read('PropertyArea.cs')
assert 'Scribe_Collections.Look(ref rawMarks, "rawMarks", LookMode.Deep)' in order
assert 'AssetOwnership.SetOwner(__result, c.owner)' in own and 'RawOwnership.Current = __state' in own
assert 'DesignationDefOf.Mine' in raw and 'DesignationAt(target.Position, def)' in raw and '.Roofed(target.Map)' in raw
assert 'AutoProduction.HasRoom' in raw and 'rawGrowCells.Remove' in raw
assert 'if (o.internalTransfer)' in order and 'o.agreedPerUnit == 0' in order
assert 'ObserveInternalTransfer(pawn.Map, o, count)' in order and 'else GameComponent_Market.Instance?.ObserveWholesale' in order
assert 'Scribe_Values.Look(ref internalMoved, "internalMoved")' in market
assert 'o != except && AutoProduction.Active(o) && !o.internalTransfer' in read('TransactionBudget.cs')
assert 'AllowsExportRouting(item, c, map)' in read('Patches.cs')
assert 'RawSupply.Backlog(area)' in read('Employment.cs')
def plan(wanted, yields, cap=64):
    total=0; targets=0
    for y in yields:
        if total>=wanted or targets>=cap: break
        if y<=0: continue
        total+=y; targets+=1
    return min(total,wanted),targets
assert plan(13,[6,6,6,6])==(13,3)
assert plan(60,[1]*100)==(60,60)
assert plan(60,[0]*100)==(0,0)
def settlement(balance, other, qty, price, same_owner, valid, backing):
    if not valid: return balance,other,0
    if same_owner: return (balance,other,qty) if price==0 else (balance,other,0)
    if not backing or price<=0 or balance<qty*price: return balance,other,0
    return balance-qty*price,other+qty*price,qty
assert settlement(0,0,10,0,True,True,False)==(0,0,10)
assert settlement(10,0,10,0,False,True,True)==(10,0,0)
assert settlement(100,20,10,5,False,True,True)==(50,70,10)
assert settlement(100,20,10,5,False,True,False)==(100,20,0)
assert settlement(100,20,10,0,True,False,True)==(100,20,0)
print('v24 raw planning, ownership wiring, internal transfer and settlement models passed.')
