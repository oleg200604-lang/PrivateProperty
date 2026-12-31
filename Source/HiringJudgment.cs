using System;
using System.Collections.Generic;
using System.Linq;

namespace PrivateProperty
{
    // Bounded estimates, not modifications to RimWorld stats or wages.
    internal static class HiringJudgment
    {
        private static double Clamp(double x, double lo, double hi, double fallback = 1) =>
            double.IsNaN(x) || double.IsInfinity(x) ? fallback : Math.Max(lo, Math.Min(hi, x));

        internal static double Quality(double skill, double passion, double speed)
        {
            double qualification = skill < 0 ? 1 : .65 + .0675 * Clamp(skill, 0, 20, 0);
            return qualification * (.65 + .35 * Clamp(speed, .2, 2.5)) *
                (1 + .045 * Clamp(passion, 0, 2, 0));
        }

        // Quality represents the marginal improvement to the whole team's best
        // coverage, not the applicant's highest skill in an unrelated profession.
        internal static double EmployerMerit(double marginal, int wage, double market,
            double wageFactor, double opinion, double socialFactor, double formerLoyalty)
        {
            double cost = wage / Clamp(market, 1, 24);
            return marginal - .25 * (cost - 1) / Clamp(wageFactor, .5, 2)
                + .10 * Clamp(opinion, -1, 1, 0) * Clamp(socialFactor, 0, 2)
                + .05 * Clamp(formerLoyalty, -1, 1, 0);
        }

        // Employer-proposing deferred acceptance: each business can make one
        // hire per round; each worker keeps their preferred acceptable offer.
        // Each proposal is consumed at most once. Sorted keys give deterministic ties.
        internal static List<T> Match<T>(IEnumerable<T> offers, Func<T, int> business,
            Func<T, int> worker, Func<T, double> merit, Func<T, double> appeal)
        {
            var queues = offers.GroupBy(business).ToDictionary(g => g.Key, g =>
                new Queue<T>(g.OrderByDescending(merit).ThenBy(worker)));
            var pending = new Queue<int>(queues.Keys.OrderBy(x => x));
            var held = new Dictionary<int, T>();
            while (pending.Count > 0)
            {
                int firm = pending.Dequeue();
                var queue = queues[firm];
                if (queue.Count == 0) continue;
                T offer = queue.Dequeue();
                int applicant = worker(offer);
                if (!held.TryGetValue(applicant, out T previous))
                    held[applicant] = offer;
                else if (appeal(offer) > appeal(previous) ||
                    appeal(offer) == appeal(previous) && firm < business(previous))
                {
                    held[applicant] = offer;
                    pending.Enqueue(business(previous));
                }
                else pending.Enqueue(firm);
            }
            return held.Values.OrderBy(business).ToList();
        }
    }
}
