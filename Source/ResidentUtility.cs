using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    /// <summary>
    /// Резиденти: дружина/кохана/наречена власника та його діти до 18 років.
    /// Заселяються автоматично, коли у власності є вільне ліжко; ліжко закріплюється за ними.
    /// Резидент має постійний доступ у власність (без пропуску).
    /// </summary>
    public static class ResidentUtility
    {
        public const int ChildAgeLimit = 18;

        public static bool IsFamily(Pawn owner, Pawn c)
        {
            if (owner?.relations == null || c?.relations == null) return false;
            if (owner.relations.DirectRelationExists(PawnRelationDefOf.Spouse, c) ||
                c.relations.DirectRelationExists(PawnRelationDefOf.Spouse, owner)) return true;
            if (owner.relations.DirectRelationExists(PawnRelationDefOf.Lover, c) ||
                c.relations.DirectRelationExists(PawnRelationDefOf.Lover, owner)) return true;
            if (owner.relations.DirectRelationExists(PawnRelationDefOf.Fiance, c) ||
                c.relations.DirectRelationExists(PawnRelationDefOf.Fiance, owner)) return true;
            // «Дитина» — похідний зв'язок, тому дивимось з боку дитини: власник є її батьком/матір'ю.
            if (c.ageTracker != null && c.ageTracker.AgeBiologicalYears < ChildAgeLimit &&
                c.relations.DirectRelationExists(PawnRelationDefOf.Parent, owner)) return true;
            return false;
        }

        public static bool IsEligible(Pawn owner, Pawn c)
        {
            if (owner == null || c == null || c == owner || c.Dead || c.Destroyed) return false;
            if (c.Faction != Faction.OfPlayer || !c.RaceProps.Humanlike || c.IsPrisoner) return false;
            return IsFamily(owner, c);
        }

        /// <summary>Власність, де пішак є резидентом (або null).</summary>
        public static PropertyArea HomeOf(Pawn pawn)
        {
            if (pawn == null) return null;
            foreach (Map map in Find.Maps)
            {
                MapComponent_Properties comp = MapComponent_Properties.Of(map);
                if (comp == null) continue;
                foreach (PropertyArea a in comp.properties)
                    if (a.IsResident(pawn)) return a;
            }
            return null;
        }

        /// <summary>Вільне (нічиє) ліжко для колоністів у цій власності, яким може користуватись кандидат.</summary>
        public static Building_Bed FreeBedFor(PropertyArea area, Pawn candidate)
        {
            Map map = area.map;
            if (map == null) return null;
            var seen = new HashSet<Building_Bed>();
            foreach (IntVec3 c in area.cells)
            {
                if (!c.InBounds(map)) continue;
                List<Thing> things = map.thingGrid.ThingsListAt(c);
                for (int i = 0; i < things.Count; i++)
                {
                    if (!(things[i] is Building_Bed bed) || !seen.Add(bed)) continue;
                    if (!bed.Spawned || bed.ForPrisoners || bed.Medical) continue;
                    if (bed.OwnersForReading.Count > 0) continue;
                    if (!RestUtility.CanUseBedEver(candidate, bed.def)) continue;
                    return bed;
                }
            }
            return null;
        }

        /// <summary>Звільнити ліжко резидента, якщо воно стоїть у цій власності.</summary>
        public static void ReleaseBed(Pawn pawn, PropertyArea area)
        {
            Building_Bed bed = pawn?.ownership?.OwnedBed;
            if (bed != null && bed.Spawned && GetAreaOf(bed) == area) pawn.ownership.UnclaimBed();
        }

        private static PropertyArea GetAreaOf(Thing t)
        {
            return t != null && t.Spawned ? PrivateZoneUtility.GetAt(t.Position, t.Map) : null;
        }

        /// <summary>Прибрати невалідних резидентів і заселити нових. Повертає true, якщо щось змінилось.</summary>
        public static bool Tick(PropertyArea area)
        {
            bool changed = false;
            Pawn owner = area.Owner;

            for (int i = area.Residents.Count - 1; i >= 0; i--)
            {
                Pawn r = area.Residents[i];
                if (area.type != PrivateZoneType.Residence || owner == null || owner.Dead || !IsEligible(owner, r) ||
                    r.ownership?.OwnedBed == null || GetAreaOf(r.ownership.OwnedBed) != area)
                {
                    area.RemoveResident(r);
                    changed = true;
                }
            }

            if (!area.autoResidents || owner == null || owner.Dead) return changed;
            if (area.type != PrivateZoneType.Residence || area.map == null) return changed;

            foreach (Pawn c in area.map.mapPawns.FreeColonists)
            {
                if (area.IsResident(c) || !IsEligible(owner, c) || HomeOf(c) != null) continue;
                Building_Bed bed = FreeBedFor(area, c);
                if (bed == null) continue;

                area.AddResident(c);
                bed.CompAssignableToPawn.TryAssignPawn(c); // закріпити ліжко за резидентом
                Messages.Message("PP_ResidentMoved".Translate(c.LabelShort, area.label, owner.LabelShort),
                    new LookTargets(c), MessageTypeDefOf.NeutralEvent, false);
                changed = true;
            }
            return changed;
        }
    }
}
