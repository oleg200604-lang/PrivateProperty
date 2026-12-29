using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // One row per actual stack: different quality, material and condition can mean different prices.
    public class Window_Shop : Window
    {
        private readonly ShopStore counter;
        private Vector2 scroll;
        private const float RowH = 32f;

        public Window_Shop(ShopStore counter)
        {
            this.counter = counter;
            doCloseX = true;
            draggable = true;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
            preventCameraMotion = false;
        }

        public override Vector2 InitialSize => new Vector2(860f, 550f);

        public override void DoWindowContents(Rect inRect)
        {
            if (counter == null || !counter.Alive) { Close(); return; }
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width - 40f, 32f), "PP_ShopTitle".Translate());
            Text.Font = GameFont.Small;
            if (!counter.IsOpen)
            {
                Widgets.Label(new Rect(0f, 36f, inRect.width, 48f), "PP_ShopNoOwner".Translate());
                return;
            }

            Pawn owner = counter.Owner;
            string ownerName = owner != null ? owner.LabelShortCap.ToString() : "PP_AssetColony".Translate().ToString();
            Widgets.Label(new Rect(0f, 36f, inRect.width, 24f),
                "PP_ShopOwner".Translate() + ": " + ownerName + "    " + "PP_ShopRevenue".Translate() + ": " +
                counter.Revenue.ToString("N0") + " (" + counter.SalesCount + ")");
            Widgets.Label(new Rect(0f, 63f, inRect.width - 155f, 24f), "PP_ShopHint".Translate());
            if (Widgets.ButtonText(new Rect(inRect.width - 150f, 60f, 150f, 27f), "PP_OrdersOpen".Translate()))
                Find.WindowStack.Add(new Window_Orders(counter));

            float y = 93f;
            if (counter.IsColony)
            {
                Widgets.Label(new Rect(4f, y, inRect.width - 260f, 29f),
                    "PP_ColonyTreasury".Translate(GameComponent_Bank.Instance?.ColonySilver ?? 0));
                string fixedLabel = counter.FixedShopPrice > 0 ? counter.FixedShopPrice.ToString() : "PP_ShopBasePrice".Translate().ToString();
                if (Widgets.ButtonText(new Rect(inRect.width - 250f, y, 250f, 28f),
                    "PP_ShopAllPrice".Translate() + ": " + fixedLabel))
                    EditPrice(counter.FixedShopPrice, n => counter.SetFixedShopPrice(n));
            }
            else
            {
                Widgets.Label(new Rect(4f, y, inRect.width - 230f, 28f), "PP_ShopPrivateAuto".Translate());
                StorageEntry entry = StorageRoles.EntryOf(counter.parent, true);
                if (entry != null) Widgets.CheckboxLabeled(new Rect(inRect.width - 220f, y, 215f, 28f),
                    "PP_AutoProcure".Translate(), ref entry.autoProcure);
            }
            y += 36f;
            Widgets.Label(new Rect(4f, y, inRect.width, 25f), "PP_ServiceAppeal".Translate((counter.ServiceAppeal * 100f).ToString("0")));
            y += 28f;
            Widgets.Label(new Rect(4f, y, inRect.width, 25f), "PP_CustomerRating".Translate(
                (GameComponent_Reputation.Instance?.CustomerRating(counter) ?? 50f).ToString("0")));
            y += 28f;
            Widgets.Label(new Rect(4f, y, 260f, 24f), "PP_ShopItem".Translate());
            Widgets.Label(new Rect(270f, y, 76f, 24f), "PP_ShopQty".Translate());
            Widgets.Label(new Rect(355f, y, 98f, 24f), "PP_ShopMarket".Translate());
            Widgets.Label(new Rect(460f, y, 75f, 24f), "PP_ShopPrice".Translate());
            y += 26f;

            List<Thing> stock = counter.Stock().OrderBy(t => t.def.label).ThenBy(t => ShopUtility.UnitPrice(counter, t)).ToList();
            if (stock.Count == 0)
            {
                Widgets.Label(new Rect(4f, y, inRect.width, 40f), "PP_ShopEmpty".Translate());
                return;
            }
            Rect outRect = new Rect(0f, y, inRect.width, inRect.height - y);
            float viewW = outRect.width - 16f;
            Widgets.BeginScrollView(outRect, ref scroll, new Rect(0f, 0f, viewW, stock.Count * RowH));
            for (int i = 0; i < stock.Count; i++)
            {
                Thing t = stock[i];
                ThingDef def = t.def;
                Rect row = new Rect(0f, i * RowH, viewW, RowH);
                if (i % 2 == 0) Widgets.DrawAltRect(row);
                string name = t.LabelCap.ToString();
                Widgets.Label(new Rect(4f, row.y + 3f, 260f, 24f), name.Truncate(255f));
                Widgets.Label(new Rect(270f, row.y + 3f, 75f, 24f), t.stackCount.ToString());
                Widgets.Label(new Rect(355f, row.y + 3f, 96f, 24f), t.MarketValue.ToString("F1"));
                Widgets.Label(new Rect(460f, row.y + 3f, 72f, 24f), ShopUtility.UnitPrice(counter, t).ToString());
                if (Widgets.ButtonText(new Rect(535f, row.y + 1f, 95f, RowH - 2f), "PP_ShopBuy".Translate()))
                    OpenBuyMenu(t);
                if (counter.IsColony)
                {
                    int price = counter.FixedPrice(def);
                    string label = price > 0 ? price.ToString() : "PP_ShopDefaultPrice".Translate().ToString();
                    if (Widgets.ButtonText(new Rect(635f, row.y + 1f, viewW - 635f, RowH - 2f), label))
                        EditPrice(price, n => counter.SetFixedPrice(def, n));
                }
            }
            Widgets.EndScrollView();
        }

        private void EditPrice(int price, Action<int> set)
        {
            Find.WindowStack.Add(new Window_RetailPrice(price, set));
        }

        private void OpenBuyMenu(Thing stack)
        {
            int unit = ShopUtility.UnitPrice(counter, stack);
            var bank = GameComponent_Bank.Instance;
            var opts = new List<FloatMenuOption>();
            foreach (Pawn p in counter.Map.mapPawns.FreeColonists)
            {
                if (p == counter.Owner || !ShopUtility.EligibleBuyer(p)) continue;
                Pawn buyer = p;
                int balance = bank?.Balance(buyer, ThingDefOf.Silver) ?? 0;
                int cap = Mathf.Min(stack.stackCount, balance / Mathf.Max(1, unit));
                string label = buyer.LabelShortCap + " (" + balance + ")";
                if (cap < 1) { opts.Add(new FloatMenuOption(label, null)); continue; }
                opts.Add(new FloatMenuOption(label, () =>
                {
                    if (cap == 1) ShopUtility.OrderPurchase(buyer, counter, stack, 1);
                    else Find.WindowStack.Add(new Dialog_Slider("PP_BankAmount".Translate(), 1, cap,
                        n => ShopUtility.OrderPurchase(buyer, counter, stack, n)));
                }));
            }
            if (opts.Count == 0) opts.Add(new FloatMenuOption("PP_ShopNoBuyers".Translate(), null));
            Find.WindowStack.Add(new FloatMenu(opts));
        }
    }

    public class Window_RetailPrice : Window
    {
        private readonly Action<int> apply;
        private string value;
        public Window_RetailPrice(int start, Action<int> apply)
        {
            this.apply = apply;
            value = start.ToString();
            doCloseX = true;
            absorbInputAroundWindow = true;
        }
        public override Vector2 InitialSize => new Vector2(440f, 190f);
        public override void DoWindowContents(Rect inRect)
        {
            Widgets.Label(new Rect(0f, 0f, inRect.width, 42f), "PP_ShopPriceHint".Translate());
            value = Widgets.TextField(new Rect(0f, 49f, inRect.width, 30f), value);
            if (Widgets.ButtonText(new Rect(0f, 88f, inRect.width, 30f), "PP_ShopApplyPrice".Translate()))
            {
                if (int.TryParse(value, out int n) && n >= 0 && n <= 1000000000)
                { apply(n); Close(); }
                else Messages.Message("PP_ShopInvalidPrice".Translate(), MessageTypeDefOf.RejectInput, false);
            }
        }
    }
}
