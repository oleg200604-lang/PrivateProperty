"""Independent math checks and source wiring; not RimWorld runtime."""
from pathlib import Path
r=Path(__file__).resolve().parents[1]
read=lambda p:(r/'Source'/p).read_text()
pref=read('ConsumerPreferences.cs'); consumer=read('ShopConsumer.cs'); market=read('MarketDemand.cs')
assert 'ThermalGain(pawn, item, replaced)' in consumer
assert 'Insulation_Cold' in pref and 'ComfyTemperatureMin' in pref and 'Insulation_Heat' in pref
assert 'ThoughtsFromIngesting' in consumer and 'FoodMood(pawn, thing) * .05f' in consumer
assert 'AllowedToTakeToInventory' in pref and 'DrugOpportunity' in pref and 'EconomicFactor.DrugDemand' in pref and 'DrugDesire' in (r/"Defs/EconomicBehaviorDefs/VanillaTraits.xml").read_text()
assert 'DrugOpportunity(pawn)' in market and 'DrugOpportunity(pawn)' in consumer
assert 'ConsumerPreferences.Score' in market and consumer.count('ConsumerPreferences.Score')>=6
assert 'RoomAppeal(this)' in read('Shop.cs') and 'ServiceAppeal' in read('Window_Shop.cs')
assert 'coldWishV261' in market and 'preferredStuffV261' in market and 'lowTemperatureV261' in market
assert 'MaterialPreference(demand, contract.def, x.def)' in read('AutoProduction.cs')
assert 'ConsumerPreferences.WantsDrug(pawn, t)' in read('ExternalJobs.cs')
assert 'ConsumerPreferences.WantsDrug(pawn, stack)' in read('ShopShopping.cs')
def clamp(x,a,b):return max(a,min(b,x))
def mood(points):return clamp(1+.05*points,.05,2.5)
assert mood(-16)<mood(0)<mood(10)
def thermal(cold_need,heat_need,cold_gain,heat_gain):
    return .045*(clamp(cold_gain,-cold_need,cold_need)+clamp(heat_gain,-heat_need,heat_need))
assert thermal(20,0,15,0)>thermal(20,0,5,0)
assert thermal(20,0,-10,0)<0
assert thermal(0,20,0,10)>0
assert thermal(0,0,20,20)==0
def score(v,s,p,b): return v*s/(1+2*p/max(1,b))
assert score(1,1.3,12,100)>score(1,1,10,100)
assert score(1,1,5,100)>score(1,1,10,100)
assert score(1,1,12,10)<score(1,1,12,100)
assert 55*1.8>55*1.4>55
def material(cold,heat,c,h,observed):return clamp(1+.15*observed+.025*(cold*(c-1)+heat*(h-1)),.65,1.8)
assert material(20,0,1.8,1,0)>material(20,0,1,1,0)
assert material(0,20,1,1.8,0)>material(0,20,1,1,0)
assert material(0,0,2,2,0)==1
print('v26.1: personalized score, thermal marginal benefit, mood, policy gate, service, soft material preference and save wiring checks passed.')
