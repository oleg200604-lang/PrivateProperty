using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    [StaticConstructorOnStartup]
    public static class PPInit
    {
        static PPInit()
        {
            new Harmony("you.privateproperty").PatchAll(typeof(PPInit).Assembly);
            Log.Message("[PrivateProperty] Harmony patches applied.");
        }
    }

    /// <summary>Чужі речі в приватній власності вважаються забороненими (ванільний механізм "forbidden").</summary>
    [HarmonyPatch(typeof(ForbidUtility), nameof(ForbidUtility.IsForbidden), new Type[] { typeof(Thing), typeof(Pawn) })]
    public static class Patch_IsForbidden_Thing
    {
        public static void Postfix(Thing t, Pawn pawn, ref bool __result)
        {
            if (__result || t == null || pawn == null || t is Pawn || !t.Spawned) return;
            if (RetailCheck.Matches(pawn, t)) return; // scoped, paid-offer evaluation only
            PropertyArea zone = PrivateZoneUtility.GetAt(t.Position, t.Map);
            if (ContractFoodSearch.Blocks(t, pawn) || !RawSupply.AllowsNaturalWork(t, pawn) || !ProductionIngredients.Allows(t, pawn) || (zone != null && !PrivateZoneUtility.CanAccess(zone, pawn)) || !AssetOwnership.CanUse(t, pawn) ||
                ShopUtility.BlockOrdinaryUse(t, pawn))
                __result = true;
        }
    }

    /// <summary>Клітинки чужої приватної зони не входять у дозволену територію.</summary>
    [HarmonyPatch(typeof(ForbidUtility), nameof(ForbidUtility.InAllowedArea))]
    public static class Patch_InAllowedArea
    {
        public static void Postfix(IntVec3 c, Pawn forPawn, ref bool __result)
        {
            if (!__result || forPawn == null) return;
            if (!PrivateZoneUtility.CanEnterCell(c, forPawn)) __result = false;
        }
    }

    /// <summary>
    /// У чужу приватну власність (зокрема в відкритий магазин) не можна нести речі на зберігання:
    /// інакше колоністи роздаватимуть склад колонії власнику прилавка.
    /// Ванільний метод шукається за назвою; якщо його немає, патч вимикається з попередженням.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_IsGoodStoreCell
    {
        private static MethodBase FindTarget()
        {
            try
            {
                foreach (MethodInfo m in typeof(StoreUtility).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    ParameterInfo[] ps = m.GetParameters();
                    if (m.Name == "IsGoodStoreCell" && m.ReturnType == typeof(bool) && ps.Length >= 4 &&
                        ps[0].ParameterType == typeof(IntVec3) && ps[1].ParameterType == typeof(Map)) return m;
                }
                return null;
            }
            catch (Exception) { return null; }
        }

        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] StoreUtility.IsGoodStoreCell not found: hauling into private property is not restricted.");
            return false;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() { return FindTarget(); }

        public static void Postfix(object[] __args, ref bool __result)
        {
            if (!__result || __args == null || __args.Length < 4) return;
            if (!(__args[0] is IntVec3 c) || !(__args[1] is Map map)) return;
            Pawn carrier = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OfType<Pawn>(__args));
            Thing item = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OfType<Thing>(__args), t => !(t is Pawn));
            if (StorageRoles.RoleOf(c.GetSlotGroup(map)?.parent) == StorageRole.Bank || !RawSupply.AllowsExportRouting(item, c, map) || !ProductionRecovery.AllowsExportRouting(item, c, map)) { __result = false; return; }
            ShopStore retail = StorageRoles.ShopAt(c, map);
            if (retail != null && retail.IsOpen && item != null && AssetOwnership.OwnerOf(item) != retail.Owner)
            { __result = false; return; }
            PropertyArea a = PrivateZoneUtility.GetAt(c, map);
            if (a != null && a.Owner != null && (!PrivateZoneUtility.CanAccess(a, carrier) ||
                (item != null && AssetOwnership.OwnerOf(item) != a.Owner))) __result = false;
        }
    }

    /// <summary>Двері всередині чужої приватної зони не відчиняються для чужих.</summary>
    [HarmonyPatch(typeof(Building_Door), nameof(Building_Door.PawnCanOpen))]
    public static class Patch_DoorPawnCanOpen
    {
        public static void Postfix(Building_Door __instance, Pawn p, ref bool __result)
        {
            if (!__result || p == null || !__instance.Spawned) return;
            if (!PrivateZoneUtility.CanEnter(PrivateZoneUtility.GetAt(__instance.Position, __instance.Map), p)) __result = false;
        }
    }
}
