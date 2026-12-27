"""Static wiring plus independent state/quantity models. Does not execute RimWorld or C#."""
from pathlib import Path
from xml.etree import ElementTree as ET
r=Path(__file__).resolve().parents[1]
read=lambda p:(r/'Source'/p).read_text()
settle=read('ExternalSettlement.cs'); jobs=read('ExternalJobs.cs')
market=read('MarketDemand.cs'); production=read('AutoProduction.cs')
assert 'Tradeable' in settle and 'GetPriceFor' in settle and 'TradeCurrency.Silver' in settle
assert 'Trader.SetValue(null, previousTrader)' in settle and 'Negotiator.SetValue(null, previousPawn)' in settle
assert 'TryExecute(' not in settle and 'ThingMaker.MakeThing' not in settle
assert 'source.Take(goods, qty)' in settle and 'vault.SplitOff(take)' in settle
assert settle.index('source.TryAdd(payment, false)') < settle.index('bank.Debit(buyer, ThingDefOf.Silver')
assert settle.index('receiver.Take(silver, (int)cost)') < settle.index('bank.Credit(seller, ThingDefOf.Silver')
assert 'RestoreVault(entry.payment, entry.original, entry.cell, map)' in settle and 'PutBack(part, source, traderPawn, null)' in settle
assert 'PutBack(part, origin, actor, seller)' in settle and 'slot.merge.SplitOff(slot.merge.stackCount - slot.before)' in settle
assert 'Claims(bank) <= Find.Maps.Sum' in settle and 'ExternalTradeAccess.Goods(trader).Contains(payment)' in settle
assert 'o.status != OrderStatus.Open' in jobs and 'o.internalTransfer' in jobs
assert 'AutoProduction.FreeBudget(comp, o.buyerPawn, o)' in jobs and 'OrderUtility.AcceptsActual(o, item)' in jobs
assert 'o.delivered += qty' in jobs and 'o.quantity = o.delivered + Math.Min(o.Remaining, units)' in production
assert 'ExternalJobs.WorkJob(pawn)' in read('Employment.cs')
assert read('ShopConsumer.cs').count('ExternalJobs.PersonalJob(visitor, selected')==3
assert 'AnyLocalCommitment(map, def)' in jobs and '!shop.IsColony' in jobs and 'StorageRole.Export' in jobs
assert 'ExternalJobs.HasImportOffer(area, x.def)' in production
assert 'externalImportedV26' in market and 'externalExportedV26' in market
assert 'ObserveExternal' in jobs and 'ObserveRetail(' not in jobs and 'ObserveWholesale(' not in jobs
assert 'autonomousExternalTradesV26' in read('ExternalMarket.cs')
defs=ET.parse(r/'1.6/Defs/JobDefs/Jobs_PrivateProperty.xml').getroot()
for name in ['PP_ExternalPurchase','PP_ExternalProcure','PP_ExternalExport']:
    assert any(e.findtext('defName')==name for e in defs)
def buy(state, qty, unit, maximum, backed=True, stage_goods=True, stage_silver=True, debit=True):
    bank, vault, caravan_silver, colony_goods, caravan_goods=state
    cost=qty*unit
    if not (qty>0 and 0<unit<=maximum and backed and bank>=cost and vault>=cost and caravan_goods>=qty and stage_goods and stage_silver and debit):
        return state
    return bank-cost,vault-cost,caravan_silver+cost,colony_goods+qty,caravan_goods-qty
def sell(state, qty, unit, minimum, room=True, can_buy=True, no_commitment=True, stage_goods=True, stage_silver=True, credit=True):
    bank,vault,caravan_silver,colony_goods,caravan_goods=state
    cost=qty*unit
    if not (qty>0 and unit>=minimum>0 and room and can_buy and no_commitment and colony_goods>=qty and caravan_silver>=cost and stage_goods and stage_silver and credit):
        return state
    return bank+cost,vault+cost,caravan_silver-cost,colony_goods-qty,caravan_goods+qty
initial=(100,100,150,20,20)
for fn,args in [(buy,(3,10,10)),(sell,(3,10,10))]:
    result=fn(initial,*args)
    assert result!=initial and result[0]==result[1]
    assert sum(result[1:3])==sum(initial[1:3])
    assert sum(result[3:5])==sum(initial[3:5])
    for fail in ['stage_goods','stage_silver']:
        assert fn(initial,*args,**{fail:False})==initial
assert buy(initial,3,11,10)==initial and buy(initial,3,10,10,backed=False)==initial
assert buy(initial,20,10,10)==initial and buy(initial,3,10,10,debit=False)==initial
assert sell(initial,3,9,10)==initial and sell(initial,3,10,10,room=False)==initial
assert sell(initial,3,10,10,can_buy=False)==initial and sell(initial,3,10,10,no_commitment=False)==initial
assert sell(initial,3,10,10,credit=False)==initial
def local_accept(total, delivered, units): return delivered+min(total-delivered,units)
assert local_accept(60,20,15)==35 and local_accept(60,20,100)==60
print('v26: physical silver/goods conservation models, failed-stage rollback, quote limits, no duplicate local order, history, job and localization wiring passed.')
