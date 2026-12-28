"""v31 static wiring and independent money/flow arithmetic; not a RimWorld runtime test."""
from pathlib import Path
import xml.etree.ElementTree as ET
r=Path(__file__).resolve().parents[1]
read=lambda f:(r/'Source'/f).read_text()
finance=read('BusinessFinance.cs'); payroll=read('PublicPayroll.cs'); demand=read('MarketDemand.cs')
orders=read('Orders.cs'); employment=read('Employment.cs')
assert 'Scribe_Deep.Look(ref cashFlow, "cashFlowV31")' in demand
assert 'ObserveRetailCash(map, store, silver)' in demand and 'ObserveExternalCash(map, silver, importing, scope)' in demand
assert 'if (ok) GameComponent_Market.Instance?.ObserveWholesaleCash(pawn.Map, o, total)' in orders
assert orders.count('ObserveWholesaleCash(')==1
assert 'ObservePrivateWage(area, c.wagePerHour)' in employment
assert employment.index('if (bank.TryTransfer(owner, c.pawn')<employment.index('ObservePrivateWage(area, c.wagePerHour)')
assert 'day.wholesale += amount' in finance and 'buyer.procurement += amount' in finance and 'seller.wholesale += amount' in finance
assert 'order.internalTransfer' in finance and 'CurrentDay(map)' in finance
assert 'publicPayrollV31", false' in payroll and 'publicWorkTimeV31' in payroll
assert 'EmploymentUtility.EmployerAreaOf(pawn) != null' in payroll
assert 'job?.workGiverDef == null' in payroll and 'job.def.defName.StartsWith("PP_"' in payroll
assert 'TransactionBudget.Available(null) - treasuryReserve >= wage' in payroll
assert 'bank.TryTransferColonyToPawn(pawn, wage)' in payroll
assert 'Credit(' not in payroll and 'ThingMaker' not in payroll
assert 'credit.ticks -= GenDate.TicksPerHour' in payroll and 'lastSample == now' in payroll
assert 'new Window_Finances(map)' in read('MainTabWindow_Economy.cs')
for v in ('1.6','1.7'):
    cat=ET.parse(r/v/'Defs/DesignationCategoryDefs/PrivateProperty.xml').find('DesignationCategoryDef')
    assert cat.findtext('defName') == 'PP_Property'
    tools=[x.text for x in cat.findall('specialDesignatorClasses/li')]
    assert len(tools)==len(set(tools))==6
    assert 'PrivateProperty.Designator_StorageSettings' in tools and 'PrivateProperty.Designator_PropertyList' in tools
    assert ET.parse(r/v/'Patches/AddPrivateZoneDesignator.xml').find('Operation') is None
    assert ET.parse(r/v/'Defs/MainButtonDefs/PrivateProperty.xml').find('MainButtonDef') is None
assert 'StorageRoles.OpenSettings(store)' in read('Designators.cs')
assert 'new Window_PropertyList()' in read('Designators.cs')
# One treasury payment conserves all backed claims. Protected reserve and commitments exclude unavailable funds.
def wage(treasury,pawn,committed,reserve,amount,enabled=True,work=True,backed=True):
    if not (enabled and work and backed and treasury-committed-reserve>=amount):
        return treasury,pawn
    return treasury-amount,pawn+amount
assert wage(100,20,30,40,5)==(95,25)
assert wage(100,20,60,40,5)==(100,20)
assert wage(100,20,0,0,5,False)==(100,20)
assert wage(100,20,0,0,5,work=False)==(100,20)
assert wage(100,20,0,0,5,backed=False)==(100,20)
assert sum(wage(100,20,30,40,5))==120
# Retail + wholesale turnover counted once; enterprise bilateral entries are not extra turnover.
retail,wholesale,imports,exports,wages=40,20,5,12,8
store=(retail,wholesale+imports+wages)
producer=(wholesale+exports,0)
assert store[0]-store[1]==7 and producer[0]-producer[1]==32
assert retail+wholesale==60
# Internal movement and account deposits are excluded; unpaid work makes no financial entry.
print('v31 cash flow, optional backed payroll, ownership Architect category and single observation checks passed.')
