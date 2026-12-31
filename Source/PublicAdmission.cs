using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // One record per actual visit of a pawn. No separate wallet or rental job.
    public sealed class AdmissionVisit : IExposable
    {
        public Pawn pawn;
        public bool approved;
        public int paid, entered;
        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref approved, "approved");
            Scribe_Values.Look(ref paid, "paid");
            Scribe_Values.Look(ref entered, "entered");
        }
    }

    internal static class PublicAdmission
    {
        internal static bool Venue(PropertyArea a) => a?.map != null && a.type == PrivateZoneType.Public;
        internal static bool Guest(PropertyArea a, Pawn p) => p != null && p.Faction == Faction.OfPlayer &&
            p.RaceProps.Humanlike && !p.IsPrisoner && !p.IsSlaveOfColony && p != a.Owner &&
            !a.IsEmployee(p) && !a.IsResident(p);
        private static bool Exempt(PropertyArea a, Pawn p) => !Guest(a, p) || p.Downed || p.Drafted ||
            (p.InMentalState) || EmergencyUtility.IsActive(a.map);
        private static bool Inside(PropertyArea a, Pawn p) => p?.Spawned == true && p.Map == a.map &&
            PrivateZoneUtility.GetAt(p.Position, p.Map) == a;

        internal static int Fee(PropertyArea a)
        {
            if (!Venue(a) || !a.chargeAdmission || !Patch_PublicAdmissionPosition.Available) return 0;
            if (!AssetOwnership.ValidOwner(a.Owner)) return Math.Max(0, Math.Min(1000, a.colonyAdmissionFee));
            int now = Find.TickManager.TicksGame;
            if (a.admissionPriceTick >= 0 && now - a.admissionPriceTick < GenDate.TicksPerHour) return a.cachedAdmissionPrice;
            double value = AssetOwnership.InArea(a).Where(t => AssetOwnership.OwnerOf(t) == a.Owner &&
                (t.def.category != ThingCategory.Item || !ShopUtility.IsListed(t))).Sum(t => (double)Math.Max(0, t.MarketValue) * Math.Max(1, t.stackCount));
            a.cachedAdmissionPrice = AdmissionRules.PrivatePrice(value, a.cells.Count,
                EconomicBehavior.Factor(a.Owner, EconomicFactor.SellPrice));
            a.admissionPriceTick = now;
            return a.cachedAdmissionPrice;
        }

        private static bool Affordable(PropertyArea a, Pawn p, int fee)
        {
            if (fee <= 0) return true;
            int now = Find.TickManager.TicksGame;
            if (a.admissionQuotes.TryGetValue(p.thingIDNumber, out var quote) &&
                quote.tick == now && quote.fee == fee) return quote.allowed;
            bool allowed = GameComponent_Bank.Instance?.CanPaySale(p, a.Owner, fee) == true;
            a.admissionQuotes[p.thingIDNumber] = (now, fee, allowed);
            return allowed;
        }

        internal static bool CanAccess(PropertyArea a, Pawn p)
        {
            if (!Venue(a) || p == null || Exempt(a, p) || a.HasValidPass(p)) return true;
            int fee = Fee(a);
            if (fee == 0) return true;
            bool inside = Inside(a, p);
            var visit = inside ? a.admissionVisits.Find(v => v.pawn == p) : null;
            // Do not debit during pathfinding, bed search, previews or right-click menus.
            return AdmissionRules.MayUse(inside, visit != null, visit?.approved == true,
                !inside && Affordable(a, p, fee));
        }

        internal static bool MayEnterPhysical(PropertyArea a, Pawn p)
        {
            if (!Venue(a) || p == null || Exempt(a, p) || a.HasValidPass(p)) return true;
            int fee = Fee(a);
            return fee == 0 || (GameComponent_Bank.Instance?.CanPaySale(p, a.Owner, fee) == true &&
                BankUtility.Backed(ThingDefOf.Silver));
        }

        // Actual crossing only. Called after the engine has updated Position.
        internal static void Enter(PropertyArea a, Pawn p)
        {
            if (!Venue(a) || !Guest(a, p)) return;
            a.admissionVisits.RemoveAll(v => v.pawn == p);
            int fee = Fee(a);
            bool waived = fee == 0 || Exempt(a, p) || a.HasValidPass(p);
            bool paid = !waived && GameComponent_Bank.Instance?.TryPaySale(p, a.Owner, fee) == true;
            a.admissionVisits.Add(new AdmissionVisit { pawn = p, approved = waived || paid,
                paid = paid ? fee : 0, entered = Find.TickManager.TicksGame });
            a.admissionQuotes.Remove(p.thingIDNumber);
            if (paid) GameComponent_Market.Instance?.ObserveAdmissionCash(a, fee);
        }

        internal static void Exit(PropertyArea a, Pawn p)
        {
            if (!Venue(a)) return;
            var visit = a.admissionVisits.Find(v => v.pawn == p);
            a.admissionVisits.RemoveAll(v => v.pawn == p);
            a.admissionQuotes.Remove(p.thingIDNumber);
            // An ordinary bed in a paid venue is temporary accommodation, not
            // permanent free access. Do not unclaim medical/prisoner beds.
            if (Guest(a, p) && (visit?.paid > 0 || Fee(a) > 0))
            {
                var bed = p.ownership?.OwnedBed;
                if (bed != null && !bed.Medical && !bed.ForPrisoners && bed.Spawned &&
                    PrivateZoneUtility.GetAt(bed.Position, bed.Map) == a)
                    p.ownership.UnclaimBed();
            }
        }

        internal static void Prune(PropertyArea a)
        {
            a.admissionVisits.RemoveAll(v => v?.pawn == null || v.pawn.Dead || !Inside(a, v.pawn));
            // Quote cache is short-lived and must not grow with old pawn IDs.
            if (a.admissionQuotes.Count > 64) a.admissionQuotes.Clear();
        }

        // The visitor can consume resources and use equipment. Vanilla hauling
        // must not evacuate the owner's private stock into unrelated storage.
        internal static bool AllowsHauling(Thing item, IntVec3 dest, Map map, Pawn carrier)
        {
            if (item == null || !item.Spawned || item.Map != map || item.def.category != ThingCategory.Item ||
                carrier == null) return true;
            PropertyArea source = PrivateZoneUtility.GetAt(item.Position, map);
            if (!Venue(source) || source.Owner == null || AssetOwnership.OwnerOf(item) != source.Owner ||
                !Guest(source, carrier)) return true;
            return PrivateZoneUtility.GetAt(dest, map) == source;
        }

        internal static string Describe(PropertyArea a)
        {
            var beds = AssetOwnership.InArea(a).OfType<Building_Bed>()
                .Where(b => !b.Medical && !b.ForPrisoners).ToList();
            return "PP_AdmissionDiagnostics".Translate(a.label, Fee(a),
                a.admissionVisits.Count(v => v.approved), a.admissionVisits.Count(v => !v.approved),
                beds.Count, beds.Count(b => b.OwnersForReading.Count == 0)).ToString();
        }
    }

    // Position changes are observable even when a pawn crosses an open entrance
    // in a single tick. Never charge for route search, door checks or spawn.
    [HarmonyPatch]
    internal static class Patch_PublicAdmissionPosition
    {
        private static readonly MethodInfo Target = AccessTools.PropertySetter(typeof(Thing), "Position");
        public static bool Prepare()
        {
            if (Target != null) return true;
            Log.Warning("[PrivateProperty] Public admission position hook unavailable; paid venues disabled.");
            return false;
        }
        internal static bool Available => Target != null;
        public static MethodBase TargetMethod() => Target;
        public static void Prefix(Thing __instance, IntVec3 __0, out PropertyArea __state)
        {
            __state = null;
            if (!(__instance is Pawn pawn) || !pawn.Spawned || pawn.Map == null ||
                pawn.Faction != Faction.OfPlayer || !pawn.RaceProps.Humanlike || pawn.Position == __0) return;
            var from = PrivateZoneUtility.GetAt(pawn.Position, pawn.Map);
            var to = PrivateZoneUtility.GetAt(__0, pawn.Map);
            if (from != to && (PublicAdmission.Venue(from) || PublicAdmission.Venue(to)))
                __state = from ?? EntrySentinel;
        }
        private static readonly PropertyArea EntrySentinel = new PropertyArea();
        public static void Postfix(Thing __instance, PropertyArea __state)
        {
            if (__state == null || !(__instance is Pawn pawn) || !pawn.Spawned || pawn.Map == null) return;
            var to = PrivateZoneUtility.GetAt(pawn.Position, pawn.Map);
            var from = __state == EntrySentinel ? null : __state;
            if (from == to) return;
            PublicAdmission.Exit(from, pawn);
            PublicAdmission.Enter(to, pawn);
        }
    }

    // Before attempting the next actual walking step, decline an unaffordable
    // entrance. Position postfix revalidates the payment at physical entry.
    [HarmonyPatch]
    internal static class Patch_PublicAdmissionStep
    {
        private static readonly MethodInfo Target = AccessTools.Method(typeof(Pawn_PathFollower), "TryEnterNextPathCell", Type.EmptyTypes);
        private static readonly FieldInfo PawnField = AccessTools.Field(typeof(Pawn_PathFollower), "pawn");
        private static readonly FieldInfo CellField = AccessTools.Field(typeof(Pawn_PathFollower), "nextCell");
        public static bool Prepare() => Target != null && Target.ReturnType == typeof(void) &&
            PawnField != null && CellField?.FieldType == typeof(IntVec3);
        public static MethodBase TargetMethod() => Target;
        public static bool Prefix(Pawn_PathFollower __instance)
        {
            var p = PawnField.GetValue(__instance) as Pawn;
            if (p?.Map == null || !(CellField.GetValue(__instance) is IntVec3 next) || !next.InBounds(p.Map)) return true;
            var to = PrivateZoneUtility.GetAt(next, p.Map);
            if (!PublicAdmission.Venue(to) || to == PrivateZoneUtility.GetAt(p.Position, p.Map) ||
                PublicAdmission.MayEnterPhysical(to, p)) return true;
            __instance.StopDead();
            if (p.CurJob != null) p.jobs.EndCurrentJob(JobCondition.Incompletable, false);
            return false;
        }
    }
}
