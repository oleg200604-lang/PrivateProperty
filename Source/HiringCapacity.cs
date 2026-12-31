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
        internal sealed class Assignment
        {
            internal int covered, focusSlot = -1;
            internal double quality;
        }

        // Rectangular Hungarian assignment, O(workers^2 * (slots + workers)).
        // Dummy slots mean a worker may remain unassigned. Cardinality dominates
        // quality, so a versatile expert cannot leave a real vacancy uncovered
        // just to maximize their own score on one job.
        internal static Assignment Best(double[,] fit, int focusWorker = -1)
        {
            int n = fit.GetLength(0), slots = fit.GetLength(1), m = slots + n;
            var result = new Assignment();
            if (n == 0 || slots == 0) return result;
            double max = 0;
            foreach (double q in fit) if (q > max && !double.IsInfinity(q)) max = q;
            double bonus = 1 + n * max;
            double Weight(int row, int col)
            {
                if (col >= slots) return 0;
                double q = fit[row, col];
                return q > 0 && !double.IsInfinity(q) ? bonus + q : 0;
            }
            var u = new double[n + 1]; var v = new double[m + 1];
            var p = new int[m + 1]; var way = new int[m + 1];
            for (int i = 1; i <= n; i++)
            {
                p[0] = i;
                int j0 = 0;
                var min = new double[m + 1];
                var used = new bool[m + 1];
                for (int j = 1; j <= m; j++) min[j] = double.PositiveInfinity;
                do
                {
                    used[j0] = true;
                    int i0 = p[j0], j1 = 0;
                    double delta = double.PositiveInfinity;
                    for (int j = 1; j <= m; j++)
                        if (!used[j])
                        {
                            double cur = -Weight(i0 - 1, j - 1) - u[i0] - v[j];
                            if (cur < min[j]) { min[j] = cur; way[j] = j0; }
                            if (min[j] < delta) { delta = min[j]; j1 = j; }
                        }
                    for (int j = 0; j <= m; j++)
                        if (used[j]) { u[p[j]] += delta; v[j] -= delta; }
                        else min[j] -= delta;
                    j0 = j1;
                } while (p[j0] != 0);
                do { int j1 = way[j0]; p[j0] = p[j1]; j0 = j1; } while (j0 != 0);
            }
            for (int j = 1; j <= slots; j++)
            {
                int worker = p[j] - 1;
                if (worker < 0) continue;
                double q = fit[worker, j - 1];
                if (!(q > 0) || double.IsInfinity(q)) continue;
                result.covered++;
                result.quality += q;
                if (worker == focusWorker) result.focusSlot = j - 1;
            }
            return result;
        }

        internal static int RawSlots(int tasks) => Math.Min(3, (Math.Max(0, tasks) + 7) / 8);
        internal static bool Vacancy(bool enabled, int employed, int max, int slots, int covered)
            => enabled && employed < max && slots > covered;
    }
}
