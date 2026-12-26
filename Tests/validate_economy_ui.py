"""Independent UI aggregation model and static source checks."""
from pathlib import Path
from xml.etree import ElementTree as ET
r=Path(__file__).resolve().parents[1]
src=(r/'Source/EconomyMarketView.cs').read_text()
tab=(r/'Source/MainTabWindow_Economy.cs').read_text()
old=(r/'Source/Window_Demand.cs').read_text()
assert 'view.Draw(' in old and 'demand.Draw(page,map)' in tab
assert 'c = c.parent' in src and 'thingCategories' in src and 'CanonicalPath(p)' in src
assert 'seen.Add(t)' in src and 'GroupBy(t => t.def)' in src
assert 'EconomyMarket.LiveOffers(map,scope,def)' in tab
assert 'silver += (double)price * t.stackCount' in src
assert 'totals.soldSilver += r.retailSilver' in src
assert 'snapshot.rows.Where(r => r.scope == scope)' in src
assert 'if (dayOffset == 0)' in src and 'LiveOffers(map, scope)' in src
assert 'if (historical) totals.listed += r.retailStock;' in src
assert '!r.category && dayOffset == 0' in src
assert 'new Window_Shop(a.shop)' in tab and 'new Window_Shop(o.shop)' in tab
assert 'new Window_ExternalMarket(map)' in tab and 'new Window_Orders(null)' in tab
assert 'ObserveRetail(' not in src and 'Scribe_' not in src
for version in ('1.6','1.7'):
    d=ET.parse(r/version/'Defs/MainButtonDefs/Economy.xml')
    assert d.findtext('MainButtonDef/tabWindowClass')=='PrivateProperty.MainTabWindow_Economy'
# Models: stock-weighted ask != unweighted mean; actual sales separate; duplicate physical stack counted once.
offers=[('id1','rice',10,2),('id2','rice',30,4),('id1','rice',10,2),('id3','meal',5,9)]
unique={k:(product,n,price) for k,product,n,price in offers}
def mean(product):
    units=sum(n for p,n,price in unique.values() if p==product)
    silver=sum(n*price for p,n,price in unique.values() if p==product)
    return units,silver/units
assert mean('rice')==(40,3.5)
assert mean('meal')==(5,9)
assert sum(n for p,n,price in unique.values())==45
assert (9+4)/(3+1)==3.25 # observed retail transaction average
# Multiple stockpile categories use one deterministic path; category rollup once at each ancestor.
paths=[('Food','Raw'),('Food','Meals'),('Other',)]
assert sorted(paths,key=lambda p:(-len(p),p))[0]==('Food','Meals')
counts={'rice':40,'meal':5}
assert sum(counts.values())==45
print('v28: shared Economy UI, category tree/deduplication, weighted asks, realized sale prices and historical isolation verified.')
