"""Selection regression models and wiring, not a loaded RimWorld scenario."""
from pathlib import Path
r=Path(__file__).resolve().parents[1]
src=lambda name: (r/'Source'/name).read_text()
consumer=src('ShopConsumer.cs')
shopping=src('ShopShopping.cs')
demand=src('MarketDemand.cs')
assert 'FoodOfferValue(pawn, t, shop)' in consumer
assert 'HasEnoughCarriedFood(pawn)' in consumer and 'CarriedNutrition(pawn) >= MissingNutrition(pawn)' in consumer
assert 'if (pref < FoodPreferability.MealSimple) return .75f' in consumer # soft preference, not exclusion
assert 'FoodPreferability.MealSimple' not in demand
assert 'bool free = IsFreeFood(pawn, vanilla)' in consumer
assert 'original?.def == JobDefOf.Ingest' in consumer
assert 'ShopUtility.CanVisitOffer(pawn, shop, t, units)' in consumer
assert 'ShopConsumer.HasEnoughCarriedFood(pawn)' in demand and 'FoodOfferValue' in demand
assert 'Postfix(Pawn __0, ref Job __result)' in shopping and 'Priority.Last' in shopping
assert 'ShopUtility.BlockOrdinaryUse(__result.targetA.Thing, __0)' in shopping
assert 'FoodShoppingTrace.ShouldFallback(pawn)' in consumer and 'CurLevelPercentage > .30f' in consumer
assert 'ShopConsumer.FoodFallback(pawn)' in src('Employment.cs')
assert 'RetailCheck.Matches(pawn, t)' in src('Patches.cs')
assert 'buyer = oldBuyer; item = oldItem;' in src('FoodShoppingTrace.cs')
assert 'FoodShoppingTrace.Describe(pawn)' in src('ITab_Pawn_Property.cs')
# Independent selection example from the user's test: all food listed, balance sufficient, price 1.
def choose(free, inventory, need, cash, offers):
    if inventory >= need or cash <= 0: return None
    best=free*1.05; selected=None
    for name,value,price,allowed,reachable in offers:
        score=value/(1+2*price/max(cash,1)+price/80)
        if allowed and reachable and price<=cash and score>best:
            selected=name; best=score
    return selected
meal=('meal',1,1,True,True)
raw=('raw',.45,1,True,True)
assert choose(0,0,.7,10,[meal])=='meal'
assert choose(0,.1,.7,10,[meal])=='meal'
assert choose(0,.8,.7,10,[meal]) is None
assert choose(1,0,.7,10,[meal]) is None
assert choose(0,0,.7,0,[meal]) is None
assert choose(0,0,.7,10,[('blocked',1,1,True,False)]) is None
assert choose(0,0,.7,10,[('policy',1,1,False,True)]) is None
assert choose(0,0,.7,10,[raw])=='raw'
print('v27.1 food-only retail selection, free-food preservation, inventory sufficiency, budget/policy/access and diagnostics wiring passed.')
