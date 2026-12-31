using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    /// <summary>Роль складу: звичайний, банк (спільне сховище рахунків) або магазин (товар на продаж).</summary>
    public enum StorageRole { None, Bank, Shop, Export }

    /// <summary>Запис про склад у реєстрі: роль і дані магазину (ручні націнки, виторг).</summary>
    public class StorageEntry : IExposable
    {
        public string key;
        public StorageRole role;
        public Dictionary<ThingDef, float> priceMult = new Dictionary<ThingDef, float>();
        // v19 multiplier retained only for save compatibility; private prices are autonomous.
        public int fixedShopPrice;
        public bool autoProcure = true;
        public Dictionary<ThingDef, int> fixedPrices = new Dictionary<ThingDef, int>();
        public Dictionary<ThingDef, float> autoPrices = new Dictionary<ThingDef, float>();
        public Dictionary<ThingDef, int> soldToday = new Dictionary<ThingDef, int>();
        private List<ThingDef> fixedKeys, autoKeys, soldKeys;
        private List<int> fixedValues, soldValues;
        private List<float> autoValues;
        public int revenue;
        public int salesCount;
        public int pricingOwnerId = -1;
        private List<ThingDef> pmKeys;
        private List<float> pmVals;

        public void ExposeData()
        {
            Scribe_Values.Look(ref key, "key");
            Scribe_Values.Look(ref role, "role");
            Scribe_Values.Look(ref fixedShopPrice, "fixedShopPrice", 0);
            Scribe_Values.Look(ref autoProcure, "autoProcure", true);
            Scribe_Collections.Look(ref fixedPrices, "fixedPrices", LookMode.Def, LookMode.Value, ref fixedKeys, ref fixedValues);
            Scribe_Collections.Look(ref autoPrices, "autoPrices", LookMode.Def, LookMode.Value, ref autoKeys, ref autoValues);
            Scribe_Collections.Look(ref soldToday, "soldToday", LookMode.Def, LookMode.Value, ref soldKeys, ref soldValues);
            Scribe_Values.Look(ref revenue, "revenue");
            Scribe_Values.Look(ref salesCount, "salesCount");
            Scribe_Values.Look(ref pricingOwnerId, "pricingOwnerId", -1);
            Scribe_Collections.Look(ref priceMult, "priceMult", LookMode.Def, LookMode.Value, ref pmKeys, ref pmVals);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (fixedPrices == null) fixedPrices = new Dictionary<ThingDef, int>();
                if (autoPrices == null) autoPrices = new Dictionary<ThingDef, float>();
                if (soldToday == null) soldToday = new Dictionary<ThingDef, int>();
                if (priceMult == null) priceMult = new Dictionary<ThingDef, float>();
                foreach (ThingDef d in priceMult.Keys.Where(k => k == null).ToList()) priceMult.Remove(d);
            }
        }
    }

    /// <summary>
    /// Реєстр ролей. Ключ — «B» + ID будівлі або «Z» + ID зони складу, тож роль можна поставити будь-якому складу:
    /// полиці, шафі, зоні складу чи сховищу з інших модів.
    /// </summary>
    public class GameComponent_StorageRoles : GameComponent
    {
        private List<StorageEntry> entries = new List<StorageEntry>();
        private Dictionary<string, StorageEntry> byKey = new Dictionary<string, StorageEntry>();

        public GameComponent_StorageRoles(Game game) { }

        public static GameComponent_StorageRoles Instance => Current.Game?.GetComponent<GameComponent_StorageRoles>();

        public StorageEntry Get(string key, bool create)
        {
            if (key == null) return null;
            if (byKey.TryGetValue(key, out StorageEntry e)) return e;
            if (!create) return null;
            e = new StorageEntry { key = key };
            entries.Add(e);
            byKey[key] = e;
            return e;
        }

        public override void LoadedGame()
        {
            MigrateZoneKeys();
        }

        private void MigrateZoneKeys()
        {
            foreach (StorageEntry old in entries.Where(e => e.key.StartsWith("Z") && !e.key.Contains(":")).ToList())
            {
                var matches = Find.Maps.SelectMany(m => m.haulDestinationManager.AllGroupsListForReading)
                    .Select(g => g.parent).OfType<Zone>().Where(z => "Z" + z.ID == old.key)
                    .OfType<ISlotGroupParent>().ToList();
                foreach (ISlotGroupParent match in matches)
                {
                    StorageEntry e = Get(StorageRoles.KeyOf(match), true);
                    e.role = old.role;
                    e.priceMult = new Dictionary<ThingDef, float>(old.priceMult);
                    if (matches.Count == 1) { e.revenue = old.revenue; e.salesCount = old.salesCount; }
                }
                if (matches.Count > 1)
                    Log.Warning("[PrivateProperty] Ambiguous v18 stockpile role " + old.key +
                        ": preserved role on all matching maps; historical revenue not duplicated.");
                var orders = GameComponent_Orders.Instance;
                if (orders != null && matches.Count == 1)
                    foreach (ProductionOrder o in orders.Orders.Where(o => o.destKey == old.key))
                        o.destKey = StorageRoles.KeyOf(matches[0]);
                entries.Remove(old);
                byKey.Remove(old.key);
            }
        }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame % GenDate.TicksPerHour != 0) return;
            MigrateZoneKeys();

            // Прибрати записи про склади, яких уже немає.
            var live = new HashSet<string>();
            foreach (Map map in Find.Maps)
                foreach (SlotGroup g in map.haulDestinationManager.AllGroupsListForReading)
                {
                    string k = StorageRoles.KeyOf(g.parent);
                    if (k != null) live.Add(k);
                }
            if (entries.RemoveAll(e => e == null || !live.Contains(e.key)) > 0)
                byKey = entries.ToDictionary(e => e.key, e => e);
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref entries, "entries", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (entries == null) entries = new List<StorageEntry>();
                entries.RemoveAll(e => e == null || e.key == null);
                byKey = new Dictionary<string, StorageEntry>();
                foreach (StorageEntry e in entries) byKey[e.key] = e;
            }
        }
    }

    public static class StorageRoles
    {
        public static string KeyOf(ISlotGroupParent p)
        {
            Thing t = p as Thing;
            if (t != null) return "B" + t.thingIDNumber;
            Zone z = p as Zone;
            if (z != null && z.Map != null) return "Z" + z.Map.uniqueID + ":" + z.ID;
            return null;
        }

        public static Map MapOf(ISlotGroupParent p)
        {
            Thing t = p as Thing;
            if (t != null) return t.Map;
            Zone z = p as Zone;
            return z?.Map;
        }

        public static bool IsAlive(ISlotGroupParent p)
        {
            Thing t = p as Thing;
            if (t != null) return t.Spawned;
            Zone z = p as Zone;
            return z != null && z.Map != null && z.Map.zoneManager.AllZones.Contains(z);
        }

        public static StorageEntry EntryOf(ISlotGroupParent p, bool create)
        {
            if (p == null) return null;
            var registry = GameComponent_StorageRoles.Instance;
            if (registry == null) return null;
            StorageEntry entry = registry.Get(KeyOf(p), false);
            if (entry == null && p is Zone z && !create) entry = registry.Get("Z" + z.ID, false);
            return entry ?? (create ? registry.Get(KeyOf(p), true) : null);
        }

        public static StorageRole RoleOf(ISlotGroupParent p)
        {
            StorageEntry e = EntryOf(p, false);
            return e == null ? StorageRole.None : e.role;
        }

        public static List<ISlotGroupParent> StoresWithRole(Map map, StorageRole role)
        {
            var result = new List<ISlotGroupParent>();
            if (map == null || GameComponent_StorageRoles.Instance == null) return result;
            foreach (SlotGroup g in map.haulDestinationManager.AllGroupsListForReading)
                if (g.parent != null && RoleOf(g.parent) == role) result.Add(g.parent);
            return result;
        }

        public static List<ShopStore> ShopStores(Map map)
        {
            return StoresWithRole(map, StorageRole.Shop).Select(p => new ShopStore(p)).ToList();
        }

        public static ShopStore ShopAt(IntVec3 cell, Map map)
        {
            ISlotGroupParent p = cell.GetSlotGroup(map)?.parent;
            return p != null && RoleOf(p) == StorageRole.Shop ? new ShopStore(p) : null;
        }

        /// <summary>Знайти склад за ключем ролі (див. KeyOf) на будь-якій карті.</summary>
        public static ISlotGroupParent FindByKey(string key)
        {
            if (key == null) return null;
            foreach (Map map in Find.Maps)
                foreach (SlotGroup g in map.haulDestinationManager.AllGroupsListForReading)
                    if (g.parent != null && KeyOf(g.parent) == key) return g.parent;
            return null;
        }

        public static string RoleLabel(StorageRole role)
        {
            return ("PP_Role" + role).Translate().ToString();
        }

        /// <summary>Змінити роль складу. Банк не можна зняти, якщо в інших банківських складах не вистачить запасу на рахунки.</summary>
        public static bool TrySetRole(ISlotGroupParent p, StorageRole role)
        {
            StorageRole cur = RoleOf(p);
            if (cur == role) return true;

            if (cur == StorageRole.Bank && !BankUtility.CanRemoveVault(p))
            {
                Messages.Message("PP_RoleBankGuard".Translate(), MessageTypeDefOf.RejectInput, false);
                return false;
            }

            Map map = MapOf(p);
            SlotGroup group = p?.GetSlotGroup();
            if (map == null || group == null || group.CellsList.Count == 0) return false;
            if (role == StorageRole.Bank)
            {
                // A bank conversion may not silently confiscate someone else's stock.
                if (group.CellsList.SelectMany(c => map.thingGrid.ThingsListAt(c))
                    .Any(t => t.def.category == ThingCategory.Item && AssetOwnership.OwnerOf(t) != null))
                {
                    Messages.Message("PP_AssetBankReject".Translate(), MessageTypeDefOf.RejectInput, false);
                    return false;
                }
            }
            if (role == StorageRole.Shop || role == StorageRole.Export)
            {
                PropertyArea a = PrivateZoneUtility.GetAt(group.CellsList[0], map);
                bool validShop = role == StorageRole.Shop && ShopStore.CanOperate(p);
                bool validExport = role == StorageRole.Export && a != null &&
                    AssetOwnership.ValidOwner(a.Owner) && a.type == PrivateZoneType.Workshop &&
                    group.CellsList.All(c => PrivateZoneUtility.GetAt(c, map) == a);
                if (!validShop && !validExport)
                {
                    Messages.Message("PP_AssetStoreBoundary".Translate(), MessageTypeDefOf.RejectInput, false);
                    return false;
                }
            }
            StorageEntry e = EntryOf(p, true);
            if (e == null) return false;
            e.role = role;

            // Пріоритет: банк нічого не збирає сам, магазин теж не тягне чуже з підлоги.
            StorageSettings s = p.GetStoreSettings();
            if (s != null)
            {
                if (role == StorageRole.Bank) s.Priority = StoragePriority.Unstored;
                else if (role == StorageRole.Shop) { /* preserve vanilla filter and priority */ }
                else if (role == StorageRole.Export)
                {
                    s.Priority = StoragePriority.Normal;
                    // Retain the already chosen vanilla filter. Turning a stocked store
                    // into an export offer must not silently make every item unsellable.
                }
                else if (cur == StorageRole.Bank || cur == StorageRole.Export) s.Priority = StoragePriority.Normal;
            }
            return true;
        }

        public static void OpenSettings(ISlotGroupParent p)
        {
            if (!IsAlive(p)) return;
            var opts = new List<FloatMenuOption>();
            StorageRole role = RoleOf(p);
            foreach (StorageRole r in Enum.GetValues(typeof(StorageRole)))
            {
                StorageRole pick = r;
                opts.Add(new FloatMenuOption(RoleLabel(pick) + (pick == role ? " ✓" : ""), () =>
                {
                    if (IsAlive(p)) TrySetRole(p, pick);
                }));
            }
            if (role == StorageRole.Shop)
                opts.Add(new FloatMenuOption("PP_ShopOpen".Translate(), () =>
                {
                    if (IsAlive(p) && RoleOf(p) == StorageRole.Shop) Find.WindowStack.Add(new Window_Shop(new ShopStore(p)));
                }));
            if (role == StorageRole.Bank)
                opts.Add(new FloatMenuOption("PP_BankOpen".Translate(), () =>
                {
                    if (IsAlive(p) && RoleOf(p) == StorageRole.Bank) Find.WindowStack.Add(new Window_Bank(p));
                }));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        // Role editing is in Architect > Property. Bank/shop actions are navigation shortcuts.
        public static IEnumerable<Gizmo> GizmosFor(ISlotGroupParent p)
        {
            StorageRole role = RoleOf(p);
            if (role == StorageRole.Bank)
                yield return new Command_Action
                {
                    defaultLabel = "PP_BankOpen".Translate(),
                    defaultDesc = "PP_BankOpenDesc".Translate(),
                    icon = PPTextures.Owner,
                    action = () =>
                    {
                        if (!Find.WindowStack.IsOpen<Window_Bank>()) Find.WindowStack.Add(new Window_Bank(p));
                    }
                };

            if (role == StorageRole.Shop)
                yield return new Command_Action
                {
                    defaultLabel = "PP_ShopOpen".Translate(),
                    defaultDesc = "PP_ShopOpenDesc".Translate(),
                    icon = PPTextures.Type,
                    action = () =>
                    {
                        if (!Find.WindowStack.IsOpen<Window_Shop>()) Find.WindowStack.Add(new Window_Shop(new ShopStore(p)));
                    }
                };
        }
    }

    // Гизмо «Роль» додається до будь-якого складу патчем на GetGizmos (будівлі й зони складу).
    // Методи шукаються за назвою; якщо не знайдено, патч вимикається з попередженням.

    [HarmonyPatch]
    public static class Patch_StorageBuilding_Gizmos
    {
        private static MethodBase FindTarget()
        {
            try { return AccessTools.Method(typeof(Building_Storage), "GetGizmos"); }
            catch (Exception) { return null; }
        }

        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] Building_Storage.GetGizmos not found: storage roles are unavailable for buildings.");
            return false;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() { return FindTarget(); }

        public static void Postfix(object __instance, ref IEnumerable<Gizmo> __result)
        {
            ISlotGroupParent p = __instance as ISlotGroupParent;
            if (p == null || !(__instance is Building_Storage)) return;
            __result = (__result ?? Enumerable.Empty<Gizmo>()).Concat(StorageRoles.GizmosFor(p));
        }
    }

    [HarmonyPatch]
    public static class Patch_StorageZone_Gizmos
    {
        private static MethodBase FindTarget()
        {
            try { return AccessTools.Method(typeof(Zone_Stockpile), "GetGizmos"); }
            catch (Exception) { return null; }
        }

        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] Zone_Stockpile.GetGizmos not found: storage roles are unavailable for stockpile zones.");
            return false;
        }

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() { return FindTarget(); }

        public static void Postfix(object __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!(__instance is Zone_Stockpile)) return;
            ISlotGroupParent p = __instance as ISlotGroupParent;
            if (p == null) return;
            __result = (__result ?? Enumerable.Empty<Gizmo>()).Concat(StorageRoles.GizmosFor(p));
        }
    }
}
