using RimWorld;
using Verse;

namespace PrivateProperty
{
    public static class EmergencyUtility
    {
        /// <summary>Бій/небезпека: на карті є активна загроза.</summary>
        public static bool IsActive(Map map)
        {
            return map != null && map.dangerWatcher != null && map.dangerWatcher.DangerRating != StoryDanger.None;
        }
    }

    public static class PrivateZoneUtility
    {
        public static PropertyArea GetAt(IntVec3 cell, Map map)
        {
            return MapComponent_Properties.Of(map)?.GetAt(cell);
        }

        /// <summary>Обмеження стосуються лише людей гравця (колоністи, раби).</summary>
        private static bool IsRestrictedPawn(Pawn p)
        {
            return p.Faction == Faction.OfPlayer && p.RaceProps.Humanlike && !p.IsPrisoner;
        }

        public static bool CanAccess(PropertyArea area, Pawn pawn)
        {
            if (area == null || pawn == null) return true;
            Pawn owner = area.Owner;
            if (area.type == PrivateZoneType.Public) return PublicAdmission.CanAccess(area, pawn);
            if (!AssetOwnership.ValidOwner(owner)) return true;      // без власника: вільно (тимчасове правило)
            if (!IsRestrictedPawn(pawn)) return true;
            if (pawn == owner || RetailCheck.AllowsArea(pawn, area)) return true;
            if (area.IsResident(pawn) || area.IsEmployee(pawn)) return true;             // резидент: постійний доступ
            if (EmergencyUtility.IsActive(area.map)) return true; // надзвичайний режим
            return area.HasValidPass(pawn);
        }

        /// <summary>Рух: магазини відкриті для всіх, але товар усередині лишається закритим (див. CanAccess).</summary>
        public static bool CanEnter(PropertyArea area, Pawn pawn)
        {
            if (area != null && area.type == PrivateZoneType.Shop && area.Owner != null) return true;

            // Хто вже всередині цієї власності (її зафарбували навколо нього, або пустили й пропуск скінчився),
            // вільно рухається в її межах і може відчинити двері, щоб вийти. Речі лишаються закритими (CanAccess).
            if (area != null && pawn != null && pawn.Spawned && pawn.Map == area.map
                && GetAt(pawn.Position, pawn.Map) == area) return true;

            return CanAccess(area, pawn);
        }

        public static bool CanEnterCell(IntVec3 cell, Pawn pawn)
        {
            if (pawn == null) return true;
            return CanEnter(GetAt(cell, pawn.Map), pawn);
        }

        public static bool CanAccessCell(IntVec3 cell, Pawn pawn)
        {
            if (pawn == null) return true;
            return CanAccess(GetAt(cell, pawn.Map), pawn);
        }
    }
}
