using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public sealed class MainTabWindow_Economy : MainTabWindow
    {
        private EconomyDemandView demand = new EconomyDemandView();
        private Vector2 shopScroll;
        private string shopQuery = "";
        private bool shopsPage;
        private Map previousMap;
        private List<ShopLine> shops;
        private long nextRefresh;
        public override Vector2 RequestedTabSize => new Vector2(1120f, 520f);

        private sealed class ShopLine
        {
            public ShopStore shop;
            public float rating;
            public long units;
            public int types;
        }
        public override void DoWindowContents(Rect rect)
        {
            Map map = Find.CurrentMap;
            if (map == null) return;
            if (map != previousMap)
            {
                previousMap = map; shops = null; shopScroll = Vector2.zero; shopQuery = "";
                demand = new EconomyDemandView();
            }
            Text.Font = GameFont.Small;
            var buttons = new (string key, Action action)[]
            {
                ("PP_EconomyMarket", () => shopsPage=false),
                ("PP_EconomyShops", () => { shopsPage=true; shops=null; }),
                ("PP_OrdersTitle", () => Find.WindowStack.Add(new Window_Orders(null))),
                ("PP_ExternalTitle", () => Find.WindowStack.Add(new Window_ExternalMarket(map))),
                ("PP_BankOpen", () => OpenBank(map)),
                ("PP_FinanceTitle", () => { if (!Find.WindowStack.IsOpen<Window_Finances>()) Find.WindowStack.Add(new Window_Finances(map)); }),
                ("PP_DiagnosticsTitle", () => { if (!Find.WindowStack.IsOpen<Window_Diagnostics>()) Find.WindowStack.Add(new Window_Diagnostics(map)); })
            };
            float buttonW = (rect.width-4*(buttons.Length-1))/buttons.Length;
            for(int i=0;i<buttons.Length;i++)
                if (Widgets.ButtonText(new Rect(rect.x+i*(buttonW+4),rect.y,buttonW,34),buttons[i].key.Translate()))
                    buttons[i].action();
            Rect page=new Rect(rect.x,rect.y+44,rect.width,rect.height-44);
            if (shopsPage) DrawShops(page,map); else demand.Draw(page,map);
        }

        private static void OpenBank(Map map)
        {
            var vaults = BankUtility.VaultsOn(map);
            if (vaults.Count == 0) { Messages.Message("PP_NoVault".Translate(), MessageTypeDefOf.RejectInput, false); return; }
            Find.WindowStack.Add(new Window_Bank(vaults[0]));
        }

        private static bool Match(string value, string filter) => string.IsNullOrEmpty(filter) ||
            (value ?? "").IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0;

        private void DrawShops(Rect r, Map map)
        {
            Widgets.Label(new Rect(r.x,r.y+4,74,28),"PP_PropertySearch".Translate());
            string next=Widgets.TextField(new Rect(r.x+80,r.y,r.width*.45f,32),shopQuery);
            if(next!=shopQuery) { shopQuery=next; shopScroll=Vector2.zero; }
            long now=Stopwatch.GetTimestamp();
            if(shops==null || now>=nextRefresh)
            {
                shops=EconomyMarket.Shops(map).Select(shop =>
                {
                    var items=shop.Stock();
                    return new ShopLine {shop=shop,rating=GameComponent_Reputation.Instance?.CustomerRating(shop) ?? 50f,units=items.Sum(t=>(long)t.stackCount),types=items.Select(t=>t.def).Distinct().Count()};
                }).OrderBy(x=>EconomyMarket.ShopLabel(x.shop)).ToList();
                nextRefresh=now+Stopwatch.Frequency;
            }
            var list=shops.Where(x=>Match(EconomyMarket.ShopLabel(x.shop),shopQuery)||Match(EconomyMarket.OwnerLabel(x.shop),shopQuery)).ToList();
            float w=r.width-18, nameW=w*.25f, ownerW=w*.17f, countW=w*.11f, kindsW=w*.09f, ratingW=w*.11f;
            float xOwner=nameW,xCount=xOwner+ownerW,xKinds=xCount+countW,xRating=xKinds+kindsW,xActions=xRating+ratingW;
            Widgets.Label(new Rect(r.x,r.y+40,nameW,32),"PP_ShopTitle".Translate());
            Widgets.Label(new Rect(r.x+xOwner,r.y+40,ownerW,32),"PP_ShopOwner".Translate());
            Widgets.Label(new Rect(r.x+xCount,r.y+40,countW,32),"PP_EconomyListedNow".Translate());
            Widgets.Label(new Rect(r.x+xKinds,r.y+40,kindsW,32),"PP_EconomyProductTypes".Translate());
            Widgets.Label(new Rect(r.x+xRating,r.y+40,ratingW,32),"PP_RatingShort".Translate());
            Rect outer=new Rect(r.x,r.y+76,r.width,r.height-76);
            if(list.Count==0) { Widgets.Label(outer,"PP_EconomyNoShops".Translate()); return; }
            const float rowH=36;
            Widgets.BeginScrollView(outer,ref shopScroll,new Rect(0,0,w,list.Count*rowH));
            for(int i=0;i<list.Count;i++)
            {
                var a=list[i]; float y=i*rowH;
                if(i%2==0) Widgets.DrawAltRect(new Rect(0,y,w,rowH));
                string label=EconomyMarket.ShopLabel(a.shop) + (a.shop.IsOpen ? "" : " ("+"PP_EconomyClosed".Translate()+")");
                Widgets.Label(new Rect(3,y+3,nameW-5,rowH),label.Truncate(nameW-5));
                TooltipHandler.TipRegion(new Rect(3,y,nameW-5,rowH),label);
                Widgets.Label(new Rect(xOwner,y+3,ownerW,rowH),EconomyMarket.OwnerLabel(a.shop).Truncate(ownerW));
                Widgets.Label(new Rect(xCount,y+3,countW,rowH),a.units.ToString());
                Widgets.Label(new Rect(xKinds,y+3,kindsW,rowH),a.types.ToString());
                Rect ratingRect=new Rect(xRating,y+3,ratingW,rowH);
                Widgets.Label(ratingRect,a.shop.IsOpen ? a.rating.ToString("0")+"/100" : "—");
                TooltipHandler.TipRegion(ratingRect,"PP_CustomerRating".Translate(a.rating.ToString("0")));
                float b=(w-xActions-4)/2;
                if(Widgets.ButtonText(new Rect(xActions,y+2,b,rowH-4),"PP_EconomyOpenShop".Translate()))
                    Find.WindowStack.Add(new Window_Shop(a.shop));
                if(Widgets.ButtonText(new Rect(xActions+b+4,y+2,b,rowH-4),"PP_DemandTitle".Translate()))
                    Find.WindowStack.Add(new Window_Demand(map,a.shop.Key));
            }
            Widgets.EndScrollView();
        }
    }

    // Clicking a concrete product opens all its current offers, without camera navigation.
    internal sealed class Window_EconomyOffers : Window
    {
        private readonly Map map;
        private readonly ThingDef def;
        private readonly string scope;
        private Vector2 scroll;
        private long nextRefresh;
        private List<EconomyMarket.Offer> offers;
        public Window_EconomyOffers(Map map, ThingDef def, string scope)
        {
            this.map=map; this.def=def; this.scope=scope;
            doCloseX=true; draggable=true; absorbInputAroundWindow=false;
        }
        public override Vector2 InitialSize=>new Vector2(800,460);
        public override void DoWindowContents(Rect r)
        {
            if(map==null || !Find.Maps.Contains(map)) { Close(); return; }
            Text.Font=GameFont.Medium;
            Widgets.Label(new Rect(0,0,r.width-40,34),def.LabelCap);
            Text.Font=GameFont.Small;
            long now=Stopwatch.GetTimestamp();
            if(offers==null || now>=nextRefresh)
            {
                offers=EconomyMarket.LiveOffers(map,scope,def).Select(x=>x.offer)
                    .OrderBy(o=>o.min).ThenBy(o=>o.Average).ToList();
                nextRefresh=now+Stopwatch.Frequency;
            }
            Widgets.Label(new Rect(0,38,r.width,32),"PP_EconomyOfferSummary".Translate(
                EconomyMarket.Average(offers.Sum(o=>o.silver),offers.Sum(o=>(double)o.units)),offers.Sum(o=>o.units)));
            float w=r.width-18,nameW=w*.40f, cellW=(w-nameW-100)/3;
            string[] headings={"PP_ShopTitle","PP_ShopQty","PP_EconomyPriceRange","PP_EconomyAskAverage"};
            Widgets.Label(new Rect(0,78,nameW,35),headings[0].Translate());
            for(int i=0;i<3;i++) Widgets.Label(new Rect(nameW+i*cellW,78,cellW,35),headings[i+1].Translate());
            Rect outer=new Rect(0,113,r.width,r.height-113);
            if(offers.Count==0) { Widgets.Label(outer,"PP_ShopEmpty".Translate()); return; }
            const float rowH=34;
            Widgets.BeginScrollView(outer,ref scroll,new Rect(0,0,w,offers.Count*rowH));
            for(int i=0;i<offers.Count;i++)
            {
                var o=offers[i]; float y=i*rowH;
                if(i%2==0) Widgets.DrawAltRect(new Rect(0,y,w,rowH));
                string name=EconomyMarket.ShopLabel(o.shop)+" ("+EconomyMarket.OwnerLabel(o.shop)+")";
                Widgets.Label(new Rect(3,y+2,nameW-5,rowH),name.Truncate(nameW-5));
                TooltipHandler.TipRegion(new Rect(0,y,nameW,rowH),name);
                Widgets.Label(new Rect(nameW,y+2,cellW,rowH),o.units.ToString());
                Widgets.Label(new Rect(nameW+cellW,y+2,cellW,rowH),o.min==o.max?o.min.ToString():o.min+"–"+o.max);
                Widgets.Label(new Rect(nameW+2*cellW,y+2,cellW,rowH),o.Average.ToString("0.00"));
                if(Widgets.ButtonText(new Rect(w-96,y+2,96,rowH-4),"PP_EconomyOpenShop".Translate()))
                    Find.WindowStack.Add(new Window_Shop(o.shop));
            }
            Widgets.EndScrollView();
        }
    }
}
