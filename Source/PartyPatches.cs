using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // Ванільні методи вечірок шукаються за назвою (без залежності на етапі компіляції):
    // якщо в цій версії гри вони називаються інакше, патч просто не застосовується й пише попередження в лог.

    /// <summary>Зона вечірки = уся власність, у якій стоїть точка збору (а не лише одна кімната).</summary>
    [HarmonyPatch]
    public static class Patch_InGatheringArea
    {
        private static MethodBase FindTarget()
        {
            try
            {
                Type t = AccessTools.TypeByName("RimWorld.GatheringsUtility");
                return t == null ? null : AccessTools.Method(t, "InGatheringArea");
            }
            catch (Exception) { return null; }
        }

        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] GatheringsUtility.InGatheringArea not found: house-wide parties are disabled.");
            return false;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() { return FindTarget(); }

        public static void Postfix(object[] __args, ref bool __result)
        {
            if (__result || __args == null || __args.Length < 3) return;
            if (!(__args[0] is IntVec3 cell) || !(__args[1] is IntVec3 spot) || !(__args[2] is Map map)) return;
            PropertyArea a = PrivateZoneUtility.GetAt(spot, map);
            if (a != null && PrivateZoneUtility.GetAt(cell, map) == a) __result = true;
        }
    }

    /// <summary>Вечірка зі точкою збору в чийомусь будинку: власник господар, усі колоністи отримують пропуск на 6 годин.</summary>
    [HarmonyPatch]
    public static class Patch_PartyHostPasses
    {
        private const string PartyType = "RimWorld.LordJob_Joinable_Party";
        private const int PartyPassTicks = GenDate.TicksPerHour * 6;

        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (AccessTools.TypeByName(PartyType) != null) return true;
            Log.Warning("[PrivateProperty] " + PartyType + " not found: party guest passes are disabled.");
            return false;
        }

        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods()
        {
            Type t = AccessTools.TypeByName(PartyType);
            foreach (ConstructorInfo c in AccessTools.GetDeclaredConstructors(t))
                if (!c.IsStatic && c.GetParameters().Length > 0) yield return c;
        }

        public static void Postfix(object[] __args)
        {
            if (__args == null) return;
            IntVec3? spot = null;
            Pawn organizer = null;
            foreach (object a in __args)
            {
                if (a is IntVec3 v) spot = v;
                else if (a is Pawn p) organizer = p;
            }
            if (spot == null) return;

            Map map = organizer?.MapHeld ?? Find.CurrentMap;
            PropertyArea area = PrivateZoneUtility.GetAt(spot.Value, map);
            if (area == null || area.Owner == null) return;
            // Paid venues do not issue blanket free party passes to paying guests.
            // Explicit invitations from a player/owner remain valid.
            if (PublicAdmission.Venue(area) && PublicAdmission.Fee(area) > 0) return;

            foreach (Pawn c in map.mapPawns.FreeColonists)
                if (c != area.Owner && !area.IsResident(c)) area.Invite(c, PartyPassTicks);

            Messages.Message("PP_PartyAtHouse".Translate(area.Owner.LabelShort, area.label),
                new LookTargets(area.Owner), MessageTypeDefOf.NeutralEvent, false);
        }
    }
}
