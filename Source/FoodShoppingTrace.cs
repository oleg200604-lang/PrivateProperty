using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // Diagnostic-only, per-game data. Never generates market events or changes saved balances.
    public sealed class FoodShoppingTrace : GameComponent
    {
        private sealed class Entry
        {
            public int tick = -1;
            public string decision, transaction;
        }
        private readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        public FoodShoppingTrace(Game game) { }
        private static FoodShoppingTrace Instance => Current.Game?.GetComponent<FoodShoppingTrace>();
        private Entry For(Pawn pawn)
        {
            if (!entries.TryGetValue(pawn.thingIDNumber, out Entry e))
                entries[pawn.thingIDNumber] = e = new Entry();
            return e;
        }
        public static void Decision(Pawn pawn, string reason)
        {
            if (pawn == null || Instance == null) return;
            var e = Instance.For(pawn);
            e.tick = Find.TickManager.TicksGame;
            e.decision = reason;
        }
        public static void Transaction(Pawn pawn, string reason)
        {
            if (pawn != null && Instance != null) Instance.For(pawn).transaction = reason;
        }
        internal static bool ShouldFallback(Pawn pawn)
        {
            if (pawn == null || Instance == null) return false;
            var e = Instance.For(pawn);
            int now = Find.TickManager.TicksGame;
            if (e.tick >= 0 && now - e.tick < 600) return false;
            e.tick = now; // throttle even when no candidates exist
            return true;
        }
        public static string Describe(Pawn pawn)
        {
            if (pawn == null || Instance == null || !Instance.entries.TryGetValue(pawn.thingIDNumber, out Entry e))
                return "PP_FoodTraceNever".Translate();
            return (e.decision ?? "PP_FoodTraceNever".Translate().ToString()) +
                (e.transaction == null ? "" : "\n" + e.transaction);
        }
    }

    // Only the explicit purchase check may see through this mod's ownership-forbidden rule.
    // Vanilla forbiddance, food policy, path and reservation checks still run. No global access flag.
    internal sealed class RetailCheck : System.IDisposable
    {
        [System.ThreadStatic] private static Pawn buyer;
        [System.ThreadStatic] private static Thing item;
        [System.ThreadStatic] private static PropertyArea orderArea;
        private readonly Pawn oldBuyer;
        private readonly Thing oldItem;
        private readonly PropertyArea oldArea;
        private RetailCheck(Pawn p, Thing t, PropertyArea area = null)
        {
            oldBuyer = buyer; oldItem = item; oldArea = orderArea;
            buyer = p; item = t; orderArea = p == null ? null : area;
            orderArea?.map?.reachability.ClearCache();
        }
        internal static RetailCheck Enter(Pawn p, ShopStore s, Thing t) =>
            new RetailCheck(s != null && p != null && s.Owner != p && s.Lists(t) ? p : null, t);
        // Only a representative with a real, allocated contract may evaluate/reserve this exact stack.
        // This is a scoped visibility exception, not permission to use foreign goods normally.
        internal static RetailCheck EnterOrder(Pawn p, ProductionOrder order, Thing t) =>
            new RetailCheck(order != null && OrderUtility.OrderFor(p, t) == order ? p : null, t,
                t != null && t.Spawned ? PrivateZoneUtility.GetAt(t.Position, t.Map) : null);
        internal static bool AllowsArea(Pawn p, PropertyArea area) =>
            buyer != null && buyer == p && orderArea != null && orderArea == area;
        internal static bool Matches(Pawn p, Thing t) => buyer != null && buyer == p && item == t;
        public void Dispose()
        {
            orderArea?.map?.reachability.ClearCache();
            buyer = oldBuyer; item = oldItem; orderArea = oldArea;
        }
    }
}
