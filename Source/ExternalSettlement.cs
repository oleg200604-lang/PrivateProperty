using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Quote the actual vanilla trade row, never execute a global TradeDeal or invent a price.
    // Unknown/mod-replaced API -> no auto transaction.
    internal static class ExternalQuote
    {
        private static readonly Type Session = AccessTools.TypeByName("RimWorld.TradeSession");
        private static readonly Type Row = AccessTools.TypeByName("RimWorld.Tradeable");
        private static readonly FieldInfo Trader = Session == null ? null : AccessTools.Field(Session, "trader");
        private static readonly FieldInfo Negotiator = Session == null ? null : AccessTools.Field(Session, "playerNegotiator");
        private static readonly FieldInfo Gift = Session == null ? null : AccessTools.Field(Session, "giftMode");
        private static readonly MethodInfo Add = Row?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "AddThing" && m.GetParameters().Length >= 2 &&
                m.GetParameters()[0].ParameterType == typeof(Thing) && m.GetParameters()[1].ParameterType.IsEnum &&
                m.GetParameters().Skip(2).All(p => p.IsOptional));
        private static readonly MethodInfo Price = Row?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "GetPriceFor" && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType.IsEnum && m.GetParameters().Skip(1).All(p => p.IsOptional) &&
                (m.ReturnType == typeof(float) || m.ReturnType == typeof(int)));
        internal static bool Available => Row != null && !Row.IsAbstract && Trader != null && Negotiator != null &&
            Gift != null && Add != null && Price != null;
        private static bool warned;
        internal static bool Idle => Available && GameComponent_Market.Instance?.autonomousExternalTrades == true && Trader.GetValue(null) == null && !Find.WindowStack.IsOpen<Dialog_Trade>();
        internal static int Unit(Pawn negotiator, ITrader trader, Thing thing, bool buying)
        {
            if (!Available)
            {
                if (!warned) { warned = true; Log.Warning("[PrivateProperty] v26 vanilla price adapter unavailable; automatic external transactions disabled."); }
                return 0;
            }
            if (!Idle || negotiator == null || trader == null || thing == null) return 0;
            object previousTrader = Trader.GetValue(null), previousPawn = Negotiator.GetValue(null), previousGift = Gift.GetValue(null);
            try
            {
                Trader.SetValue(null, trader);
                Negotiator.SetValue(null, negotiator);
                Gift.SetValue(null, false);
                object row = Activator.CreateInstance(Row, true);
                object transactor = Enum.Parse(Add.GetParameters()[1].ParameterType, buying ? "Trader" : "Colony");
                Add.Invoke(row, new[] { (object)thing, transactor }.Concat(Add.GetParameters().Skip(2).Select(p => p.DefaultValue)).ToArray());
                object action = Enum.Parse(Price.GetParameters()[0].ParameterType, buying ? "PlayerBuys" : "PlayerSells");
                float raw = Convert.ToSingle(Price.Invoke(row, new[] { action }.Concat(Price.GetParameters().Skip(1).Select(p => p.DefaultValue)).ToArray()));
                if (float.IsNaN(raw) || float.IsInfinity(raw) || raw <= 0f || raw > 1000000000f) return 0;
                // Integer silver; don't underpay a trader or promise more than its quote.
                return buying ? Math.Max(1, (int)Math.Ceiling(raw)) : (int)Math.Floor(raw);
            }
            catch (Exception e)
            {
                if (!warned) { warned = true; Log.Warning("[PrivateProperty] v26 price quote failed: " + e.GetBaseException().Message); }
                return 0;
            }
            finally
            {
                Gift.SetValue(null, previousGift);
                Negotiator.SetValue(null, previousPawn);
                Trader.SetValue(null, previousTrader);
            }
        }
    }

    internal static class ExternalTradeAccess
    {
        internal static ITrader TraderOf(Pawn p)
        {
            try
            {
                if (p == null || !p.Spawned || p.Downed || p.Dead || p.Faction == null ||
                    p.Faction == Faction.OfPlayer || p.Faction.HostileTo(Faction.OfPlayer)) return null;
                if (!((object)p is ITrader trader) || !trader.CanTradeNow || trader.TraderKind == null ||
                    trader.TradeCurrency != TradeCurrency.Silver) return null;
                return trader;
            }
            catch (Exception) { return null; }
        }
        internal static IEnumerable<Pawn> Traders(Pawn actor)
        {
            if (!ShopUtility.EligibleBuyer(actor) || !actor.Map.IsPlayerHome || !ExternalQuote.Available) yield break;
            foreach (Pawn p in actor.Map.mapPawns.AllPawnsSpawned)
                if (TraderOf(p) != null && actor.CanReserve(p) && actor.CanReach(p, PathEndMode.Touch, Danger.Some)) yield return p;
        }
        internal static bool OrdinaryItem(Thing t) => t != null && !t.Destroyed && t.def.category == ThingCategory.Item &&
            !(t is MinifiedThing) && !(t is Corpse) && t.def != ThingDefOf.Silver && t.stackCount > 0;
        internal static List<Thing> Goods(ITrader trader)
        {
            try
            {
                return trader?.Goods?.Where(t => t != null && !t.Destroyed && !t.Spawned &&
                    t.holdingOwner != null && AssetOwnership.OwnerOf(t) == null).Distinct().ToList() ?? new List<Thing>();
            }
            catch (Exception) { return new List<Thing>(); }
        }
        internal static bool WillBuy(ITrader trader, Pawn actor, Thing item)
        {
            if (!OrdinaryItem(item) || !ExternalTradeRules.Capability(trader.TraderKind, item.def).sell) return false;
            try { return trader.ColonyThingsWillingToBuy(actor).Contains(item); }
            catch (Exception) { return false; }
        }
        internal static bool AtTrader(Pawn actor, Pawn trader) => ShopUtility.EligibleBuyer(actor) &&
            trader != null && actor.Map == trader.Map && Math.Abs(actor.Position.x - trader.Position.x) <= 1 &&
            Math.Abs(actor.Position.z - trader.Position.z) <= 1 && TraderOf(trader) != null;
    }

    // One bank claim is backed by one real physical silver unit. No world credit or created silver.
    internal static class ExternalSettlement
    {
        private static IEnumerable<Thing> VaultStacks(Map map) => BankUtility.VaultsOn(map)
            .Where(v => v.GetSlotGroup() != null).SelectMany(v => v.GetSlotGroup().CellsList)
            .SelectMany(c => map.thingGrid.ThingsListAt(c)).Where(t => t.Spawned && t.def == ThingDefOf.Silver &&
                AssetOwnership.OwnerOf(t) == null && BankUtility.IsInVault(t)).Distinct();
        private static long Claims(GameComponent_Bank bank) => (long)bank.ColonySilver +
            bank.Accounts.Sum(a => (long)a.Get(ThingDefOf.Silver));
        private static bool Backed(GameComponent_Bank bank) => bank != null &&
            Claims(bank) <= Find.Maps.Sum(m => VaultStacks(m).Sum(t => (long)t.stackCount));
        internal static int LiquidSilver(Map map) => (int)Math.Min(int.MaxValue, VaultStacks(map).Sum(t => (long)t.stackCount));

        private static void PutBack(Thing part, ThingOwner owner, Pawn fallback, Pawn previous)
        {
            if (part == null || part.Destroyed) return;
            if (part.holdingOwner == owner && owner != null) { AssetOwnership.SetOwner(part, previous); return; }
            if (part.holdingOwner != null) part = part.holdingOwner.Take(part, part.stackCount);
            if (part == null || part.Destroyed) return;
            if (part.Spawned) part.DeSpawn();
            AssetOwnership.SetOwner(part, previous);
            // Exact piece first. Merging is permitted only during recovery, after restoring ownership.
            if (owner != null && owner.TryAdd(part, false)) return;
            if (owner != null && owner.TryAdd(part, true)) return;
            if (fallback != null && fallback.Spawned && !part.Destroyed && !part.Spawned && part.holdingOwner == null)
            {
                if (!GenPlace.TryPlaceThing(part, fallback.Position, fallback.Map, ThingPlaceMode.Near))
                    GenSpawn.Spawn(part, fallback.Position, fallback.Map, WipeMode.VanishOrMoveAside);
                Log.Warning("[PrivateProperty] v26 trade rollback required physical drop.");
            }
        }
        private static void RestoreVault(Thing part, Thing original, IntVec3 cell, Map map)
        {
            if (part == null || part.Destroyed) return;
            if (part.holdingOwner != null) part = part.holdingOwner.Take(part, part.stackCount);
            if (part == null || part.Destroyed) return;
            AssetOwnership.SetOwner(part, null);
            if (part.Spawned && BankUtility.IsInVault(part)) return;
            if (part.Spawned) part.DeSpawn();
            part.SetForbidden(true, false);
            if (original != part && original.Spawned && original.CanStackWith(part))
            {
                original.TryAbsorbStack(part, true);
                if (part.Destroyed) return;
            }
            GenSpawn.Spawn(part, cell, map, WipeMode.VanishOrMoveAside);
        }

        // Import into the negotiator's inventory; the account owner can be an employer.
        // Perform both physical stages before debiting. Never use ITrader.GiveSoldThing... (void, no rollback).
        internal static bool Buy(Pawn actor, Pawn traderPawn, Pawn buyer, Thing goods, int qty, int maximum,
            out Thing purchased, out int paid, ProductionOrder order = null, bool emergencyFood = false)
        {
            purchased = null; paid = 0;
            ITrader trader = ExternalTradeAccess.TraderOf(traderPawn);
            var bank = GameComponent_Bank.Instance;
            if (trader == null || !ExternalTradeAccess.AtTrader(actor, traderPawn) || !AssetOwnership.ValidOwner(buyer) ||
                GameComponent_Assets.Instance == null || !ExternalTradeAccess.OrdinaryItem(goods) || qty <= 0 ||
                goods.stackCount < qty || !ExternalTradeAccess.Goods(trader).Contains(goods) || !Backed(bank)) return false;
            int price = ExternalQuote.Unit(actor, trader, goods, true);
            long cost = (long)price * qty;
            if (price <= 0 || price > maximum || cost > int.MaxValue || TransactionBudget.Available(buyer, order, emergencyFood) < cost) return false;
            var vaults = VaultStacks(actor.Map).ToList();
            if (vaults.Sum(t => (long)t.stackCount) < cost) return false;
            Map map = actor.Map;
            ThingOwner source = goods.holdingOwner, target = actor.inventory.innerContainer;
            Thing part = null; bool committed = false;
            var payments = new List<(Thing payment, Thing original, IntVec3 cell)>();
            try
            {
                part = source.Take(goods, qty);
                if (part == null || part.stackCount != qty) return false;
                AssetOwnership.SetOwner(part, buyer);
                if (AssetOwnership.OwnerOf(part) != buyer || !target.TryAdd(part, false) || !target.Contains(part)) return false;
                int remaining = (int)cost;
                foreach (Thing vault in vaults)
                {
                    if (remaining <= 0) break;
                    int take = Math.Min(remaining, vault.stackCount);
                    IntVec3 cell = vault.Position;
                    Thing payment = vault.SplitOff(take);
                    if (payment == null) return false;
                    payments.Add((payment, vault, cell));
                    if (payment.stackCount != take) return false;
                    if (payment.Spawned) payment.DeSpawn();
                    AssetOwnership.SetOwner(payment, null);
                    payment.SetForbidden(false, false);
                    if (!source.TryAdd(payment, false) || !source.Contains(payment) || payment.stackCount != take ||
                        !ExternalTradeAccess.Goods(trader).Contains(payment)) return false;
                    remaining -= take;
                }
                if (remaining != 0) return false;
                if (!bank.Debit(buyer, ThingDefOf.Silver, (int)cost)) return false;
                committed = true;
                purchased = part; paid = (int)cost;
                TransactionFeedback.Emit(buyer, traderPawn, paid);
                if (emergencyFood) TransactionBudget.ReleaseOpenAfterFood(buyer);
                return true;
            }
            catch (Exception e) { Log.Warning("[PrivateProperty] v26 import failed: " + e.GetBaseException().Message); return false; }
            finally
            {
                if (!committed)
                {
                    foreach (var entry in payments)
                        try { RestoreVault(entry.payment, entry.original, entry.cell, map); }
                        catch (Exception e) { Log.Error("[PrivateProperty] Vault rollback failed: " + e.GetBaseException().Message); }
                    try { if (part != null) PutBack(part, source, traderPawn, null); }
                    catch (Exception e) { Log.Error("[PrivateProperty] v26 goods rollback failed: " + e.GetBaseException().Message); }
                }
            }
        }

        private sealed class DepositSlot
        {
            public IntVec3 cell;
            public Thing merge;
            public int before;
        }
        private static DepositSlot Slot(Map map, Thing silver, int amount)
        {
            foreach (Thing t in VaultStacks(map))
                if (t.stackCount <= t.def.stackLimit - amount && t.CanStackWith(silver))
                    return new DepositSlot { cell = t.Position, merge = t, before = t.stackCount };
            foreach (ISlotGroupParent v in BankUtility.VaultsOn(map))
                foreach (IntVec3 c in v.GetSlotGroup()?.CellsList ?? new List<IntVec3>())
                    if (c.GetMaxItemsAllowedInCell(map) > map.thingGrid.ThingsListAt(c).Count(t => t.def.category == ThingCategory.Item))
                        return new DepositSlot { cell = c };
            return null;
        }
        internal static int ExportCapacity(Map map, Thing silver)
        {
            int best = 0;
            foreach (Thing t in VaultStacks(map))
                if (t.CanStackWith(silver)) best = Math.Max(best, t.def.stackLimit - t.stackCount);
            if (Slot(map, silver, silver.def.stackLimit) != null) best = silver.def.stackLimit;
            return best;
        }

        // Export a carried private stack. The actual trader pays physical silver into a vault.
        internal static bool Sell(Pawn actor, Pawn traderPawn, Pawn seller, Thing goods, int minimum, out int paid)
        {
            paid = 0;
            ITrader trader = ExternalTradeAccess.TraderOf(traderPawn);
            var bank = GameComponent_Bank.Instance;
            if (trader == null || !ExternalTradeAccess.AtTrader(actor, traderPawn) || !AssetOwnership.ValidOwner(seller) ||
                !ExternalTradeAccess.OrdinaryItem(goods) || AssetOwnership.OwnerOf(goods) != seller ||
                actor.carryTracker.CarriedThing != goods || !ExternalTradeRules.Capability(trader.TraderKind, goods.def).sell ||
                GameComponent_Assets.Instance == null || !Backed(bank)) return false;
            int price = ExternalQuote.Unit(actor, trader, goods, false);
            long cost = (long)price * goods.stackCount;
            if (price <= 0 || price < minimum || cost <= 0 || cost > int.MaxValue ||
                bank.Balance(seller, ThingDefOf.Silver) > int.MaxValue - cost) return false;
            Thing silver = ExternalTradeAccess.Goods(trader).FirstOrDefault(t => t.def == ThingDefOf.Silver && t.stackCount >= cost &&
                Slot(actor.Map, t, (int)cost) != null);
            if (silver == null) return false;
            Map map = actor.Map;
            DepositSlot slot = Slot(map, silver, (int)cost);
            ThingOwner receiver = silver.holdingOwner, origin = goods.holdingOwner;
            Thing part = null, payment = null; bool committed = false;
            try
            {
                part = origin.Take(goods, goods.stackCount);
                if (part == null) return false;
                AssetOwnership.SetOwner(part, null);
                if (AssetOwnership.OwnerOf(part) != null || !receiver.TryAdd(part, false) || !receiver.Contains(part) ||
                    !ExternalTradeAccess.Goods(trader).Contains(part)) return false;
                payment = receiver.Take(silver, (int)cost);
                if (payment == null || payment.stackCount != cost) return false;
                AssetOwnership.SetOwner(payment, null); payment.SetForbidden(true, false);
                if (slot.merge != null)
                {
                    slot.merge.TryAbsorbStack(payment, true);
                    if (slot.merge.stackCount - slot.before != cost || !payment.Destroyed) return false;
                }
                else
                {
                    GenSpawn.Spawn(payment, slot.cell, map);
                    if (!BankUtility.IsInVault(payment) || payment.stackCount != cost) return false;
                }
                // No other game tick between physical delivery and credit.
                int before = bank.Balance(seller, ThingDefOf.Silver);
                if (!AssetOwnership.ValidOwner(seller) || before > int.MaxValue - cost) return false;
                bank.Credit(seller, ThingDefOf.Silver, (int)cost);
                if (bank.Balance(seller, ThingDefOf.Silver) - before != cost) return false;
                committed = true; paid = (int)cost;
                TransactionFeedback.Emit(traderPawn, seller, paid);
                return true;
            }
            catch (Exception e) { Log.Warning("[PrivateProperty] v26 export failed: " + e.GetBaseException().Message); return false; }
            finally
            {
                if (!committed)
                {
                    try
                    {
                        if (slot.merge != null && slot.merge.Spawned && slot.merge.stackCount > slot.before)
                        {
                            Thing absorbed = slot.merge.SplitOff(slot.merge.stackCount - slot.before);
                            PutBack(absorbed, receiver, traderPawn, null);
                        }
                        if (payment != null && !payment.Destroyed) PutBack(payment, receiver, traderPawn, null);
                    }
                    catch (Exception e) { Log.Error("[PrivateProperty] v26 silver rollback failed: " + e.GetBaseException().Message); }
                    try { if (part != null) PutBack(part, origin, actor, seller); }
                    catch (Exception e) { Log.Error("[PrivateProperty] v26 export rollback failed: " + e.GetBaseException().Message); }
                }
            }
        }
    }
}
