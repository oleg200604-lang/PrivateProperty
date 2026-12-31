namespace PrivateProperty
{
    // Vanilla plant-work drivers operate on a real plant, whereas sowing
    // and mining may use a cell target. No permissions are decided here.
    internal static class RawJobTargetRules
    {
        internal static bool RequiresPlant(string name) =>
            name == "Harvest" || name == "HarvestDesignated" || name == "CutPlant";

        internal static bool Valid(string name, bool targetValid, bool plantTarget) =>
            targetValid && (!RequiresPlant(name) || plantTarget);
    }
}
