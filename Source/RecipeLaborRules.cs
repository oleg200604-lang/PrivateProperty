namespace PrivateProperty
{
    internal static class RecipeLaborRules
    {
        internal static bool MeetsMinimum(int level, int minimum, bool disabled) =>
            !disabled && level >= 0 && level >= minimum;
    }
}
