"""Independent v23 arithmetic and source-wiring checks, not a C# build."""
from pathlib import Path
r=Path(__file__).resolve().parents[1]
auto=(r/'Source/AutoProduction.cs').read_text()
order=(r/'Source/Orders.cs').read_text()
market=(r/'Source/MarketDemand.cs').read_text()
assert 'AutoProduction.Tick(this, now)' in order
assert 'AutoProduction.TryAccept(o)' in order
assert 'Scribe_Values.Look(ref parentOrderId' in order and 'Scribe_References.Look(ref supplierPawn' in order
assert 'ProductionIngredients.Available' in auto and 'bill.repeatMode = BillRepeatModeDefOf.RepeatCount' in auto
assert 'TrySetRole(' not in auto and 'TryPaySale(' not in auto
assert order.index('Thing part = stack.SplitOff(count);',order.index('public class JobDriver_DeliverOrder')) < order.index('!OrderUtility.TryPay(o, pawn, count)')
assert 'ShopUtility.Restore(part, stack, source, map, seller)' in order
assert 'AllocatedFor(o, stack)' in order and 'row.procurement - row.ordered' in market
assert 'scope.StartsWith("S:") ? r.wholesale : 0' in market
def commitment(balance, orders, quote):
    return max(0,balance-sum(q*p for q,p in orders))//quote
assert commitment(100,[(5,10)],9)==5
assert commitment(10,[(5,10)],9)==0
def allocate(stacks, orders):
    remaining=list(stacks); result=[]
    for count, allowed in orders:
        n=0
        for i in allowed:
            k=min(count-n,remaining[i]); remaining[i]-=k;n+=k
        result.append(n)
    return result,remaining
assert allocate([4,3],[(5,[0,1]),(3,[0,1])])==([5,2],[0,0])
assert allocate([4,3],[(5,[0]),(3,[1])])==([4,3],[0,0])
def chain(ancestors, candidate): return candidate not in ancestors and len(ancestors)<3
assert chain(['meal','flour'],'grain') and not chain(['meal','flour'],'meal') and not chain(['meal','flour','grain'],'seed')
def payment(balance,seller,qty,price,staged):
    return (balance-qty*price,seller+qty*price,qty) if staged and qty*price<=balance else (balance,seller,0)
assert payment(100,10,5,9,True)==(55,55,5)
assert payment(10,10,5,9,True)==(10,10,0)
assert payment(100,10,5,9,False)==(100,10,0)
print('v23 source wiring and independent budget, allocation, chain and settlement models passed.')
