using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    public static class PropertyMood
    {
        public static ThoughtDef OwnProperty => DefDatabase<ThoughtDef>.GetNamedSilentFail("PP_OwnProperty");
        public static ThoughtDef Luxury => DefDatabase<ThoughtDef>.GetNamedSilentFail("PP_Luxury");
        public static ThoughtDef AteAtOwnTable => DefDatabase<ThoughtDef>.GetNamedSilentFail("PP_AteAtOwnTable");

        /// <summary>
        /// -1, якщо колоніст не у своїй власності; інакше стадія 0..3 за "вражаючістю" кімнати.
        /// </summary>
        public static int OwnStage(Pawn p)
        {
            if (p == null || !p.Spawned || p.Map == null) return -1;
            PropertyArea area = PrivateZoneUtility.GetAt(p.Position, p.Map);
            if (area == null || area.Owner != p) return -1;

            Room room = p.GetRoom();
            float score = (room == null || room.PsychologicallyOutdoors) ? 0f : room.GetStat(RoomStatDefOf.Impressiveness);
            return RankOf(score);
        }

        /// <summary>Ранг кімнати за вражаючістю: 0 скромна, 1 затишна, 2 вражаюча, 3 розкішна.</summary>
        public static int RankOf(float score)
        {
            if (score < 30f) return 0;
            if (score < 60f) return 1;
            if (score < 100f) return 2;
            return 3;
        }
    }

    /// <summary>Бонус до настрою, поки колоніст у власній приватній власності.</summary>
    public class ThoughtWorker_OwnProperty : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            int stage = PropertyMood.OwnStage(p);
            return stage < 0 ? ThoughtState.Inactive : ThoughtState.ActiveAtStage(stage);
        }
    }

    /// <summary>
    /// Бонус за розкіш понад потреби: зайві кімнати (понад 1 спальню, 1 їдальню, 1 кімнату),
    /// зважені за якістю. Діє, поки колоніст є власником, незалежно від того, де він зараз.
    /// </summary>
    public class ThoughtWorker_Luxury : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            CompPropertyLedger ledger = p.Ledger();
            if (ledger == null) return ThoughtState.Inactive;
            ledger.RefreshIfStale(2500);
            int stage = HouseUtility.LuxuryStage(ledger.luxuryPoints);
            return stage < 0 ? ThoughtState.Inactive : ThoughtState.ActiveAtStage(stage);
        }
    }

    /// <summary>Їжа у власній приватній власності дає окрему памʼять, що складається з ванільною "їв у гарній їдальні".</summary>
    [HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.ThoughtsFromIngesting))]
    public static class Patch_ThoughtsFromIngesting
    {
        public static void Postfix(Pawn ingester, ref List<FoodUtility.ThoughtFromIngesting> __result)
        {
            if (PropertyMood.AteAtOwnTable == null || __result == null) return;
            int stage = PropertyMood.OwnStage(ingester);
            if (stage < 0) return;
            __result.Add(new FoodUtility.ThoughtFromIngesting { thought = PropertyMood.AteAtOwnTable });
        }
    }
}
