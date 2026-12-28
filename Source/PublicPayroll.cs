using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    public sealed class PublicWorkTime : IExposable
    {
        public Pawn pawn;
        public int mapId, ticks;
        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref mapId, "mapId");
            Scribe_Values.Look(ref ticks, "ticks");
        }
    }

    // Optional colony employer. It transfers actual backed silver, never creates wages or debts.
    public sealed class GameComponent_PublicPayroll : GameComponent
    {
        public bool enabled;
        public int hourlyWage = 1;
        public int treasuryReserve;
        private int lastSample = -1;
        private List<PublicWorkTime> work = new List<PublicWorkTime>();
        public GameComponent_PublicPayroll(Game game) { }
        public static GameComponent_PublicPayroll Instance => Current.Game?.GetComponent<GameComponent_PublicPayroll>();
        public override void ExposeData()
        {
            Scribe_Values.Look(ref enabled, "publicPayrollV31", false);
            Scribe_Values.Look(ref hourlyWage, "publicHourlyWageV31", 1);
            Scribe_Values.Look(ref treasuryReserve, "publicTreasuryReserveV31");
            Scribe_Values.Look(ref lastSample, "publicLastSampleV31", -1);
            Scribe_Collections.Look(ref work, "publicWorkTimeV31", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (work == null) work = new List<PublicWorkTime>();
                work.RemoveAll(x => x == null || x.pawn == null);
                hourlyWage = Mathf.Clamp(hourlyWage, 1, 10);
                treasuryReserve = Math.Max(0, treasuryReserve);
                foreach (var x in work) x.ticks = Mathf.Clamp(x.ticks, 0, GenDate.TicksPerHour - 1);
            }
        }

        public void SetEnabled(bool value)
        {
            if (enabled == value) return;
            enabled = value;
            lastSample = Find.TickManager.TicksGame;
            work.Clear(); // no retroactive wage for time before payroll was enabled
        }

        private static bool PublicTarget(Pawn pawn, LocalTargetInfo target)
        {
            if (!target.IsValid) return true;
            Map map = pawn.Map;
            Thing thing = target.Thing;
            if (thing != null)
            {
                if (AssetOwnership.OwnerOf(thing) != null || BankUtility.IsInVault(thing) || ShopUtility.IsListed(thing)) return false;
                if (thing is Pawn other && EmploymentUtility.EmployerAreaOf(other) != null) return false;
                if (!thing.Spawned || thing.Map != map) return thing.MapHeld == map && AssetOwnership.OwnerOf(thing) == null;
            }
            IntVec3 cell = target.Cell;
            if (!cell.InBounds(map)) return false;
            return PrivateZoneUtility.GetAt(cell, map)?.Owner == null &&
                StorageRoles.RoleOf(cell.GetSlotGroup(map)?.parent) == StorageRole.None;
        }

        internal static bool IsPublicWork(Pawn pawn)
        {
            if (!ShopUtility.EligibleBuyer(pawn) || !pawn.Awake() || pawn.workSettings?.EverWork != true ||
                EmploymentUtility.EmployerAreaOf(pawn) != null) return false;
            Job job = pawn.CurJob;
            // Do not pay for leisure, shopping, deliveries or mod jobs with no known work giver.
            if (job?.workGiverDef == null || job.def == null || job.def.defName.StartsWith("PP_", StringComparison.Ordinal)) return false;
            if (!job.targetA.IsValid && !job.targetB.IsValid && !job.targetC.IsValid) return false;
            Thing carrying = pawn.carryTracker?.CarriedThing;
            if (AssetOwnership.OwnerOf(carrying) != null) return false;
            return PublicTarget(pawn, job.targetA) && PublicTarget(pawn, job.targetB) && PublicTarget(pawn, job.targetC);
        }

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (!enabled || now % 250 != 0 || lastSample == now) return;
            int elapsed = lastSample < 0 ? 0 : Math.Min(250, Math.Max(0, now - lastSample));
            lastSample = now;
            if (elapsed == 0) return;
            var bank = GameComponent_Bank.Instance;
            if (bank == null) return;
            work.RemoveAll(x => x.pawn == null || x.pawn.Dead || x.pawn.Destroyed ||
                x.pawn.Faction != Faction.OfPlayer || !Find.Maps.Any(m => m.uniqueID == x.mapId));
            // Rotate priority each game hour to avoid always paying the first ID when funds run low.
            var eligible = Find.Maps.Where(m => m.IsPlayerHome).SelectMany(m => m.mapPawns.FreeColonistsSpawned)
                .Where(IsPublicWork).OrderBy(p => p.thingIDNumber).ToList();
            int start = eligible.Count == 0 ? 0 : (now / GenDate.TicksPerHour) % eligible.Count;
            for (int i = 0; i < eligible.Count; i++)
            {
                Pawn pawn = eligible[(start + i) % eligible.Count];
                var credit = work.Find(x => x.pawn == pawn && x.mapId == pawn.Map.uniqueID);
                if (credit == null)
                {
                    credit = new PublicWorkTime { pawn = pawn, mapId = pawn.Map.uniqueID };
                    work.Add(credit);
                }
                credit.ticks += elapsed;
                if (credit.ticks < GenDate.TicksPerHour) continue;
                credit.ticks -= GenDate.TicksPerHour;
                int wage = Mathf.Clamp(hourlyWage, 1, 10);
                bool paid = TransactionBudget.Available(null) - treasuryReserve >= wage &&
                    bank.TryTransferColonyToPawn(pawn, wage);
                // No debt creation if the treasury cannot afford an observed hour.
                GameComponent_Market.Instance?.ObserveColonyWage(pawn.Map, wage, paid);
            }
        }
    }
}
