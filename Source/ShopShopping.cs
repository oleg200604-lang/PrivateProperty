using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace PrivateProperty
{
    // Retained for old saves/Defs; purchases now come from the normal need job givers.
    public class JoyGiver_Shopping : JoyGiver
    {
        public override Job TryGiveJob(Pawn pawn) => null;
    }

    [HarmonyPatch]
    public static class Patch_GetFood_PreferShop
    {
        private static MethodBase FindTarget() => AccessTools.Method(typeof(JobGiver_GetFood), "TryGiveJob", new[] { typeof(Pawn) });
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] Food job hook unavailable.");
            return false;
        }
        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => FindTarget();
        public static void Postfix(Pawn pawn, ref Job __result)
        {
            Job job = ShopConsumer.FoodJob(pawn, __result);
            if (job != null) __result = job;
        }
    }

    [HarmonyPatch]
    public static class Patch_OptimizeApparel_Shopping
    {
        private static MethodBase FindTarget()
        {
            Type type = AccessTools.TypeByName("RimWorld.JobGiver_OptimizeApparel");
            return type == null ? null : AccessTools.Method(type, "TryGiveJob", new[] { typeof(Pawn) });
        }
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] Apparel job hook unavailable.");
            return false;
        }
        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => FindTarget();
        public static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || pawn == null || !ShopUtility.EligibleBuyer(pawn)) return;
            if (!ShoppingPoll.ShouldCheck(pawn)) return;
            Job job = ShopConsumer.ApparelJob(pawn);
            if (job != null) __result = job;
        }
    }

    // Per-game nonpersistent throttle: loading starts with fresh checks, no pawn or game leaks.
    public class ShoppingPoll : GameComponent
    {
        private readonly Dictionary<int, int> next = new Dictionary<int, int>();
        public ShoppingPoll(Game game) { }
        public static bool ShouldCheck(Pawn pawn)
        {
            var c = Current.Game?.GetComponent<ShoppingPoll>();
            if (c == null) return false;
            int now = Find.TickManager.TicksGame;
            int id = pawn.thingIDNumber;
            if (c.next.TryGetValue(id, out int tick) && now < tick) return false;
            c.next[id] = now + 1250;
            return true;
        }
    }

    public class JobDriver_Shopping : JobDriver
    {
        private string shopKey;
        private Pawn quotedSeller;
        private bool quotedColony;
        private int quotedUnit;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref shopKey, "ppShopKey");
            Scribe_References.Look(ref quotedSeller, "ppQuotedSeller");
            Scribe_Values.Look(ref quotedColony, "ppQuotedColony");
            Scribe_Values.Look(ref quotedUnit, "ppQuotedUnit");
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Thing stack = job.targetA.Thing;
            ShopStore shop = stack != null && stack.Spawned ? StorageRoles.ShopAt(stack.Position, stack.Map) : null;
            if (ShopUtility.PurchaseProblem(pawn, shop, stack, job.count) != null) return false;
            if (!pawn.Reserve(job.targetA, job, 1, job.count, null, errorOnFailed)) return false;
            if (quotedUnit == 0)
            {
                shopKey = shop.Key;
                quotedSeller = shop.Owner;
                quotedColony = shop.IsColony;
                quotedUnit = ShopUtility.UnitPrice(shop, stack);
            }
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            yield return Toils_General.Wait(120);
            Toil buy = new Toil();
            buy.defaultCompleteMode = ToilCompleteMode.Instant;
            buy.initAction = () =>
            {
                Thing stack = job.targetA.Thing;
                ShopStore shop = stack != null && stack.Spawned ? StorageRoles.ShopAt(stack.Position, stack.Map) : null;
                bool wear = job.targetB.IsValid && !job.playerForced;
                // Old in-flight v19 jobs do not have a bound quote; cancel without payment.
                if (shop == null || quotedUnit <= 0 || shop.Key != shopKey || shop.Owner != quotedSeller ||
                    shop.IsColony != quotedColony || (wear && !ShopConsumer.WantsApparel(pawn, stack)) ||
                    (!job.playerForced && stack != null && stack.def.IsDrug && !ConsumerPreferences.WantsDrug(pawn, stack)) ||
                    !ShopUtility.TryBuy(pawn, shop, stack, job.count, job.playerForced, out Thing purchased, quotedUnit))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (wear) ShopConsumer.WearPurchased(pawn, purchased);
            };
            yield return buy;
        }
    }
}
