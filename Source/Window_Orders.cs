using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    /// <summary>База замовлень: усі замовлення, створення нових від імені магазину (якщо відкрито з магазину) або колонії.</summary>
    public class Window_Orders : Window
    {
        private readonly ShopStore shop; // null = замовлення від колонії
        private Vector2 scroll;
        private const float RowH = 30f;

        public Window_Orders(ShopStore shop)
        {
            this.shop = shop;
            doCloseX = true;
            draggable = true;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
            preventCameraMotion = false;
        }

        public override Vector2 InitialSize => new Vector2(900f, 540f);

        public override void DoWindowContents(Rect inRect)
        {
            GameComponent_Orders comp = GameComponent_Orders.Instance;
            if (comp == null) { Close(); return; }

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width - 430f, 32f), "PP_OrdersTitle".Translate());
            Text.Font = GameFont.Small;

            string who = shop != null && shop.Owner != null
                ? "PP_OrderShop".Translate(shop.Owner.LabelShort).ToString()
                : "PP_OrderColony".Translate().ToString();
            if (Widgets.ButtonText(new Rect(inRect.width - 250f, 0f, 240f, 30f), "PP_OrdersNew".Translate().ToString() + ": " + who))
                StartNewOrder(comp);

            if (Widgets.ButtonText(new Rect(inRect.width - 420f, 0f, 160f, 30f), "PP_DemandTitle".Translate()))
                Find.WindowStack.Add(new Window_Demand(shop?.Map ?? Find.CurrentMap, shop?.Key));
            float y = 42f;
            Widgets.Label(new Rect(4f, y, 40f, 24f), "<b>#</b>");
            Widgets.Label(new Rect(44f, y, 150f, 24f), "<b>" + "PP_OrderBuyer".Translate() + "</b>");
            Widgets.Label(new Rect(200f, y, 150f, 24f), "<b>" + "PP_ShopItem".Translate() + "</b>");
            Widgets.Label(new Rect(355f, y, 110f, 24f), "<b>" + "PP_OrderProgress".Translate() + "</b>");
            Widgets.Label(new Rect(470f, y, 110f, 24f), "<b>" + "PP_ShopPrice".Translate() + "</b>");
            Widgets.Label(new Rect(585f, y, 120f, 24f), "<b>" + "PP_OrderSupplier".Translate() + "</b>");
            y += 26f;

            List<ProductionOrder> list = comp.Orders.OrderByDescending(o => o.id).ToList();
            if (list.Count == 0)
            {
                Widgets.Label(new Rect(4f, y, inRect.width, 24f), "PP_OrdersEmpty".Translate());
                return;
            }

            Rect outRect = new Rect(0f, y, inRect.width, inRect.height - y);
            float viewW = outRect.width - 16f;
            Rect viewRect = new Rect(0f, 0f, viewW, list.Count * RowH);

            Widgets.BeginScrollView(outRect, ref scroll, viewRect);
            for (int i = 0; i < list.Count; i++)
            {
                ProductionOrder o = list[i];
                Rect row = new Rect(0f, i * RowH, viewW, RowH);
                if (i % 2 == 0) Widgets.DrawAltRect(row);

                string buyer = o.buyerPawn != null ? (o.buyerAreaId >= 0 ? "PP_OrderWorkshop".Translate(o.buyerPawn.LabelShort).ToString() :
                    "PP_OrderShop".Translate(o.buyerPawn.LabelShort).ToString()) : "PP_OrderColony".Translate().ToString();
                string progress = o.status == OrderStatus.Accepted
                    ? o.Arrived + "/" + o.quantity + (o.ready > 0 ? " (+" + o.ready + ")" : "")
                    : o.Arrived + "/" + o.quantity;
                if (o.InTransit) progress += " →" + o.shipmentCount;
                string price = o.internalTransfer ? "PP_OrderInternal".Translate().ToString() : o.status == OrderStatus.Open
                    ? o.offerPerUnit + " → " + o.maxPerUnit
                    : (o.agreedPerUnit > 0 ? o.agreedPerUnit.ToString() : "-");
                PropertyArea sup = o.Supplier();
                string supplier = o.sourceStoreKey != null ? "PP_OrderShop".Translate(o.supplierPawn?.LabelShort.ToString() ?? "PP_OrderColony".Translate().ToString()).ToString() :
                    sup != null ? (sup.Owner?.LabelShort.ToString() ?? sup.label) : ("PP_OrderStatus" + o.status).Translate().ToString();

                Widgets.Label(new Rect(4f, row.y + 3f, 36f, 24f), o.id.ToString() + (o.rawProduction ? "R" : o.automatic ? "*" : ""));
                Widgets.Label(new Rect(44f, row.y + 3f, 150f, 24f), buyer.Truncate(150f));
                Widgets.Label(new Rect(200f, row.y + 3f, 150f, 24f), (o.quantity + " × " + o.def.label).Truncate(150f));
                var progressRect = new Rect(355f, row.y + 3f, 110f, 24f);
                Widgets.Label(progressRect, progress);
                TooltipHandler.TipRegion(progressRect, "PP_DeliveryProgress".Translate(o.Arrived, o.delivered, o.quantity).ToString() +
                    (o.deliveryReason.NullOrEmpty() ? "" : "\n" + o.deliveryReason.Translate() +
                        (o.deliveryCarrier.NullOrEmpty() ? "" : " — " + o.deliveryCarrier)) +
                    (o.planningDetail.NullOrEmpty() ? "" : "\n" + o.planningDetail));
                Widgets.Label(new Rect(470f, row.y + 3f, 110f, 24f), price);
                var supplierRect = new Rect(585f, row.y + 3f, 140f, 24f);
                if (o.status == OrderStatus.Open && o.automatic && !o.planningReason.NullOrEmpty())
                {
                    string reason = o.planningReason.Translate().ToString();
                    Widgets.Label(supplierRect, reason.Truncate(130f));
                    TooltipHandler.TipRegion(supplierRect, reason);
                }
                else
                {
                    string detail = o.status == OrderStatus.Accepted && !o.deliveryReason.NullOrEmpty() ?
                        o.deliveryReason.Translate().ToString() : supplier;
                    Widgets.Label(supplierRect, detail.Truncate(130f));
                    if (o.status == OrderStatus.Accepted)
                        TooltipHandler.TipRegion(supplierRect, supplier + " — " + (o.planningReason ?? "PP_OrderStatusAccepted").Translate() +
                            " (" + o.ready + "/" + o.Remaining + ")\n" + detail + " — " + (o.deliveryCarrier ?? ""));
                }

                if (o.status == OrderStatus.Open || o.status == OrderStatus.Accepted)
                {
                    if (Widgets.ButtonText(new Rect(viewW - 110f, row.y + 1f, 100f, RowH - 2f), "PP_OrderCancel".Translate()))
                        OrderUtility.Cancel(o, playerRequested: true);
                }
                else
                {
                    GUI.color = Color.gray;
                    Widgets.Label(new Rect(viewW - 110f, row.y + 3f, 100f, 24f), ("PP_OrderStatus" + o.status).Translate());
                    GUI.color = Color.white;
                }
            }
            Widgets.EndScrollView();
        }

        private void StartNewOrder(GameComponent_Orders comp)
        {
            Pawn buyer = null;
            string destKey = null;
            if (shop != null)
            {
                buyer = shop.Owner;
                if (!shop.IsOpen)
                {
                    Messages.Message("PP_ShopNoOwner".Translate(), MessageTypeDefOf.RejectInput, false);
                    return;
                }
                destKey = StorageRoles.KeyOf(shop.parent);
            }

            Find.WindowStack.Add(new Window_PickProduct(def =>
                Find.WindowStack.Add(new Dialog_Slider("PP_BankAmount".Translate(), 1, 500,
                    n => comp.Create(def, n, buyer, destKey), 10)),
                shop == null ? null : shop.parent.GetStoreSettings()?.filter));
        }
    }

    /// <summary>Вибір товару для замовлення: пошук за назвою серед усього, що можна виготовити на верстатах.</summary>
    public class Window_PickProduct : Window
    {
        private readonly Action<ThingDef> onPick;
        private readonly List<ThingDef> all;
        private string filter = "";
        private Vector2 scroll;

        public Window_PickProduct(Action<ThingDef> onPick, ThingFilter allowed = null)
        {
            this.onPick = onPick;
            all = OrderUtility.CraftableDefs().Where(d => allowed == null || allowed.Allows(d)).ToList();
            doCloseX = true;
            draggable = true;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
        }

        public override Vector2 InitialSize => new Vector2(420f, 560f);

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width - 40f, 32f), "PP_OrderPick".Translate());
            Text.Font = GameFont.Small;

            filter = Widgets.TextField(new Rect(0f, 38f, inRect.width, 28f), filter);
            List<ThingDef> shown = all
                .Where(d => filter.NullOrEmpty() || d.label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            Rect outRect = new Rect(0f, 72f, inRect.width, inRect.height - 72f);
            Rect viewRect = new Rect(0f, 0f, outRect.width - 16f, shown.Count * 28f);
            Widgets.BeginScrollView(outRect, ref scroll, viewRect);
            for (int i = 0; i < shown.Count; i++)
            {
                ThingDef d = shown[i];
                if (Widgets.ButtonText(new Rect(0f, i * 28f, viewRect.width, 26f),
                        d.LabelCap.ToString() + "  (" + d.BaseMarketValue.ToString("F0") + ")"))
                {
                    onPick(d);
                    Close();
                }
            }
            Widgets.EndScrollView();
        }
    }
}
