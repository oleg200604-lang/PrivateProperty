"""v30 independent arithmetic and source wiring, not a loaded RimWorld scenario."""
from pathlib import Path
from math import ceil
r=Path(__file__).resolve().parents[1]
read=lambda f:(r/'Source'/f).read_text()
a=read('AutoProduction.cs'); s=read('SupplierCompetition.cs'); o=read('Orders.cs'); d=read('MarketDemand.cs')
assert 'quotes.OrderByDescending(q => o.buyerAreaId >= 0 && q.physical).ThenByDescending(q => q.score)' in a and 'if (quote.commit()) return true' in a
assert 'SupplierCompetition.Uncommitted(comp, map, o.def)' in a
assert 'SupplierCompetition.ActualFit(demand, example)' in a
assert 'SupplierCompetition.Bind(o, example)' in a and 'SupplierCompetition.Matches(o, t)' in o
assert 'quotedVariantV30' in o and 'quotedStuffV30' in o and 'quotedQualityV30' in o
assert 'preview != null' in read('RawSupply.cs') and read('RawSupply.cs').index('if (preview != null)') < read('RawSupply.cs').index('AutoProduction.Accept(o,')
assert 'SupplierCompetition.Score(o, units, price' in read('ExternalJobs.cs')
assert 'SupplierCompetition.RetailAvailable(counter, stack)' in read('Shop.cs')
assert 'AllocateFood(market, map, day, pawn, candidates' in d
assert 'remaining -= covered;' in d and 'best.left -= count;' in d and 'budget -= count * best.price;' in d
assert 'foodNutritionNeededV30' in d and 'foodNutritionSolventUnmetV30' in d
assert 'PP_NutritionSummary' in read('EconomyMarketView.cs')
assert 'totalPrice = (float)((long)Math.Max(0, price) * Math.Max(1, units))' in read('ConsumerPreferences.cs')
assert 'FoodValue(pawn, t, units, missing)' in read('ConsumerPreferences.cs')
def score(qty,need,price,ref,fit=1,dist=0,delay=0):
    return fit*(.4+.6*min(1,qty/need))/(1+price/max(1,ref)+dist/80+delay)
assert score(10,10,5,10)>score(10,10,9,10)
assert score(10,10,9,10,fit=1.5)>score(10,10,5,10)
assert score(10,10,5,10,dist=5)>score(10,10,5,10,dist=50)
assert score(10,10,5,10)>score(1,10,5,10)
assert score(10,10,5,10)>score(10,10,5,10,delay=1)
# A single nutrition deficit feeds all product allocations, stock and money shared.
def nutrition(need, cash, offers):
    covered=paid=0
    for stock,nut,price in offers:
        units=min(stock,ceil((need-covered-1e-8)/nut), cash//price if price else stock)
        if units<=0: continue
        take=min(need-covered,units*nut)
        covered+=take;cash-=units*price;paid+=take if price else 0
    return round(covered,6), round(paid,6), cash
assert nutrition(.8,8,[(4,.05,0),(2,.3,4)])==(.8,.6,0)
assert nutrition(.8,4,[(4,.05,0),(2,.3,4)])==(.5,.3,0)
assert nutrition(.8,100,[(1,.9,5),(100,.05,1)])==(.8,.8,95)
print('v30 supplier quotes, variants and shared nutrition/budget allocation checks passed.')
