"""Structural call-order checks; engine path/reservation/save behavior requires a real game."""
from pathlib import Path
from xml.etree import ElementTree as ET
r=Path(__file__).resolve().parents[1]
read=lambda name:(r/'Source'/name).read_text()
o=read('Orders.cs'); a=read('AutoProduction.cs'); scope=read('FoodShoppingTrace.cs')
g=o[o.index('public class WorkGiver_DeliverOrders'):o.index('public class JobDriver_DeliverOrder')]
assert g.index('using (RetailCheck.EnterOrder') < g.index('t.IsForbidden(pawn)') < g.index('sup.Invite(')
assert 'RetailCheck.AllowsArea(pawn, area)' in read('PrivateZoneUtility.cs')
assert 'orderArea?.map?.reachability.ClearCache()' in scope
d=o[o.index('public class JobDriver_DeliverOrder'):o.index('public class JobDriver_ResumeDelivery')]
assert d.index('TryStartCarry(part, count)') < d.index('!OrderUtility.TryPay(o, pawn, count)') < d.index('o.delivered += count')
assert d.index('o.delivered += count') < d.index('o.shipmentCount = count') < d.index('OrderUtility.ConfirmArrival')
assert 'TryPay(' not in o[o.index('public class JobDriver_ResumeDelivery'):]
assert 'DeliveryAccounting.Complete(o.quantity, o.delivered, o.Arrived, o.shipmentCount)' in o
assert 'Scribe_References.Look(ref shipment, "shipmentV38")' in o
assert 'o.InTransit || o.ready <= 0' in o
assert 'if (o.delivered > 0 || best.price > o.agreedPerUnit)' in a
assert 'if (prices.Count > 0) return prices.Min();' in a
assert 'q => o.buyerAreaId >= 0 && q.physical' in a
for version in ['1.6','1.7']:
    xml=ET.parse(r/version/'Defs/JobDefs/Jobs_PrivateProperty.xml')
    defs={x.findtext('defName'):x.findtext('driverClass') for x in xml.findall('JobDef')}
    assert defs['PP_ResumeDelivery']==defs['PP_ResumeCarriedDelivery']=='PrivateProperty.JobDriver_ResumeDelivery'
for lang in ['English','Ukrainian (Українська)']:
    keys={x.tag for x in ET.parse(r/'Languages'/lang/'Keyed/Keys.xml').getroot()}
    import re
    assert set(re.findall(r'"(PP_Delivery\w+)"',o))<=keys
print('v38 access, physical staging, paid/arrived state, safe recovery, stock priority and localized reasons checked.')
