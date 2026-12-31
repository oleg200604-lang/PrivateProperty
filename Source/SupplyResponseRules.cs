namespace PrivateProperty
{
    internal static class SupplyResponseRules
    {
        internal const int UrgentRawSwapDelay = 500;

        internal static bool MayReplaceRaw(int now, int lastProgress, int routineDelay, bool urgent,
            int remaining, int allocated, bool inTransit)
        {
            return remaining > 0 && allocated == 0 && !inTransit &&
                (long)now - lastProgress >= (urgent ? UrgentRawSwapDelay : routineDelay);
        }

        internal static bool RetailPass(bool regular, bool basicsFirst) => regular || basicsFirst;
        internal static bool RetailProduct(bool regular, bool basic) => regular || basic;
        // Outstanding units have already been subtracted from the live shop demand.
        // Permit one extra basic-food lot, but never stack new open bids or duplicate
        // paid shipments, manual orders or manufacturing input orders.
        internal static bool MayAddRetailLot(bool necessaryFood, int active, bool allAcceptedAutomatic,
            bool inTransit, float netProcurement)
        {
            return active == 0 || necessaryFood && active == 1 && allAcceptedAutomatic &&
                !inTransit && netProcurement > 0;
        }

        internal static float Investment(float ordinary, bool necessaryFood) =>
            necessaryFood ? 1f : ordinary;
    }
}
