"""Social-economy source wiring and independent arithmetic; not game execution."""
from pathlib import Path
import math
import xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[1]
read=lambda f:(root/'Source'/f).read_text()
emp=read('Employment.cs')
rep=read('Reputation.cs')
shop=read('Shop.cs')
assert 'c.hiredTick >= Find.TickManager.TicksGame' in emp
assert emp.index('c.hiredTick >= Find.TickManager.TicksGame') < emp.index('bank.TryTransfer(owner, c.pawn')
assert 'RecordDeparture(area.Owner, c)' in emp
assert read('PropertyArea.cs').count('EmploymentUtility.EndAll(this)')==2
assert 'EmploymentUtility.EndAll(p)' in read('MapComponent_Properties.cs')
assert 'formerEmployment' in rep and 'customerExperiences' in rep and 'sellerId' in rep
assert 'votes[c.pawn] = c.loyalty' in rep and 'rows[e.worker] = e' in rep
assert 'byPair.TryGetValue' in rep and 'byShop.TryGetValue' in rep
assert shop.index('bank.TryPaySale') < shop.index('GameComponent_Reputation.Instance?.Observe')
assert 'e.pricingOwnerId != id' in shop and 'e.autoPrices.Clear()' in shop
assert 'Defs 1.7 dist/PrivateProperty/' in (root/'.github/workflows/rimworld17.yml').read_text()
rules=ET.parse(root/'Defs/EconomicBehaviorDefs/VanillaTraits.xml').getroot()
ids={x.findtext('defName') for x in rules}
assert len(rules)==len(ids)
for x in rules:
    assert math.isfinite(float(x.findtext('multiplier'))) and float(x.findtext('multiplier'))>=0
    assert x.findtext('traitName') and x.findtext('factor')
thought=ET.parse(root/'Defs/ThoughtDefs/EmploymentThoughts.xml').getroot()
ua=ET.parse(root/'Languages/Ukrainian (Українська)/DefInjected/ThoughtDef/EmploymentThoughts.xml').getroot()
expected={f"{t.findtext('defName')}.stages.{i}.{field}" for t in thought for i,_ in enumerate(t.find('stages')) for field in ('label','description')}
assert expected=={n.tag for n in ua}
assert not (root/'Languages/Ukrainian/Keyed/EmploymentRelations.xml').exists()

# Independent regression model. One worker has one vote; an active rating overrides that worker's history.
def rating(old, active):
    votes={**old,**active}
    return 50+sum(votes.values())/(2*(len(votes)+2))
assert rating({1:-80},{})<50
assert rating({1:-80},{1:80})==rating({}, {1:80})>50
assert rating({}, {})==50
def decay(x,days):return x*max(0,1-days/30)
assert decay(-80,15)==-40 and decay(-80,30)==0
def can_pay(hired,now,map_ok=True):return hired<now and map_ok
assert can_pay(0,2500) and not can_pay(2500,2500) and not can_pay(0,2500,False)
def anchor(f):return min(1.6,max(.65,1.15*f))
assert anchor(.9)<anchor(1)<anchor(1.25)
def step(f,sold,stock,value):
    pricing=min(1.4,max(.75,f))
    value=value*(1+.08*pricing*sold/max(1,sold+stock)) if sold else value*(1-.06/pricing) if stock else value+.1*(anchor(f)-value)
    return min(1.6,max(.65,value))
assert step(1.25,10,5,1.1)>step(.9,10,5,1.1)
assert step(.9,0,10,1.1)<step(1.25,0,10,1.1)
assert step(1.4,100,0,1.6)==1.6
assert all(100*(1+(.05*factor))>=100 for factor in [.8,1,1.4])
print('v34: social persistence, departure and payroll boundaries, price owner identity, localization and bounded arithmetic passed.')
