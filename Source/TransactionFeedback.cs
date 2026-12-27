using System;
using UnityEngine;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    public sealed class PrivatePropertySettings : ModSettings
    {
        public bool transactionNumbers = true;
        public override void ExposeData()
        {
            Scribe_Values.Look(ref transactionNumbers, "transactionNumbers", true);
        }
    }

    public sealed class PrivatePropertyMod : Mod
    {
        internal static PrivatePropertySettings Settings;
        public PrivatePropertyMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<PrivatePropertySettings>();
        }
        public override string SettingsCategory() => "Private Property";
        public override void DoSettingsWindowContents(Rect rect)
        {
            var listing = new Listing_Standard();
            listing.Begin(rect);
            listing.CheckboxLabeled("PP_TransactionNumbers".Translate(), ref Settings.transactionNumbers);
            listing.End();
        }
    }

    // Cosmetic only: no market events, saves, money changes or errors propagated into settlement.
    internal static class TransactionFeedback
    {
        private static bool warned;
        internal static void Emit(Pawn payer, Pawn receiver, int silver)
        {
            if (silver <= 0 || PrivatePropertyMod.Settings?.transactionNumbers == false) return;
            Show(payer, silver, false);
            if (receiver != payer) Show(receiver, silver, true);
        }

        private static void Show(Pawn pawn, int silver, bool income)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map != Find.CurrentMap) return;
            try
            {
                MoteMaker.ThrowText(pawn.DrawPos, pawn.Map,
                    (income ? "+" : "-") + silver + " " + "PP_SilverShort".Translate(),
                    income ? new Color(.45f, 1f, .45f) : new Color(1f, .5f, .42f));
            }
            catch (Exception e)
            {
                if (!warned) { warned = true; Log.Warning("[PrivateProperty] Transaction text unavailable: " + e.GetBaseException().Message); }
            }
        }
    }
}
