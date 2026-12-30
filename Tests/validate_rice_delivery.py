"""v37 physical stock, rerouting and forecast regression; independent models, not RimWorld runtime."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
read=lambda f:(root/'Source'/f).read_text()
a=read('AutoProduction.cs'); raw=read('RawSupply.cs'); o=read('Orders.cs'); m=read('MarketDemand.cs')
assert 'CropFarm(area)' in raw and 'export == null && (growing.Count == 0 || !CropFarm(area))' in raw
assert 'AssetOwnership.OwnerOf(item) != area.Owner' in raw and 'StorageRole.None' in raw
assert 'Growing(area).Any(g => g.Value.plant.harvestedThingDef == item.def) && !OrderUtility.BenchesIn(area).Any()' in raw
assert 'area.autoRawSupply && export != null' in raw and 'export?.GetStoreSettings()' in raw
assert 'OrderUtility.ExportEligible(t, area, planning.FarmCrops(area))' in m and 'ExportEligible(t, sup, cropDefs)' in o
assert 'AutoProduction.TryReplaceStalledRaw(comp, o)' in raw
assert 'OrderUtility.AllocatedFor(o, t) > 0' in a and 'price > o.agreedPerUnit' in a
assert 'SupplierCompetition.Uncommitted(comp, map, o.def)' in a
assert 'OrderUtility.Cancel(o);' in a and 'replacement.parentOrderId = o.parentOrderId' in a
assert 'NoteParentProgress(o)' in o and 'OrderUtility.NoteParentProgress(replacement)' in a
assert 'RetailCheck.EnterOrder(pawn, o, t)' in o
assert 'OrderUtility.OrderFor(p, t) == order' in read('FoodShoppingTrace.cs')
assert '!ShopConsumer.RoutineFood(pawn, def)' in m and 'HasBabyFoodDemand(map, key, row.def)' in a
assert 'o.delivered > 0' in a and 'r.retail > 0' in a
assert 'PP_DiagnosticsOrderStock' in read('Window_Diagnostics.cs')
def eligible(owner, plot_owner, role, crop, bench=False, bank=False, forbidden=False, export_filter=True):
    return owner is not None and owner==plot_owner and not bank and not forbidden and (
        role=='export' and export_filter or role=='normal' and crop and not bench)
assert eligible('A','A','normal',True)
assert eligible('B','B','export',True)
assert not eligible(None,'A','normal',True)
assert not eligible('B','A','normal',True)
assert not eligible('A','A','normal',True,bench=True)
assert not eligible('A','A','shop',True)
assert not eligible('A','A','export',True,bank=True)
# Test scenario: 60 outstanding units; first farm has nothing allocated,
# second normal farm has 355 units, 80 already committed elsewhere.
def replace(remaining, stock, committed, ask, agreed, budget, current=0, hours=2):
    if current>0 or hours<2 or ask>agreed: return 0
    return min(remaining,max(stock-committed,0),budget//ask)
assert replace(60,355,80,1,1,60)==60
assert replace(60,355,350,1,1,60)==5
assert replace(60,355,80,2,1,60)==0 # historical same-price reroute; v38 creates separate bounded higher-price contract
assert replace(60,355,80,1,1,20)==20
assert replace(60,355,80,1,1,60,current=1)==0
# A previous partially delivered shipment remains paid, the replacement buys only the remainder.
qty,paid=60,29
assert paid+replace(qty-paid,355,0,1,1,31)==qty
def forecast(baby_food,baby,real_sales):
    return (not baby_food) or baby or real_sales>0
assert not forecast(True,False,0) and forecast(True,True,0) and forecast(True,False,1)
print('v37 ordinary farm stock, scoped delivery, price-safe rerouting, parent progress and baby food regression passed.')
