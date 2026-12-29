using System;
using PrivateProperty;
static void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
}
Check(DeliveryAccounting.LegacyArrived(-1, 23) == 23, "legacy paid counter");
Check(DeliveryAccounting.LegacyArrived(0, 23) == 0, "new pending survives save");
Check(DeliveryAccounting.Unpaid(60, 0) == 60, "failed stage: no change");
Check(DeliveryAccounting.Unpaid(60, 35) == 25, "only unpaid reserved");
Check(!DeliveryAccounting.Complete(60, 60, 35, 25), "paid but not delivered");
Check(!DeliveryAccounting.Complete(60, 60, 35, 0), "lost or cancelled batch not complete");
Check(DeliveryAccounting.Confirm(35, 60, 25) == 60, "confirmed destination");
Check(DeliveryAccounting.Complete(60, 60, 60, 0), "complete");
Check(DeliveryAccounting.Confirm(60, 60, 25) == 60, "no double counting");
Check(DeliveryAccounting.Confirm(int.MaxValue, int.MaxValue, int.MaxValue) == int.MaxValue, "no overflow");
Console.WriteLine("10 executable delivery-accounting checks passed (no game engine).");
