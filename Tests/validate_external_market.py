"""Static wiring and independent numerical models, not C# or RimWorld execution."""
from pathlib import Path
from math import exp
r=Path(__file__).resolve().parents[1]
src=(r/'Source/ExternalMarket.cs').read_text()
shop=(r/'Source/Shop.cs').read_text()
view=(r/'Source/Window_ExternalMarket.cs').read_text()
assert 'TickExternalMarket(now)' in shop and 'ExposeExternalMarket()' in shop
assert 'DefDatabase<TraderKindDef>.AllDefsListForReading' in src
assert '"caravanTraderKinds"' in src and '"TradeabilityFor"' in src
assert 'case "Buyable": buy = known = true;' in src and 'case "Sellable": sell = known = true;' in src
assert 'trader.Goods' in src and 'observedTraderStockV25' in src and '300000' not in src
assert 'GenerateThings(' not in src and 'ThingMaker.MakeThing' not in src
assert 'if (__result <= 0f' in src and 'TraderKindCommonality' in src
assert 'incident.Worker.CanFireNow(parms)' in src and 'incident.Worker.TryExecute(parms)' in src
assert '2 * GenDate.TicksPerDay' in src and 'lastExternalCheckV25' in src
assert 'ShopUtility.UnitPrice(shop, t) / t.MarketValue' in src
assert 'Mathf.Max(sold, wholesale)' in src and 'Mathf.Max(gap, procurement)' in src
assert 'new Window_ExternalMarket(map)' in (r/'Source/Window_Demand.cs').read_text()
assert 'topImport' in view and 'topExport' in view
def forecast(sold, wholesale, available, ordered, solvent, unmet, procurement, price, market, listed, needed, unit):
    flow=max(sold, wholesale)
    gap=max(0,min(solvent,unmet)-ordered)
    imports=unit*max(gap,procurement,max(0,flow-available-ordered)+flow*.15)
    spare=max(0,listed-max(flow*2,needed)-ordered)
    exports=unit*min(spare,listed*max(0,1-price/market))
    return imports,exports
def weight(v): return 1+2*(1-exp(-v/400))
def chance(turnover, best): return .25*(1-exp(-(turnover+best)/600))
assert forecast(0,0,0,0,0,20,0,10,10,0,20,2)==(0,0)
assert forecast(0,0,0,0,10,20,10,10,10,0,20,2)==(20,0) # not 40
assert forecast(10,10,0,0,0,0,0,10,10,0,0,2)[0] == 23 # not double
assert forecast(0,0,0,10,10,10,0,10,10,0,10,2)==(0,0)
assert forecast(0,0,100,0,0,0,0,5,10,100,0,2)[1] > forecast(0,0,100,0,0,0,0,9,10,100,0,2)[1]
assert forecast(10,0,10,0,0,0,0,1,10,10,0,2)[1]==0 # protected buffer
assert weight(0)==1 and 1<weight(100)<weight(1000)<3
assert chance(0,0)==0 and 0<chance(100,50)<chance(1000,50)<.25
assert chance(100,max([20]*100))==chance(100,20)
print('v25: directional stock rules, observed stock, bounded interest, no duplicate demand, surplus discount, vanilla guard and UI wiring passed.')
