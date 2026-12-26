using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    /// <summary>Власник житла час від часу запрошує друзів: це звичайний GuestPass на пів доби.</summary>
    public static class FriendInviteUtility
    {
        public const int OpinionThreshold = 20;                 // ванільний поріг «друг»
        public const int MaxGuests = 3;                         // одночасно в одному будинку
        public const float ChancePerCheck = 0.35f;              // перевірка раз на ігрову годину
        public const int PassTicks = GenDate.TicksPerHour * 12;

        public static bool IsFriend(Pawn owner, Pawn c)
        {
            if (owner == null || c == null || c == owner) return false;
            if (owner.relations == null || c.relations == null) return false;
            return owner.relations.OpinionOf(c) >= OpinionThreshold && c.relations.OpinionOf(owner) >= OpinionThreshold;
        }

        public static bool Tick(PropertyArea area)
        {
            Pawn owner = area.Owner;
            if (owner == null || owner.Dead || !owner.Spawned || area.map == null) return false;
            if (area.type != PrivateZoneType.Residence) return false;
            if (area.ActivePassCount >= MaxGuests || !Rand.Chance(ChancePerCheck)) return false;

            List<Pawn> candidates = area.map.mapPawns.FreeColonists
                .Where(c => c != owner && !c.Downed && IsFriend(owner, c) && !area.IsResident(c) && !area.HasValidPass(c))
                .ToList();
            if (candidates.Count == 0) return false;

            area.Invite(candidates.RandomElement(), PassTicks);
            return true;
        }
    }

    /// <summary>Вільний час: піти в гості до друга, який запросив і зараз удома.</summary>
    public class JoyGiver_VisitFriend : JoyGiver
    {
        public override Job TryGiveJob(Pawn pawn)
        {
            Map map = pawn.Map;
            if (map == null || pawn.Faction != Faction.OfPlayer) return null;
            MapComponent_Properties comp = MapComponent_Properties.Of(map);
            if (comp == null) return null;

            var hosts = new List<PropertyArea>();
            foreach (PropertyArea a in comp.properties)
            {
                Pawn host = a.Owner;
                if (host == null || host == pawn || host.Dead || !host.Spawned || host.Downed) continue;
                if (a.IsResident(pawn) || !a.HasValidPass(pawn)) continue;
                if (PrivateZoneUtility.GetAt(host.Position, map) != a) continue; // господар зараз удома
                hosts.Add(a);
            }
            if (hosts.Count == 0) return null;

            PropertyArea target = hosts.RandomElement();
            Pawn owner = target.Owner;
            if (!CellFinder.TryFindRandomCellNear(owner.Position, map, 3,
                    c => c.Standable(map) && PrivateZoneUtility.GetAt(c, map) == target
                         && pawn.CanReach(c, PathEndMode.OnCell, Danger.None),
                    out IntVec3 spot))
                return null;

            return JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("PP_VisitFriend"), spot, owner);
        }
    }

    /// <summary>Прийти до власника й побути поруч: ванільні розмови дають соціальну взаємодію та радість.</summary>
    public class JobDriver_VisitFriend : JobDriver
    {
        private const int VisitTicks = 3000;

        public override bool TryMakePreToilReservations(bool errorOnFailed) { return true; }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.B);
            this.FailOn(() =>
            {
                PropertyArea a = PrivateZoneUtility.GetAt(TargetA.Cell, pawn.Map);
                return a != null && !PrivateZoneUtility.CanAccess(a, pawn); // пропуск закінчився
            });

            yield return Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);

            Toil visit = Toils_General.Wait(VisitTicks);
            visit.socialMode = RandomSocialMode.SuperActive;
            visit.AddPreTickAction(() => JoyUtility.JoyTickCheckEnd(pawn, 1));
            yield return visit;
        }
    }
}
