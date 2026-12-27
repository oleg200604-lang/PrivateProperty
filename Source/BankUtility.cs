using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    /// <summary>Фізична сторона банку: склади з роллю «Банк», внесок, зняття, звірка з реєстром.</summary>
    public static class BankUtility
    {
        // ---------- Пошук ----------
        public static List<ISlotGroupParent> VaultsOn(Map map)
        {
            return StorageRoles.StoresWithRole(map, StorageRole.Bank);
        }

        public static List<ISlotGroupParent> AllVaults()
        {
            var list = new List<ISlotGroupParent>();
            foreach (Map map in Find.Maps) list.AddRange(VaultsOn(map));
            return list;
        }

        public static bool IsInVault(Thing t)
        {
            return t != null && t.def.category == ThingCategory.Item && t.Spawned
                   && StorageRoles.RoleOf(t.Position.GetSlotGroup(t.Map)?.parent) == StorageRole.Bank;
        }

        private static int CountIn(ISlotGroupParent v, ThingDef def)
        {
            long n = 0;
            Map map = StorageRoles.MapOf(v);
            SlotGroup g = v.GetSlotGroup();
            if (map == null || g == null) return 0;
            foreach (IntVec3 c in g.CellsList)
            {
                List<Thing> things = map.thingGrid.ThingsListAt(c);
                for (int i = 0; i < things.Count; i++)
                    if (things[i].def == def && AssetOwnership.OwnerOf(things[i]) == null) n += things[i].stackCount;
            }
            return (int)Math.Min(int.MaxValue, n);
        }

        /// <summary>Скільки def лежить у банківських складах (на карті або в усіх).</summary>
        public static int PhysicalCount(ThingDef def, Map map = null)
        {
            long n = 0;
            foreach (ISlotGroupParent v in (map != null ? VaultsOn(map) : AllVaults()).Distinct()) n += CountIn(v, def);
            return (int)Math.Min(int.MaxValue, n);
        }

        internal static bool Backed(ThingDef def)
        {
            var bank = GameComponent_Bank.Instance;
            return bank != null && AllVaults().Count > 0 && PhysicalCount(def) >= bank.TotalClaims(def);
        }

        /// <summary>Чи можна зняти роль «Банк» зі складу: решта банківських складів має покрити всі рахунки.</summary>
        public static bool CanRemoveVault(ISlotGroupParent p)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            if (bank == null) return true;
            foreach (ThingDef def in bank.DefsWithClaims())
            {
                int others = PhysicalCount(def) - CountIn(p, def);
                if (others < bank.TotalClaims(def)) return false;
            }
            return true;
        }

        /// <summary>Склад колонії: те, що лежить поза банком, не заборонене й не в чиїйсь приватній власності.</summary>
        public static List<Thing> ColonyStacks(Map map, ThingDef def)
        {
            var result = new List<Thing>();
            foreach (Thing t in map.listerThings.ThingsOfDef(def))
            {
                if (!t.Spawned || t.IsForbidden(Faction.OfPlayer) || IsInVault(t) || ShopUtility.IsListed(t)) continue;
                if (AssetOwnership.OwnerOf(t) != null) continue; // це чиєсь особисте
                result.Add(t);
            }
            return result;
        }

        public static int ColonyStock(Map map, ThingDef def)
        {
            return ColonyStacks(map, def).Sum(t => t.stackCount);
        }

        // ---------- Рух предметів ----------

        /// <summary>Покласти відокремлений (незаспавнений) предмет у банківські склади карти. Повертає, скільки НЕ влізло.</summary>
        private static int PlaceInVault(Map map, Thing thing)
        {
            if (thing == null || thing.Destroyed) return 0;
            // A full SplitOff can preserve the original object. Explicitly detach before placing.
            if (thing.Spawned) thing.DeSpawn();
            if (thing.holdingOwner != null) return thing.stackCount;
            AssetOwnership.SetOwner(thing, null); // pooled claims, not a physical private stack
            ThingDef def = thing.def;
            foreach (ISlotGroupParent vault in VaultsOn(map))
            {
                SlotGroup g = vault.GetSlotGroup();
                if (g == null) continue;
                foreach (IntVec3 cell in g.CellsList)
                {
                    if (!cell.InBounds(map) || StorageRoles.RoleOf(cell.GetSlotGroup(map)?.parent) != StorageRole.Bank) continue;
                    int maxItems = cell.GetMaxItemsAllowedInCell(map);
                    var items = map.thingGrid.ThingsListAt(cell).Where(t => t.def.category == ThingCategory.Item).ToList();
                    foreach (Thing o in items)
                    {
                        if (o.def != def || AssetOwnership.OwnerOf(o) != null || o.stackCount >= def.stackLimit ||
                            !o.CanStackWith(thing)) continue;
                        o.TryAbsorbStack(thing, true);
                        o.SetForbidden(true, false);
                        if (thing.Destroyed) return 0;
                    }
                    // Use non-destructive vanilla placement rather than GenSpawn (which may wipe existing things).
                    if (items.Count >= maxItems || thing.stackCount > def.stackLimit) continue;
                    if (GenPlace.TryPlaceThing(thing, cell, map, ThingPlaceMode.Direct))
                    {
                        foreach (Thing placed in map.thingGrid.ThingsListAt(cell))
                            if (placed.def == def && AssetOwnership.OwnerOf(placed) == null)
                                placed.SetForbidden(true, false);
                        if (thing.Destroyed || IsInVault(thing)) return 0;
                    }
                    if (thing.Destroyed || IsInVault(thing)) return 0;
                }
            }
            return thing.Destroyed || IsInVault(thing) ? 0 : thing.stackCount;
        }

        /// <summary>Забрати до n предметів з банківських складів карти; повертає відокремлені (незаспавнені) частини.</summary>
        private static List<Thing> TakeFromVaults(Map map, ThingDef def, int n, List<Thing> result = null)
        {
            result = result ?? new List<Thing>();
            int need = n;
            foreach (ISlotGroupParent vault in VaultsOn(map))
            {
                SlotGroup g = vault.GetSlotGroup();
                if (g == null) continue;
                foreach (IntVec3 cell in g.CellsList)
                    foreach (Thing t in new List<Thing>(map.thingGrid.ThingsListAt(cell)))
                    {
                        if (t.def != def || !t.Spawned || AssetOwnership.OwnerOf(t) != null) continue;
                        int take = Math.Min(need, t.stackCount);
                        Thing part = t.SplitOff(take);
                        result.Add(part);
                        if (part.Spawned) part.DeSpawn();
                        need -= take;
                        if (need <= 0) return result;
                    }
            }
            return result;
        }

        /// <summary>Викласти предмет у світ поруч із банком (не на клітинки банку) і зняти заборону.</summary>
        private static void DropNearVault(Map map, Thing t)
        {
            if (t == null || t.Destroyed) return;
            if (t.Spawned) t.DeSpawn();
            t.SetForbidden(false, false);
            IntVec3 near = IntVec3.Invalid;
            foreach (ISlotGroupParent v in VaultsOn(map))
            {
                SlotGroup g = v.GetSlotGroup();
                if (g != null && g.CellsList.Count > 0) { near = g.CellsList[0]; break; }
            }
            if (!near.IsValid) near = t.Spawned ? t.Position : map.Center;
            if (!GenPlace.TryPlaceThing(t, near, map, ThingPlaceMode.Near, null,
                c => StorageRoles.RoleOf(c.GetSlotGroup(map)?.parent) != StorageRole.Bank &&
                    StorageRoles.RoleOf(c.GetSlotGroup(map)?.parent) != StorageRole.Shop) &&
                !GenPlace.TryPlaceThing(t, map.Center, map, ThingPlaceMode.Near, null,
                    c => StorageRoles.RoleOf(c.GetSlotGroup(map)?.parent) != StorageRole.Bank &&
                    StorageRoles.RoleOf(c.GetSlotGroup(map)?.parent) != StorageRole.Shop))
            {
                Log.Error("[PrivateProperty] No safe bank drop location; using emergency placement.");
                GenSpawn.Spawn(t, near, map, WipeMode.VanishOrMoveAside);
            }
        }

        private static void Reject(TaggedString text)
        {
            Messages.Message(text, MessageTypeDefOf.RejectInput, false);
        }

        // ---------- Операції ----------

        /// <summary>Зарахувати на рахунок пішака ресурс зі складу колонії (предмети переїжджають у банк).</summary>
        public static bool FundFromColony(Pawn pawn, ThingDef def, int n, Map map)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            if (bank == null || !AssetOwnership.ValidOwner(pawn) || map == null || n <= 0) return false;
            if (def == null || bank.Balance(pawn, def) > int.MaxValue - n) return false;
            int placed = DepositColonyStock(map, def, n);
            bank.Credit(pawn, def, placed);
            return placed > 0;
        }

        /// <summary>Move unowned stock to physical vaults; credit only successfully deposited units.</summary>
        private static int DepositColonyStock(Map map, ThingDef def, int n)
        {
            if (map == null || def == null || n <= 0) return 0;
            if (VaultsOn(map).Count == 0) { Reject("PP_NoVault".Translate()); return 0; }
            List<Thing> stacks = ColonyStacks(map, def);
            int have = stacks.Sum(t => t.stackCount);
            if (have < n) { Reject("PP_BankNotEnough".Translate(def.label, have)); return 0; }
            int remaining = n, placed = 0;
            foreach (Thing t in stacks)
            {
                if (remaining <= 0) break;
                if (!t.Spawned || t.Destroyed || IsInVault(t) || AssetOwnership.OwnerOf(t) != null) continue;
                var origin = t.Position;
                int take = Math.Min(remaining, t.stackCount);
                Thing part = t.SplitOff(take);
                if (part.Spawned) part.DeSpawn();
                int leftover = PlaceInVault(map, part);
                placed += take - leftover;
                if (leftover > 0)
                {
                    part.SetForbidden(false, false);
                    if (!GenPlace.TryPlaceThing(part, origin, map, ThingPlaceMode.Direct))
                        DropNearVault(map, part);
                }
                remaining -= take;
            }
            if (placed < n) Reject("PP_BankVaultFull".Translate(placed));
            return placed;
        }

        public static bool DepositColonySilver(Map map, int n)
        {
            var bank = GameComponent_Bank.Instance;
            if (bank == null || n <= 0 || bank.ColonySilver > int.MaxValue - n) return false;
            int placed = DepositColonyStock(map, ThingDefOf.Silver, n);
            return placed > 0 && bank.CreditColony(placed);
        }

        // A withdrawal stages exact pieces before changing the ledger. Ground delivery uses
        // empty non-bank/non-shop cells only; no destructive emergency spawn.
        private static bool WithdrawExact(Map map, ThingDef def, int n, Pawn receiver, Func<bool> debit)
        {
            if (!Backed(def) || PhysicalCount(def, map) < n) return false;
            var parts = new List<Thing>();
            bool committed = false;
            try
            {
                TakeFromVaults(map, def, n, parts);
                if (parts.Sum(t => (long)t.stackCount) != n) return false;
                foreach (Thing part in parts)
                {
                    if (receiver != null)
                    {
                        AssetOwnership.SetOwner(part, receiver);
                        part.SetForbidden(false, false);
                        if (AssetOwnership.OwnerOf(part) != receiver ||
                            !receiver.inventory.innerContainer.TryAdd(part, false) ||
                            !receiver.inventory.innerContainer.Contains(part)) return false;
                    }
                    else
                    {
                        part.SetForbidden(false, false);
                        IntVec3 near = VaultsOn(map).SelectMany(v => v.GetSlotGroup()?.CellsList ?? new List<IntVec3>()).FirstOrDefault();
                        var cell = GenRadial.RadialCellsAround(near, 16f, true).Where(c =>
                            c.InBounds(map) && c.Standable(map) && c.GetMaxItemsAllowedInCell(map) > 0 &&
                            PrivateZoneUtility.GetAt(c, map)?.Owner == null &&
                            StorageRoles.RoleOf(c.GetSlotGroup(map)?.parent) == StorageRole.None &&
                            !map.thingGrid.ThingsListAt(c).Any(t => t.def.category == ThingCategory.Item)).DefaultIfEmpty(IntVec3.Invalid).First();
                        if (!cell.IsValid || !cell.InBounds(map) || !cell.Standable(map) ||
                            !GenPlace.TryPlaceThing(part, cell, map, ThingPlaceMode.Direct) ||
                            !part.Spawned || part.Position != cell) return false;
                    }
                }
                committed = debit();
                return committed;
            }
            catch (Exception e) { Log.Warning("[PrivateProperty] Withdrawal staging failed: " + e.GetBaseException().Message); return false; }
            finally
            {
                if (!committed)
                    foreach (Thing staged in parts)
                    {
                        try
                        {
                            Thing part = staged;
                            if (part.Destroyed) { Log.Error("[PrivateProperty] A staged withdrawal piece was destroyed by another system."); continue; }
                            if (part.holdingOwner != null) part = part.holdingOwner.Take(part, part.stackCount);
                            if (part == null || part.Destroyed) continue;
                            if (part.Spawned) part.DeSpawn();
                            AssetOwnership.SetOwner(part, null);
                            if (PlaceInVault(map, part) > 0)
                            {
                                Log.Error("[PrivateProperty] Withdrawal rollback could not restore all silver/resources to the vault.");
                                DropNearVault(map, part);
                            }
                        }
                        catch (Exception e) { Log.Error("[PrivateProperty] Withdrawal rollback failed: " + e.GetBaseException().Message); }
                    }
            }
        }

        public static bool ReturnToColony(Pawn pawn, ThingDef def, int n, Map map)
        {
            var bank = GameComponent_Bank.Instance;
            if (bank == null || !AssetOwnership.ValidOwner(pawn) || map == null || n <= 0 ||
                bank.Balance(pawn, def) < n || def == ThingDefOf.Silver && TransactionBudget.Available(pawn) < n) return false;
            return WithdrawExact(map, def, n, null, () => bank.Debit(pawn, def, n));
        }

        /// <summary>Внести з інвентаря пішака (предмети лягають у банк, рахунок зростає).</summary>
        public static bool DepositFromInventory(Pawn pawn, ThingDef def, int n, Map map)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            if (bank == null || !AssetOwnership.ValidOwner(pawn) || map == null || n <= 0 || pawn.inventory == null) return false;
            if (def == null || bank.Balance(pawn, def) > int.MaxValue - n) return false;
            int have = pawn.inventory.innerContainer.Where(t => t.def == def &&
                (AssetOwnership.OwnerOf(t) == null || AssetOwnership.OwnerOf(t) == pawn)).Sum(t => t.stackCount);
            if (have < n) { Reject("PP_BankNotEnough".Translate(def.label, have)); return false; }

            int remaining = n, placed = 0;
            foreach (Thing t in pawn.inventory.innerContainer.Where(x => x.def == def &&
                (AssetOwnership.OwnerOf(x) == null || AssetOwnership.OwnerOf(x) == pawn)).ToList())
            {
                int take = Math.Min(remaining, t.stackCount);
                Pawn previousOwner = AssetOwnership.OwnerOf(t);
                Thing part = pawn.inventory.innerContainer.Take(t, take);
                int leftover = PlaceInVault(map, part);
                placed += take - leftover;
                if (leftover > 0)
                {
                    AssetOwnership.SetOwner(part, previousOwner);
                    if (!pawn.inventory.innerContainer.TryAdd(part, true)) DropNearVault(map, part);
                } // не влізло, назад
                remaining -= take;
                if (remaining <= 0) break;
            }
            if (placed < n) Reject("PP_BankVaultFull".Translate(placed));
            bank.Credit(pawn, def, placed);
            return placed > 0;
        }

        /// <summary>Зняти з рахунку в інвентар пішака.</summary>
        public static bool WithdrawToInventory(Pawn pawn, ThingDef def, int n, Map map)
        {
            var bank = GameComponent_Bank.Instance;
            if (bank == null || !AssetOwnership.ValidOwner(pawn) || map == null || pawn.Map != map ||
                n <= 0 || pawn.inventory == null || bank.Balance(pawn, def) < n ||
                def == ThingDefOf.Silver && TransactionBudget.Available(pawn) < n) return false;
            return WithdrawExact(map, def, n, pawn, () => bank.Debit(pawn, def, n));
        }

        public static bool WithdrawColonySilver(Map map, int amount)
        {
            var bank = GameComponent_Bank.Instance;
            if (bank == null || map == null || amount <= 0 || TransactionBudget.Available(null) < amount) return false;
            return WithdrawExact(map, ThingDefOf.Silver, amount, null, () => bank.DebitColony(amount));
        }

        // ---------- Звірка реєстру зі складами ----------

        /// <summary>
        /// Раз на 250 тіків: рахунки мертвих/зниклих пішаків анулюються (їхнє стає надлишком),
        /// нестача (згоріло, пограбували) списується з усіх рахунків пропорційно,
        /// надлишок виходить на склад колонії, усе всередині банку лишається забороненим.
        /// Без жодного банківського складу рахунки заморожені.
        /// </summary>
        public static void Reconcile(GameComponent_Bank bank)
        {
            List<ISlotGroupParent> vaults = AllVaults();
            if (vaults.Count == 0) return;

            bank.Accounts.RemoveAll(a => a.owner == null || a.owner.Dead || a.owner.Destroyed);

            var physical = new Dictionary<ThingDef, int>();
            foreach (ISlotGroupParent v in vaults)
            {
                Map map = StorageRoles.MapOf(v);
                SlotGroup g = v.GetSlotGroup();
                if (map == null || g == null) continue;
                foreach (IntVec3 c in g.CellsList)
                    foreach (Thing t in new List<Thing>(map.thingGrid.ThingsListAt(c)))
                    {
                        if (t.def.category != ThingCategory.Item) continue;
                        if (AssetOwnership.OwnerOf(t) != null)
                        {
                            // A physically misplaced private stack is not a deposit.
                            t.DeSpawn();
                            DropNearVault(map, t);
                            continue;
                        }
                        physical.TryGetValue(t.def, out int cur);
                        physical[t.def] = (int)Math.Min(int.MaxValue, (long)cur + t.stackCount);
                        AssetOwnership.SetOwner(t, null);
                        if (!t.IsForbidden(Faction.OfPlayer)) t.SetForbidden(true, false);
                    }
            }

            foreach (ThingDef def in physical.Keys.Union(bank.DefsWithClaims()).ToList())
            {
                physical.TryGetValue(def, out int p);
                long claims = bank.TotalClaims(def);

                if (p < claims)
                {
                    // Largest remainder: distribute exactly p units; deterministic ties, no
                    // accidental "extra" funds released on the next reconciliation.
                    var shares = bank.Accounts.Where(a => a.Get(def) > 0)
                        .Select(a => (account: a, old: a.Get(def))).ToList();
                    if (def == ThingDefOf.Silver && bank.ColonySilver > 0)
                        shares.Add((null, bank.ColonySilver));
                    var allocation = shares.Select(x => (x.account, x.old,
                        units: (int)((long)x.old * p / claims), remainder: (long)x.old * p % claims))
                        .OrderByDescending(x => x.remainder).ThenBy(x => x.account?.owner?.thingIDNumber ?? -1).ToList();
                    long extra = p - allocation.Sum(x => (long)x.units);
                    foreach (var x in allocation)
                    {
                        int next = x.units + (extra-- > 0 ? 1 : 0);
                        if (x.account == null) bank.SetColonySilverAfterLoss(next);
                        else { x.account.Add(def, next - x.old); LedgerUtility.Invalidate(x.account.owner); }
                    }
                    Messages.Message("PP_BankShortfall".Translate(def.label, claims - p),
                        MessageTypeDefOf.NegativeEvent, false);
                }
                else if (p > claims)
                {
                    int extra = (int)(p - claims);
                    foreach (ISlotGroupParent v in vaults)
                    {
                        if (extra <= 0) break;
                        Map map = StorageRoles.MapOf(v);
                        if (map == null) continue;
                        int take = Math.Min(extra, PhysicalCount(def, map));
                        if (take <= 0) continue;
                        foreach (Thing part in TakeFromVaults(map, def, take)) DropNearVault(map, part);
                        extra -= take;
                    }
                }
            }
        }
    }
}
