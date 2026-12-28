using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public class CustomerExperience : IExposable
    {
        public Pawn buyer, seller;
        public string shop;
        public int mapId, lastTick;
        public float satisfaction;
        public void ExposeData()
        {
            Scribe_References.Look(ref buyer, "buyer");
            Scribe_References.Look(ref seller, "seller");
            Scribe_Values.Look(ref shop, "shop");
            Scribe_Values.Look(ref mapId, "mapId");
            Scribe_Values.Look(ref lastTick, "lastTick");
            Scribe_Values.Look(ref satisfaction, "satisfaction");
        }
    }

    public class GameComponent_Reputation : GameComponent
    {
        private List<CustomerExperience> experiences = new List<CustomerExperience>();
        public GameComponent_Reputation(Game game) { }
        public static GameComponent_Reputation Instance => Current.Game?.GetComponent<GameComponent_Reputation>();
        private static int Now => Find.TickManager.TicksGame;
        private static bool Recent(CustomerExperience e) => e != null && e.buyer != null && !e.buyer.Dead &&
            Now - e.lastTick < 30 * GenDate.TicksPerDay;
        private IEnumerable<CustomerExperience> For(ShopStore shop) => experiences.Where(e => Recent(e) &&
            e.mapId == shop.Map.uniqueID && e.shop == shop.Key && e.seller == shop.Owner);
        private static float Decayed(CustomerExperience e) => e.satisfaction *
            Mathf.Clamp01(1f - (Now - e.lastTick) / (30f * GenDate.TicksPerDay));
        public float CustomerRating(ShopStore shop)
        {
            if (shop?.Map == null) return 50f;
            var rows = For(shop).ToList();
            return 50f + rows.Sum(e => Decayed(e)) / (2f * (rows.Count + 3));
        }
        public float Preference(Pawn buyer, ShopStore shop)
        {
            if (buyer == null || shop?.Map == null) return 1f;
            var own = For(shop).FirstOrDefault(e => e.buyer == buyer);
            float personal = own == null ? 0f : Decayed(own) / 100f;
            float publicScore = (CustomerRating(shop) - 50f) / 50f;
            float social = shop.Owner == null || buyer.relations == null ? 0f : buyer.relations.OpinionOf(shop.Owner) / 100f;
            return Mathf.Clamp(1f + .18f * personal * EconomicBehavior.Factor(buyer, EconomicFactor.CustomerLoyalty) +
                .12f * publicScore * EconomicBehavior.Factor(buyer, EconomicFactor.ReputationImportance) +
                .12f * social * EconomicBehavior.Factor(buyer, EconomicFactor.Social), .65f, 1.4f);
        }
        public void Observe(Pawn buyer, ShopStore shop, float priceRatio)
        {
            if (buyer == null || shop?.Map == null || float.IsNaN(priceRatio) || float.IsInfinity(priceRatio)) return;
            var e = For(shop).FirstOrDefault(x => x.buyer == buyer);
            if (e == null)
            {
                e = new CustomerExperience { buyer = buyer, seller = shop.Owner, shop = shop.Key, mapId = shop.Map.uniqueID, lastTick = Now };
                experiences.Add(e);
            }
            float target = Mathf.Clamp((1.15f - priceRatio) * 100f, -100f, 100f);
            e.satisfaction = Mathf.Lerp(Decayed(e), target, .2f);
            e.lastTick = Now;
        }
        public override void GameComponentTick()
        {
            if (Now % GenDate.TicksPerDay == 0) experiences.RemoveAll(e => !Recent(e));
        }
        public override void ExposeData()
        {
            Scribe_Collections.Look(ref experiences, "customerExperiences", LookMode.Deep);
            if (experiences == null) experiences = new List<CustomerExperience>();
        }
    }
}
