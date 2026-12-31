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
    internal sealed class Window_OutputOwnership : Window
    {
        private readonly Building_WorkTable bench;
        private Vector2 scroll;
        private const float Row = 42f;

        public Window_OutputOwnership(Building_WorkTable bench)
        {
            this.bench = bench;
            doCloseX = true;
            draggable = true;
            closeOnClickedOutside = true;
        }

        public override Vector2 InitialSize => new Vector2(740f, 520f);

        private static string Label(OutputOwnerMode mode, Pawn pawn, Pawn benchOwner)
        {
            switch (mode)
            {
                case OutputOwnerMode.Workbench:
                    return "PP_OutputWorkbench".Translate(benchOwner?.LabelShort.ToString() ??
                        "PP_AssetColony".Translate().ToString()).ToString();
                case OutputOwnerMode.Colony: return "PP_OutputColony".Translate().ToString();
                case OutputOwnerMode.Worker: return "PP_OutputWorker".Translate().ToString();
                case OutputOwnerMode.Colonist: return OutputOwnership.RecipientValid(pawn)
                    ? "PP_OutputColonistLabel".Translate(pawn.LabelShort).ToString()
                    : "PP_OutputRecipientUnavailable".Translate().ToString();
                case OutputOwnerMode.Inherit: return "PP_OutputInherit".Translate().ToString();
                default: return "PP_OutputWorkbench".Translate(benchOwner?.LabelShort.ToString() ??
                    "PP_AssetColony".Translate().ToString()).ToString();
            }
        }

        private void Choose(Bill bill)
        {
            if (!OutputOwnership.Configurable(bench)) return;
            if (bill != null && (!OutputOwnership.HasBill(bench, bill) ||
                OutputOwnership.ContractLocked(bench, bill, bill.recipe))) return;
            Pawn owner = AssetOwnership.OwnerOf(bench);
            Action<OutputOwnerMode, Pawn> set = (mode, pawn) =>
            {
                if (bill == null) OutputOwnership.SetBench(bench, mode, pawn);
                else OutputOwnership.SetBill(bench, bill, mode, pawn);
            };
            var choices = new List<FloatMenuOption>();
            if (bill != null)
                choices.Add(new FloatMenuOption(Label(OutputOwnerMode.Inherit, null, owner),
                    () => set(OutputOwnerMode.Inherit, null)));
            foreach (var mode in new[] { OutputOwnerMode.Workbench, OutputOwnerMode.Colony, OutputOwnerMode.Worker })
            {
                var pick = mode;
                choices.Add(new FloatMenuOption(Label(pick, null, owner), () => set(pick, null)));
            }
            choices.Add(new FloatMenuOption("PP_OutputChooseColonist".Translate(), () =>
            {
                if (!OutputOwnership.Configurable(bench)) return;
                var pawns = bench.Map.mapPawns.FreeColonists.Where(OutputOwnership.RecipientValid)
                    .OrderBy(p => p.LabelShort.ToString()).ToList();
                var options = pawns.Select(p => new FloatMenuOption(p.LabelShortCap,
                    () => set(OutputOwnerMode.Colonist, p))).ToList();
                if (options.Count == 0) options.Add(new FloatMenuOption("PP_OutputNoColonists".Translate(), null));
                Find.WindowStack.Add(new FloatMenu(options));
            }));
            Find.WindowStack.Add(new FloatMenu(choices));
        }

        public override void DoWindowContents(Rect r)
        {
            if (!OutputOwnership.Configurable(bench)) { Close(); return; }
            Pawn owner = AssetOwnership.OwnerOf(bench);
            float left = r.width * .41f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, 0, r.width, 34), "PP_OutputTitle".Translate(bench.LabelCap));
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0, 42, left - 12, 32), "PP_OutputDefault".Translate());
            if (Widgets.ButtonText(new Rect(left, 40, r.width - left, 32),
                Label(OutputOwnership.BenchMode(bench), OutputOwnership.BenchRecipient(bench), owner)))
                Choose(null);
            Widgets.Label(new Rect(0, 82, r.width, 52), "PP_OutputStorageHint".Translate());
            Widgets.Label(new Rect(0, 142, left, 28), "PP_OutputBill".Translate());
            Widgets.Label(new Rect(left, 142, r.width - left, 28), "PP_OutputBillOwner".Translate());
            List<Bill> bills = bench.BillStack?.Bills.ToList() ?? new List<Bill>();
            if (bills.Count == 0)
            {
                Widgets.Label(new Rect(0, 176, r.width, 30), "PP_OutputNoBills".Translate());
                return;
            }
            Rect viewport = new Rect(0, 174, r.width, Math.Max(0, r.height - 174));
            float width = r.width - 18;
            Rect content = new Rect(0, 0, width, bills.Count * Row);
            Widgets.BeginScrollView(viewport, ref scroll, content);
            for (int i = 0; i < bills.Count; i++)
            {
                Bill bill = bills[i];
                float y = i * Row;
                if (i % 2 == 0) Widgets.DrawAltRect(new Rect(0, y, width, Row));
                string recipe = (i + 1) + ". " + bill.recipe.LabelCap;
                Rect title = new Rect(4, y + 6, left - 12, 30);
                Widgets.Label(title, recipe.Truncate(left - 12));
                TooltipHandler.TipRegion(title, recipe);
                var rect = new Rect(left, y + 4, width - left, 32);
                if (OutputOwnership.ContractLocked(bench, bill, bill.recipe))
                {
                    Widgets.Label(rect, "PP_OutputContractLocked".Translate(owner?.LabelShort.ToString() ?? ""));
                    TooltipHandler.TipRegion(rect, "PP_OutputContractTip".Translate());
                    continue;
                }
                var entry = OutputOwnership.OverrideFor(bench, bill);
                string text = entry == null
                    ? "PP_OutputInheritedLabel".Translate(Label(OutputOwnership.BenchMode(bench),
                        OutputOwnership.BenchRecipient(bench), owner)).ToString()
                    : Label(entry.mode, entry.recipient, owner);
                if (Widgets.ButtonText(rect, text)) Choose(bill);
            }
            Widgets.EndScrollView();
        }
    }

    // Add one native command without rewriting/transpiling the vanilla bill UI.
    [HarmonyPatch]
    public static class Patch_WorktableOutputGizmos
    {
        private static MethodBase FindTarget() => AccessTools.Method(typeof(Building_WorkTable), "GetGizmos");
        [HarmonyPrepare]
        public static bool Prepare()
        {
            if (FindTarget() != null) return true;
            Log.Warning("[PrivateProperty] Worktable GetGizmos not found: output settings UI unavailable.");
            return false;
        }
        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => FindTarget();
        public static void Postfix(object __instance, ref IEnumerable<Gizmo> __result)
        {
            if (!(__instance is Building_WorkTable bench) || !OutputOwnership.Configurable(bench)) return;
            __result = (__result ?? Enumerable.Empty<Gizmo>()).Concat(new Gizmo[]
            {
                new Command_Action
                {
                    defaultLabel = "PP_OutputGizmo".Translate(),
                    defaultDesc = "PP_OutputGizmoDesc".Translate(),
                    icon = PPTextures.Owner,
                    action = () =>
                    {
                        if (OutputOwnership.Configurable(bench) && !Find.WindowStack.IsOpen<Window_OutputOwnership>())
                            Find.WindowStack.Add(new Window_OutputOwnership(bench));
                    }
                }
            });
        }
    }
}
