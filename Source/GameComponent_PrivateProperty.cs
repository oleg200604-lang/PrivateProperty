using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    public class GameComponent_PrivateProperty : GameComponent
    {
        private readonly Dictionary<int, bool> lastEmergency = new Dictionary<int, bool>();

        public GameComponent_PrivateProperty(Game game) { }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % 250 != 0) return;
            bool daily = Find.TickManager.TicksGame % GenDate.TicksPerDay == 0;

            foreach (Map map in Find.Maps)
            {
                bool changed = false;

                bool emergency = EmergencyUtility.IsActive(map);
                lastEmergency.TryGetValue(map.uniqueID, out bool prev);
                if (emergency != prev) { changed = true; lastEmergency[map.uniqueID] = emergency; }

                MapComponent_Properties comp = MapComponent_Properties.Of(map);
                if (comp != null)
                {
                    bool hourly = Find.TickManager.TicksGame % GenDate.TicksPerHour == 0;
                    foreach (PropertyArea area in comp.properties)
                    {
                        if (area.Owner != null && !AssetOwnership.ValidOwner(area.Owner)) { area.SetOwner(null); changed = true; }
                        if (area.PruneExpired()) changed = true;
                        if (PublicAdmission.Venue(area)) PublicAdmission.Prune(area);
                        if (ResidentUtility.Tick(area)) changed = true;
                        if (hourly && FriendInviteUtility.Tick(area)) changed = true;
                        if (EmploymentUtility.Tick(area, hourly)) changed = true;
                    }
                }

                if (changed) map.reachability.ClearCache();

                foreach (Pawn pawn in map.mapPawns.FreeColonists)
                {
                    CompPropertyLedger ledger = pawn.Ledger();
                    if (ledger != null && Find.TickManager.TicksGame % 2500 == 0) ledger.RefreshIfStale(2500);
                }
            }

            if (daily)
            {
                try { EmploymentUtility.RunDaily(); }
                catch (System.Exception e) { Log.Warning("[PrivateProperty] Daily labor review failed: " + e.GetBaseException().Message); }
            }
            if (EmploymentUtility.RecruitmentDue(Find.TickManager.TicksGame))
            {
                try { EmploymentUtility.RunRecruitment(); }
                catch (System.Exception e) { Log.Warning("[PrivateProperty] Recruitment scan failed: " + e.GetBaseException().Message); }
            }
            if (daily) GameComponent_Labor.Instance?.DailyUpdate();
        }
    }
}
