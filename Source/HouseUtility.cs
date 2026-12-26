using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    public enum RoomCategory { Bedroom, Dining, Other }

    /// <summary>Одна кімната будинку з її оцінкою (ванільна вражаючість).</summary>
    public class RoomEntry
    {
        public RoomCategory category;
        public float score;
        public int rank;        // 0 скромна (не враховується), 1 затишна, 2 вражаюча, 3 розкішна
        public bool surplus;    // понад норму (1 спальня + 1 їдальня + 1 кімната)
        public IntVec3 anyCell;
    }

    /// <summary>Власність типу «Житло», розібрана на кімнати.</summary>
    public class HouseEntry
    {
        public PropertyArea area;
        public List<RoomEntry> rooms = new List<RoomEntry>();
    }

    public static class HouseUtility
    {
        public static RoomCategory CategoryOf(Room room)
        {
            string role = room.Role?.defName;
            if (role == "Bedroom" || role == "Barracks") return RoomCategory.Bedroom;
            if (role == "DiningRoom") return RoomCategory.Dining;
            return RoomCategory.Other;
        }

        /// <summary>
        /// Кімнати, що належать власності: закриті, не вулиця, і більша частина кімнати лежить у власності.
        /// Оцінка кімнати — ванільна вражаючість (краса, простір, чистота, багатство),
        /// тому дві-три комірки 1×2 з ліжком коштують менше за одну спальню з нормальними меблями.
        /// </summary>
        public static List<RoomEntry> RoomsOf(PropertyArea area)
        {
            var result = new List<RoomEntry>();
            Map map = area.map;
            if (map == null) return result;

            var tally = new Dictionary<Room, int>();
            var firstCell = new Dictionary<Room, IntVec3>();
            foreach (IntVec3 c in area.cells)
            {
                if (!c.InBounds(map)) continue;
                Room r = c.GetRoom(map);
                if (r == null || !r.ProperRoom || r.PsychologicallyOutdoors) continue;
                tally.TryGetValue(r, out int n);
                tally[r] = n + 1;
                if (n == 0) firstCell[r] = c;
            }

            foreach (KeyValuePair<Room, int> kv in tally)
            {
                Room r = kv.Key;
                if (kv.Value * 2 < r.CellCount) continue; // кімната здебільшого за межами власності
                float score = r.GetStat(RoomStatDefOf.Impressiveness);
                result.Add(new RoomEntry
                {
                    category = CategoryOf(r),
                    score = score,
                    rank = PropertyMood.RankOf(score),
                    anyCell = firstCell[r]
                });
            }
            result.Sort((a, b) => b.score.CompareTo(a.score));
            return result;
        }

        /// <summary>
        /// Норма: по одній найкращій кімнаті кожної категорії (спальня, їдальня, кімната).
        /// Решта — розкіш; її вага дорівнює рангу кімнати, тож комірки (ранг 0) не дають нічого.
        /// Позначає RoomEntry.surplus і повертає суму балів розкоші.
        /// </summary>
        public static int ComputeLuxury(List<HouseEntry> houses)
        {
            int points = 0;
            foreach (RoomCategory cat in Enum.GetValues(typeof(RoomCategory)))
            {
                List<RoomEntry> rooms = houses.SelectMany(h => h.rooms)
                    .Where(r => r.category == cat)
                    .OrderByDescending(r => r.score)
                    .ToList();
                for (int i = 0; i < rooms.Count; i++)
                {
                    rooms[i].surplus = i > 0;
                    if (i > 0) points += rooms[i].rank;
                }
            }
            return points;
        }

        /// <summary>Стадія думки «розкіш понад потреби» за балами; -1 — немає розкоші.</summary>
        public static int LuxuryStage(int points)
        {
            if (points <= 0) return -1;
            if (points <= 2) return 0;
            if (points <= 5) return 1;
            if (points <= 9) return 2;
            return 3;
        }
    }
}
