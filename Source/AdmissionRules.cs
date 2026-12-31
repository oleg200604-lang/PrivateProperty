using System;

namespace PrivateProperty
{
    internal static class AdmissionRules
    {
        internal static int PrivatePrice(double assetValue, int cells, float personality)
        {
            if (double.IsNaN(assetValue) || double.IsInfinity(assetValue)) assetValue = 0;
            if (float.IsNaN(personality) || float.IsInfinity(personality)) personality = 1;
            double scale = Math.Max(.5, Math.Min(2, personality));
            return (int)Math.Max(1, Math.Min(30, Math.Ceiling((1 + Math.Min(15, Math.Max(0, assetValue) /
                Math.Max(200d, Math.Max(0, cells) * 20d))) * scale)));
        }

        // A paid/exempt visit is valid until physically leaving; a failed crossing
        // does not buy any use rights. Existing occupants have no retroactive fee.
        internal static bool MayUse(bool inside, bool hasVisit, bool approved, bool affordable)
            => inside ? !hasVisit || approved : affordable;
    }
}
