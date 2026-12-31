namespace PrivateProperty
{
    // Stable persisted values. Inherit is meaningful only on a single bill.
    public enum OutputOwnerMode
    {
        Workbench = 0,
        Colony = 1,
        Worker = 2,
        Colonist = 3,
        Inherit = 4
    }

    internal static class OutputOwnershipRules
    {
        internal static OutputOwnerMode EffectiveMode(OutputOwnerMode bench, OutputOwnerMode bill, bool signed)
        {
            if (signed) return OutputOwnerMode.Workbench;
            if (bill == OutputOwnerMode.Inherit) bill = bench;
            return bill == OutputOwnerMode.Colony || bill == OutputOwnerMode.Worker ||
                bill == OutputOwnerMode.Colonist ? bill : OutputOwnerMode.Workbench;
        }

        // Invalid/missing worker or recipient must not create accidental public property.
        // Fall back to the real bench owner (null only for a public bench).
        internal static T Choose<T>(OutputOwnerMode mode, T owner, T worker, T recipient) where T : class
        {
            switch (mode)
            {
                case OutputOwnerMode.Colony: return null;
                case OutputOwnerMode.Worker: return worker ?? owner;
                case OutputOwnerMode.Colonist: return recipient ?? owner;
                default: return owner;
            }
        }
    }
}
