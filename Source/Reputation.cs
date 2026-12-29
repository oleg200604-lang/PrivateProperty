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
        // Zero denotes the colony. A lost private pawn reference must never become a public review.
        public int sellerId = -1;
        public float satisfaction;
        public void ExposeData()
        {
            Scribe_References.Look(ref buyer, "buyer");
            Scribe_References.Look(ref seller, "seller");
            Scribe_Values.Look(ref shop, "shop");
            Scribe_Values.Look(ref mapId, "mapId");
            Scribe_Values.Look(ref lastTick, "lastTick");
            Scribe_Values.Look(ref sellerId, "sellerId", -1);
            Scribe_Values.Look(ref satisfaction, "satisfaction");
            if (Scribe.mode == LoadSaveMode.PostLoadInit && sellerId < 0 && seller != null)
                sellerId = seller.thingIDNumber;
        }
    }

    public class FormerEmployment : IExposable
    {
        public Pawn worker, employer;
        public int lastTick;
        public float loyalty;
        public void ExposeData()
        {
            Scribe_References.Look(ref worker, "worker");
            Scribe_References.Look(ref employer, "employer");
            Scribe_Values.Look(ref lastTick, "lastTick");
            Scribe_Values.Look(ref loyalty, "loyalty");
        }
    }

    public class GameComponent_Reputation : GameComponent
    {
        private List<CustomerExperience> experiences = new List<CustomerExperience>();
        private List<FormerEmployment> former = new List<FormerEmployment>();
        private Dictionary<(int map, string shop, int seller), List<CustomerExperience>> byShop;
        private Dictionary<(Pawn buyer, Pawn seller), List<CustomerExperience>> byPair;
        private Dictionary<Pawn, Dictionary<Pawn, FormerEmployment>> byEmployer;

        public GameComponent_Reputation(Game game) { }
        public static GameComponent_Reputation Instance => Current.Game?.GetComponent<GameComponent_Reputation>();
        private static int Now => Find.TickManager.TicksGame;
        private const int Lifetime = 30 * GenDate.TicksPerDay;
        private static bool Valid(Pawn p) => p != null && !p.Dead && !p.Destroyed;
        private static bool Recent(int tick) => Now >= tick && Now - tick < Lifetime;
        private static bool Recent(CustomerExperience e) => e != null && Valid(e.buyer) &&
            (e.sellerId == 0 || e.sellerId > 0 && Valid(e.seller) && e.seller.thingIDNumber == e.sellerId) &&
            !string.IsNullOrEmpty(e.shop) && Recent(e.lastTick);
        private static bool Recent(FormerEmployment e) => e != null && Valid(e.worker) && Valid(e.employer) && Recent(e.lastTick);
        private static float Decay(float value, int tick) =>
            Mathf.Clamp(value, -100f, 100f) * Mathf.Clamp01(1f - (Now - tick) / (float)Lifetime);
        private static float Decayed(CustomerExperience e) => Decay(e.satisfaction, e.lastTick);
        private static float Decayed(FormerEmployment e) => Decay(e.loyalty, e.lastTick);

        private void Index(CustomerExperience e)
        {
            var key = (e.mapId, e.shop, e.sellerId);
            if (!byShop.TryGetValue(key, out var shops)) byShop[key] = shops = new List<CustomerExperience>();
            shops.Add(e);
            if (e.seller != null)
            {
                var pair = (e.buyer, e.seller);
                if (!byPair.TryGetValue(pair, out var people)) byPair[pair] = people = new List<CustomerExperience>();
                people.Add(e);
            }
        }

        private void EnsureIndex()
        {
            if (byShop != null) return;
            byShop = new Dictionary<(int,string,int), List<CustomerExperience>>();
            byPair = new Dictionary<(Pawn,Pawn), List<CustomerExperience>>();
            byEmployer = new Dictionary<Pawn, Dictionary<Pawn, FormerEmployment>>();
            foreach (var e in experiences.Where(Recent)) Index(e);
            foreach (var e in former.Where(Recent).OrderBy(e => e.lastTick))
            {
                if (!byEmployer.TryGetValue(e.employer, out var rows))
                    byEmployer[e.employer] = rows = new Dictionary<Pawn, FormerEmployment>();
                rows[e.worker] = e;
            }
        }

        private IEnumerable<CustomerExperience> For(ShopStore shop, Pawn seller)
        {
            EnsureIndex();
            return byShop.TryGetValue((shop.Map.uniqueID, shop.Key, seller?.thingIDNumber ?? 0), out var rows)
                ? rows.Where(Recent) : Enumerable.Empty<CustomerExperience>();
        }

        public float CustomerRating(ShopStore shop)
        {
            if (shop?.Map == null || !shop.IsOpen) return 50f;
            return Rating(For(shop, shop.Owner).Select(Decayed), 3);
        }

        private static float Rating(IEnumerable<float> scores, int prior)
        {
            float sum = 0f; int count = 0;
            foreach (float score in scores) { sum += score; count++; }
            return Mathf.Clamp(50f + sum / (2f * (count + prior)), 0f, 100f);
        }

        public float Preference(Pawn buyer, ShopStore shop)
        {
            if (buyer == null || shop?.Map == null) return 1f;
            Pawn seller = shop.Owner;
            var rows = For(shop, seller).ToList();
            var own = rows.FirstOrDefault(e => e.buyer == buyer);
            float personal = own == null ? 0f : Decayed(own) / 100f;
            float publicScore = (Rating(rows.Select(Decayed), 3) - 50f) / 50f;
            float social = seller == null || buyer.relations == null ? 0f : buyer.relations.OpinionOf(seller) / 100f;
            return Mathf.Clamp(1f + .15f * personal * EconomicBehavior.Factor(buyer, EconomicFactor.CustomerLoyalty) +
                .12f * publicScore * EconomicBehavior.Factor(buyer, EconomicFactor.ReputationImportance) +
                .12f * social * EconomicBehavior.Factor(buyer, EconomicFactor.Social), .65f, 1.4f);
        }

        public void Observe(Pawn buyer, ShopStore shop, float priceRatio)
        {
            if (buyer == null || shop?.Map == null || string.IsNullOrEmpty(shop.Key) ||
                float.IsNaN(priceRatio) || float.IsInfinity(priceRatio)) return;
            Pawn seller = shop.Owner;
            var e = For(shop, seller).FirstOrDefault(x => x.buyer == buyer);
            if (e == null)
            {
                e = new CustomerExperience { buyer = buyer, seller = seller, sellerId = seller?.thingIDNumber ?? 0,
                    shop = shop.Key, mapId = shop.Map.uniqueID, lastTick = Now };
                experiences.Add(e);
                Index(e);
            }
            // Fair price and real surroundings contribute independently; the ascetic's beauty weight can be zero.
            float service = Mathf.Clamp((shop.Attractiveness(buyer) - 1f) * 50f, -20f, 20f);
            float target = Mathf.Clamp((1.15f - priceRatio) * 100f + service, -100f, 100f);
            e.satisfaction = Mathf.Lerp(Decayed(e), target, .2f);
            e.lastTick = Now;
        }

        public float SellerExperience(Pawn buyer, Pawn seller)
        {
            if (!Valid(buyer) || !Valid(seller) || buyer == seller) return 0f;
            EnsureIndex();
            if (!byPair.TryGetValue((buyer, seller), out var rows)) return 0f;
            return rows.Where(Recent).Select(Decayed).DefaultIfEmpty(0f).Average();
        }

        public void RecordDeparture(Pawn employer, Contract contract)
        {
            if (!Valid(employer) || !Valid(contract?.pawn) || contract.observedHours <= 0) return;
            EnsureIndex();
            if (!byEmployer.TryGetValue(employer, out var rows))
                byEmployer[employer] = rows = new Dictionary<Pawn, FormerEmployment>();
            if (!rows.TryGetValue(contract.pawn, out var e))
            {
                e = new FormerEmployment { worker = contract.pawn, employer = employer };
                former.Add(e);
                rows[e.worker] = e;
            }
            e.lastTick = Now;
            e.loyalty = Mathf.Clamp(contract.unpaidHours > 0 ? Mathf.Min(-35f, contract.loyalty) : contract.loyalty, -100f, 100f);
        }

        public float FormerLoyalty(Pawn worker, Pawn employer)
        {
            if (!Valid(worker) || !Valid(employer)) return 0f;
            EnsureIndex();
            return byEmployer.TryGetValue(employer, out var rows) && rows.TryGetValue(worker, out var e) && Recent(e)
                ? Decayed(e) : 0f;
        }

        // One vote per worker across an employer's businesses. Active observed contracts override history.
        public float EmployerRating(Pawn employer)
        {
            if (!Valid(employer)) return 50f;
            EnsureIndex();
            var votes = new Dictionary<Pawn, float>();
            if (byEmployer.TryGetValue(employer, out var rows))
                foreach (var e in rows.Values.Where(Recent)) votes[e.worker] = Decayed(e);
            foreach (var map in Find.Maps)
            {
                var properties = MapComponent_Properties.Of(map);
                if (properties == null) continue;
                foreach (var area in properties.properties)
                    if (area.Owner == employer)
                        foreach (var c in area.Employees)
                            if (Valid(c?.pawn) && c.observedHours > 0) votes[c.pawn] = c.loyalty;
            }
            return Rating(votes.Values, 2);
        }

        public override void GameComponentTick()
        {
            if (Now % GenDate.TicksPerDay != 0) return;
            experiences.RemoveAll(e => !Recent(e));
            former.RemoveAll(e => !Recent(e));
            byShop = null;
        }
        public override void ExposeData()
        {
            Scribe_Collections.Look(ref experiences, "customerExperiences", LookMode.Deep);
            Scribe_Collections.Look(ref former, "formerEmployment", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (experiences == null) experiences = new List<CustomerExperience>();
                if (former == null) former = new List<FormerEmployment>();
                byShop = null;
            }
        }
    }

    // Opinion is derived from the recorded transaction outcome, never from OpinionOf itself.
    public class ThoughtWorker_TraderOpinion : ThoughtWorker
    {
        protected override ThoughtState CurrentSocialStateInternal(Pawn p, Pawn otherPawn)
        {
            if (EconomicBehavior.Factor(p, EconomicFactor.Social) <= 0f) return ThoughtState.Inactive;
            float score = GameComponent_Reputation.Instance?.SellerExperience(p, otherPawn) ?? 0f;
            return EmploymentRelations.ExperienceStage(score);
        }
    }

    public class ThoughtWorker_FormerEmployerOpinion : ThoughtWorker
    {
        protected override ThoughtState CurrentSocialStateInternal(Pawn p, Pawn otherPawn)
        {
            if (EconomicBehavior.Factor(p, EconomicFactor.Social) <= 0f ||
                EmploymentUtility.EmployerAreaOf(p)?.Owner == otherPawn) return ThoughtState.Inactive;
            return EmploymentRelations.ExperienceStage(GameComponent_Reputation.Instance?.FormerLoyalty(p, otherPawn) ?? 0f);
        }
    }
}
