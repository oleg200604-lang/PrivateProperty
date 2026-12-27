"""v29 static wiring + independent regression models; not a RimWorld runtime test."""
from pathlib import Path
from math import ceil
r=Path(__file__).resolve().parents[1]
read=lambda f:(r/'Source'/f).read_text()
bank=read('Bank.cs'); utility=read('BankUtility.cs'); settle=read('ExternalSettlement.cs')
budget=read('TransactionBudget.cs'); shop=read('Shop.cs'); order=read('Orders.cs'); visual=read('TransactionFeedback.cs')
assert 'TryTransferColonyToPawn(seller, total, o)' in order and 'FundFromColonyExact' not in order
assert 'TryPaySale(o.buyerPawn, seller, total, o)' in order
assert 'TransactionBudget.Available(buyer, order, emergencyFood)' in bank
assert 'TransactionBudget.Available(buyer, order, emergencyFood)' in settle
assert 'TransactionBudget.Available(pawn)' in read('ShopConsumer.cs')
assert 'o.automatic && o.status == OrderStatus.Open && o.parentOrderId < 0' in budget
assert 'OrderUtility.Cancel(o)' in budget and 'ReleaseOpenAfterFood' in bank
assert utility.index('TakeFromVaults(map, def, n, parts)') < utility.index('committed = debit()')
assert 'PlaceInVault(map, part)' in utility and 'if (!committed)' in utility
assert 'public long TotalClaims' in bank and 'OrderByDescending(x => x.remainder)' in utility
assert 'VaultStacks(map).Sum(t => (long)t.stackCount)' in settle
assert settle.index('if (remaining != 0) return false;') < settle.index('bank.Debit(buyer, ThingDefOf.Silver')
assert 'payments.Add((payment, vault, cell))' in settle
assert 'FoodUnitsNeeded(pawn, t)' in read('ShopConsumer.cs')
assert 'FoodUnitsNeeded(pawn, o.thing, remaining)' in read('MarketDemand.cs')
assert 'MoteMaker.ThrowText' in visual and 'transactionNumbers' in visual and 'Scribe_Values.Look' in visual
assert 'TransactionFeedback.Emit(buyer, seller, amount)' in bank
assert 'TransactionFeedback.Emit(buyer, traderPawn, paid)' in settle
assert 'TransactionFeedback.Emit(traderPawn, seller, paid)' in settle
assert 'TransactionFeedback' not in shop # single emission at ledger commit, not a second one at caller
def budget_model(balance, orders, exclude=None, emergency=False):
    return max(0,balance-sum(amount for i,(amount,accepted,auto) in enumerate(orders)
                             if i!=exclude and not (emergency and auto and not accepted)))
orders=[(40,True,True),(30,False,True),(10,False,False)]
assert budget_model(100,orders)==20
assert budget_model(100,orders,exclude=0)==60
assert budget_model(100,orders,emergency=True)==50
assert budget_model(100,orders,emergency=True)-40==10
def allocate(claims,physical):
    total=sum(claims)
    q=[x*physical//total for x in claims]
    rem=physical-sum(q)
    for i in sorted(range(len(claims)),key=lambda i:(-(claims[i]*physical%total),i))[:rem]: q[i]+=1
    return q
assert allocate([5,5],9)==[5,4]
for claims in ([5,5],[0,2,7],[20,10,3]):
    for p in range(sum(claims)):
        a=allocate(claims,p)
        assert sum(a)==p and all(0<=x<=y for x,y in zip(a,claims))
def withdraw(bal,physical,n,stage):
    if n>bal or n>physical or not stage:return bal,physical
    return bal-n,physical-n
assert withdraw(100,100,30,False)==(100,100)
assert withdraw(100,100,30,True)==(70,70)
def split_payment(stacks,cost,fail=None):
    original=stacks[:]; pay=0
    for i in range(len(stacks)):
        n=min(stacks[i],cost-pay)
        if i==fail:return original,0
        stacks[i]-=n;pay+=n
        if pay==cost:return stacks,pay
    return original,0
assert split_payment([500,500],600)==([0,400],600)
assert split_payment([500,500],600,1)==([500,500],0)
assert ceil((.8-.1)/.05)==14
print('v29 budget, treasury, withdrawal staging, proportional losses, multi-stack imports, food units and feedback checks passed.')
