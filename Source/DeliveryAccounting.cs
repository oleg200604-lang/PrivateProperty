using System;

namespace PrivateProperty
{
    // Pure state arithmetic shared by the actual game order and the executable regression test.
    internal static class DeliveryAccounting
    {
        internal static int LegacyArrived(int arrived, int paid) => arrived < 0 ? paid : arrived;
        internal static int Unpaid(int quantity, int paid) => Math.Max(0, quantity - paid);
        internal static int Confirm(int arrived, int paid, int pending) =>
            (int)Math.Min(Math.Max(0, paid), (long)Math.Max(0, arrived) + Math.Max(0, pending));
        internal static bool Complete(int quantity, int paid, int arrived, int pending) =>
            paid >= quantity && arrived >= quantity && pending == 0;
    }
}
