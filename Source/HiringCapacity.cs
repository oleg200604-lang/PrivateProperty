using System;

namespace PrivateProperty
{
    // One person can cover one simultaneous work slot, even if qualified for all.
    internal static class HiringCapacity
    {
        internal static int Covered(bool[,] fit)
        {
            int workers = fit.GetLength(0), slots = fit.GetLength(1);
            var assigned = new int[slots];
            for (int s = 0; s < slots; s++) assigned[s] = -1;
            bool Match(int worker, bool[] visited)
            {
                for (int s = 0; s < slots; s++)
                {
                    if (!fit[worker, s] || visited[s]) continue;
                    visited[s] = true;
                    if (assigned[s] < 0 || Match(assigned[s], visited))
                    { assigned[s] = worker; return true; }
                }
                return false;
            }
            int result = 0;
            for (int w = 0; w < workers; w++) if (Match(w, new bool[slots])) result++;
            return result;
        }
        internal static int RawSlots(int tasks) => Math.Min(3, (Math.Max(0, tasks) + 7) / 8);
        internal static bool Vacancy(bool enabled, int employed, int max, int slots, int covered)
            => enabled && employed < max && slots > covered;
    }
}
