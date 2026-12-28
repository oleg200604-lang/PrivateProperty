"""Regression source wiring and independent money/zone models; not a RimWorld runtime test."""
from pathlib import Path
import xml.etree.ElementTree as ET
r = Path(__file__).resolve().parents[1]
bank = (r/'Source/Bank.cs').read_text()
utility = (r/'Source/BankUtility.cs').read_text()
ui = (r/'Source/Window_Bank.cs').read_text()
zones = (r/'Source/MapComponent_Properties.cs').read_text()
tab = (r/'Source/MainTabWindow_Property.cs').read_text()
for method in ('TryTransferColonyToPawn','TryTransferPawnToColony'):
    assert method in bank and method in ui
assert 'DepositColonySilver' in ui and 'bank.CreditColony(placed)' in utility
assert 'GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Direct)' in utility
assert 'if (part.Spawned) part.DeSpawn();' in utility
assert 'if (editing || showPropertyOverlay)' in zones
assert 'selected.map == map' in zones
assert 'target != null && p != target' in zones
assert 'Scribe_Values.Look(ref showPropertyOverlay' not in zones
assert 'new Designator_ErasePropertyCells(area)' in tab
for v in ('1.6','1.7'):
    x = ET.parse(r/v/'Defs/DesignationCategoryDefs/PrivateProperty.xml')
    assert x.findtext('DesignationCategoryDef/defName') == 'PP_Property'
    assert 'PrivateProperty.Designator_PropertyList' in [n.text for n in x.findall('DesignationCategoryDef/specialDesignatorClasses/li')]
    assert ET.parse(r/v/'Defs/MainButtonDefs/PrivateProperty.xml').find('MainButtonDef') is None
# Independent model: deposit partial capacity, transfer between accounts, withdraw.
stock, vault, colony, pawn = 100, 50, 20, 30
total = stock + vault
n = min(stock, 75, 35)
stock -= n; vault += n; colony += n
assert (stock,vault,colony,pawn)==(65,85,55,30)
def move(a,b,n,cap=2**31-1):
    if n<=0 or n>a or b>cap-n: return a,b
    return a-n,b+n
colony,pawn=move(colony,pawn,25)
assert (colony,pawn)==(30,55)
pawn,colony=move(pawn,colony,10)
assert (colony,pawn)==(40,45)
assert move(colony,pawn,41)==(colony,pawn)
assert move(10,2**31-1,1)==(10,2**31-1)
colony-=20; vault-=20; stock+=20
assert colony+pawn==vault and stock+vault==total
# scoped erase never clears a neighbor.
grid={1:'A',2:'A',3:'B'}
for c in (2,3):
    if grid.get(c)=='A': del grid[c]
assert grid=={1:'A',3:'B'}
print('v27: property tab, overlay, scoped erase, bank deposit/transfer wiring and conservation model passed.')
