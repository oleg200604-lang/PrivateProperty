using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    /// <summary>Вікно банку: баланси колоністів за вибраним ресурсом і операції (внесок, зняття, переказ).</summary>
    public class Window_Bank : Window
    {
        private readonly ISlotGroupParent vault;
        private ThingDef def = ThingDefOf.Silver;
        private Vector2 scroll;

        private const float RowH = 30f;

        public Window_Bank(ISlotGroupParent vault)
        {
            this.vault = vault;
            doCloseX = true;
            draggable = true;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
            preventCameraMotion = false;
        }

        public override Vector2 InitialSize => new Vector2(840f, 520f);

        public override void DoWindowContents(Rect inRect)
        {
            GameComponent_Bank bank = GameComponent_Bank.Instance;
            if (bank == null || vault == null || !StorageRoles.IsAlive(vault) || StorageRoles.RoleOf(vault) != StorageRole.Bank)
            {
                Close();
                return;
            }
            Map map = StorageRoles.MapOf(vault);

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width - 40f, 32f), "PP_BankTitle".Translate());
            Text.Font = GameFont.Small;

            // Вибір ресурсу: лише ті, що колонія реально рахує як ресурси, + срібло + ті, що вже на рахунках.
            if (Widgets.ButtonText(new Rect(0f, 38f, 260f, 30f),
                    "PP_BankResource".Translate().ToString() + ": " + def.LabelCap.ToString()))
            {
                var defs = new HashSet<ThingDef>(map.resourceCounter.AllCountedAmounts.Keys) { ThingDefOf.Silver };
                foreach (ThingDef d in bank.DefsWithClaims()) defs.Add(d);
                var opts = new List<FloatMenuOption>();
                foreach (ThingDef d in defs.OrderBy(x => x.label))
                {
                    ThingDef pick = d;
                    opts.Add(new FloatMenuOption(pick.LabelCap.ToString(), () => def = pick));
                }
                Find.WindowStack.Add(new FloatMenu(opts));
            }

            string stats = "PP_BankInVault".Translate().ToString() + ": " + BankUtility.PhysicalCount(def, map)
                         + "    " + "PP_BankClaims".Translate().ToString() + ": " + bank.TotalClaims(def)
                         + "    " + "PP_BankColonyStock".Translate().ToString() + ": " + BankUtility.ColonyStock(map, def);
            Widgets.Label(new Rect(270f, 42f, inRect.width - 270f, 26f), stats);

            float y = 76f;
            if (def == ThingDefOf.Silver)
            {
                Widgets.Label(new Rect(4f, y, inRect.width - 330f, 26f),
                    "PP_ColonyTreasury".Translate(bank.ColonySilver) + "  " + "PP_BankAvailableFunds".Translate(TransactionBudget.Available(null)));
                int cap = (int)Math.Min(TransactionBudget.Available(null), BankUtility.PhysicalCount(def, map));
                int depositCap = Math.Min(BankUtility.ColonyStock(map, def), int.MaxValue - bank.ColonySilver);
                if (Widgets.ButtonText(new Rect(inRect.width - 320f, y, 155f, 26f), "PP_TreasuryDeposit".Translate()))
                    AskAmount(depositCap, n => BankUtility.DepositColonySilver(map, n));
                if (Widgets.ButtonText(new Rect(inRect.width - 160f, y, 150f, 26f), "PP_TreasuryWithdraw".Translate()))
                    AskAmount(cap, n => BankUtility.WithdrawColonySilver(map, n));
                y += 32f;
            }
            Widgets.Label(new Rect(4f, y, 200f, 24f), "<b>" + "PP_BankColonist".Translate() + "</b>");
            Widgets.Label(new Rect(210f, y, 140f, 24f), "<b>" + "PP_BankBalance".Translate() + "</b>");
            Widgets.Label(new Rect(360f, y, 120f, 24f), "<b>" + "PP_BankWallet".Translate() + "</b>");
            y += 26f;

            List<Pawn> pawns = map.mapPawns.FreeColonists;
            Rect outRect = new Rect(0f, y, inRect.width, inRect.height - y);
            float viewW = outRect.width - 16f;
            Rect viewRect = new Rect(0f, 0f, viewW, pawns.Count * RowH);

            Widgets.BeginScrollView(outRect, ref scroll, viewRect);
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                Rect row = new Rect(0f, i * RowH, viewW, RowH);
                if (i % 2 == 0) Widgets.DrawAltRect(row);

                Widgets.Label(new Rect(4f, row.y + 3f, 196f, 24f), pawn.LabelShortCap);
                int balance = bank.Balance(pawn, def);
                string balanceLabel = balance.ToString("N0");
                if (def == ThingDefOf.Silver) balanceLabel += " / " + TransactionBudget.Available(pawn).ToString("N0");
                Rect balanceRect = new Rect(210f, row.y + 3f, 140f, 24f);
                Widgets.Label(balanceRect, balanceLabel);
                if (def == ThingDefOf.Silver) TooltipHandler.TipRegion(balanceRect, "PP_BankFundsHint".Translate());
                int carried = pawn.inventory != null ? pawn.inventory.innerContainer.TotalStackCountOfDef(def) : 0;
                Widgets.Label(new Rect(360f, row.y + 3f, 120f, 24f), carried.ToString("N0"));

                if (Widgets.ButtonText(new Rect(viewW - 160f, row.y + 1f, 150f, RowH - 2f), "PP_BankActions".Translate()))
                    OpenActions(pawn, bank, map);
            }
            Widgets.EndScrollView();
        }

        private void OpenActions(Pawn pawn, GameComponent_Bank bank, Map map)
        {
            int bal = bank.Balance(pawn, def);
            int available = def == ThingDefOf.Silver ? (int)TransactionBudget.Available(pawn) : bal;
            int inv = pawn.inventory != null ? pawn.inventory.innerContainer.TotalStackCountOfDef(def) : 0;
            int outCap = Math.Min(available, BankUtility.PhysicalCount(def, map));
            ThingDef d = def;

            var opts = new List<FloatMenuOption>
            {
                Option("PP_BankFund".Translate(), BankUtility.ColonyStock(map, d), n => BankUtility.FundFromColony(pawn, d, n, map)),
                Option("PP_BankDepositInv".Translate(), inv, n => BankUtility.DepositFromInventory(pawn, d, n, map)),
                Option("PP_BankWithdrawInv".Translate(), outCap, n => BankUtility.WithdrawToInventory(pawn, d, n, map)),
                Option("PP_BankReturn".Translate(), outCap, n => BankUtility.ReturnToColony(pawn, d, n, map))
            };
            if (d == ThingDefOf.Silver)
            {
                opts.Insert(0, Option("PP_TreasuryToPawn".Translate(), (int)Math.Min(TransactionBudget.Available(null), int.MaxValue - bal),
                    n => bank.TryTransferColonyToPawn(pawn, n)));
                opts.Insert(1, Option("PP_PawnToTreasury".Translate(), Math.Min(available, int.MaxValue - bank.ColonySilver),
                    n => bank.TryTransferPawnToColony(pawn, n)));
            }
            foreach (Pawn other in map.mapPawns.FreeColonists)
            {
                if (other == pawn) continue;
                Pawn o = other;
                opts.Add(Option("PP_BankTransferTo".Translate(o.LabelShort), Math.Min(available, int.MaxValue - bank.Balance(o, d)), n => bank.TryTransfer(pawn, o, d, n)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private static void AskAmount(int cap, Action<int> action)
        {
            if (cap < 1)
            {
                Messages.Message("PP_BankUnavailable".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (cap == 1) action(1);
            else Find.WindowStack.Add(new Dialog_Slider("PP_BankAmount".Translate(), 1, cap, n => action(n)));
        }

        /// <summary>Пункт меню: недоступний, якщо cap &lt; 1; інакше питає кількість повзунком.</summary>
        private static FloatMenuOption Option(string label, int cap, Action<int> act)
        {
            if (cap < 1) return new FloatMenuOption(label + " (0)", null);
            return new FloatMenuOption(label + " (max " + cap + ")", () =>
            {
                AskAmount(cap, act);
            });
        }
    }
}
