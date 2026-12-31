using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    /// <summary>Керування однією приватною власністю: назва, власник, тип, колір, гості.</summary>
    public class Window_Property : Window
    {
        private readonly PropertyArea p;
        private Vector2 scroll;
        private long nextWageRefresh;
        private Pawn wageOwner;
        private int cachedOffer;
        private long cachedPayroll;
        private long cachedAvailable;

        private static readonly Color[] Presets =
        {
            new Color(0.62f, 0.50f, 0.78f), new Color(0.45f, 0.70f, 0.85f), new Color(0.50f, 0.78f, 0.60f),
            new Color(0.90f, 0.78f, 0.45f), new Color(0.90f, 0.58f, 0.55f), new Color(0.85f, 0.60f, 0.78f),
            new Color(0.70f, 0.70f, 0.70f),
        };

        public PropertyArea Target => p;

        public override Vector2 InitialSize => new Vector2(480f, 660f);

        public Window_Property(PropertyArea property)
        {
            p = property;
            doCloseX = true;
            draggable = true;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
        }

        public override void PostOpen()
        {
            base.PostOpen();
            PropertyArea.Highlighted = p;
        }

        public override void PostClose()
        {
            base.PostClose();
            if (PropertyArea.Highlighted == p) PropertyArea.Highlighted = null;
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (p.map == null || p.map != Find.CurrentMap ||
                MapComponent_Properties.Of(p.map)?.properties.Contains(p) != true) { Close(); return; }
            float w = inRect.width - 18f;
            float contentHeight = 980f + 48f * Math.Max(1, p.Employees.Count) +
                (p.type == PrivateZoneType.Public ? 105f : 0f);
            Widgets.BeginScrollView(inRect, ref scroll, new Rect(0f, 0f, w, contentHeight));
            float y = 0f;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, y, w, 32f), "PP_PropertyTitle".Translate());
            Text.Font = GameFont.Small;
            y += 38f;

            Widgets.Label(new Rect(0f, y, 90f, 28f), "PP_Name".Translate());
            p.label = Widgets.TextField(new Rect(95f, y, w - 95f, 28f), p.label ?? "");
            y += 34f;

            Widgets.Label(new Rect(0f, y, 90f, 28f), "PP_Owner".Translate());
            string ownerText = p.Owner != null ? p.Owner.LabelShortCap : "PP_NoOwner".Translate().ToString();
            if (Widgets.ButtonText(new Rect(95f, y, w - 95f, 28f), ownerText)) OpenOwnerMenu();
            y += 34f;

            Widgets.Label(new Rect(0f, y, 90f, 28f), "PP_Type".Translate());
            if (Widgets.ButtonText(new Rect(95f, y, w - 95f, 28f), ("PP_Type_" + p.type).Translate().ToString())) OpenTypeMenu();
            y += 40f;

            if (p.type == PrivateZoneType.Public)
            {
                Widgets.CheckboxLabeled(new Rect(0f, y, w, 24f), "PP_AdmissionEnabled".Translate(), ref p.chargeAdmission);
                y += 28f;
                if (p.Owner != null)
                {
                    Widgets.Label(new Rect(0f, y, w, 26f), "PP_AdmissionAuto".Translate(PublicAdmission.Fee(p)));
                    y += 28f;
                }
                else
                {
                    Widgets.Label(new Rect(0f, y, w - 105f, 26f), "PP_AdmissionManual".Translate(p.colonyAdmissionFee));
                    if (Widgets.ButtonText(new Rect(w - 100f, y, 45f, 24f), "-")) p.colonyAdmissionFee = Math.Max(0, p.colonyAdmissionFee - 1);
                    if (Widgets.ButtonText(new Rect(w - 50f, y, 45f, 24f), "+")) p.colonyAdmissionFee = Math.Min(1000, p.colonyAdmissionFee + 1);
                    y += 28f;
                }
                Widgets.Label(new Rect(0f, y, w, 38f), "PP_AdmissionHint".Translate());
                y += 42f;
            }

            // --- колір ---
            for (int i = 0; i < Presets.Length; i++)
            {
                Rect r = new Rect(i * 34f, y, 30f, 30f);
                Widgets.DrawBoxSolid(r, Presets[i]);
                Widgets.DrawHighlightIfMouseover(r);
                if (Widgets.ButtonInvisible(r))
                    p.color = new Color(Presets[i].r, Presets[i].g, Presets[i].b, p.color.a);
            }
            y += 38f;

            Color c = p.color;
            c.r = Slider(ref y, w, "PP_ColorR".Translate(), c.r, 0f, 1f);
            c.g = Slider(ref y, w, "PP_ColorG".Translate(), c.g, 0f, 1f);
            c.b = Slider(ref y, w, "PP_ColorB".Translate(), c.b, 0f, 1f);
            c.a = Slider(ref y, w, "PP_ColorOpacity".Translate(), c.a, 0.03f, 0.5f);
            p.color = c;

            Rect preview = new Rect(0f, y + 2f, w, 24f);
            Widgets.DrawBoxSolid(preview, new Color(0.25f, 0.25f, 0.25f));
            Widgets.DrawBoxSolid(preview, p.color);
            if (Widgets.ButtonText(new Rect(w - 110f, y + 2f, 110f, 24f), "PP_ColorReset".Translate()))
                p.color = PropertyArea.DefaultColor;
            y += 36f;

            // --- гості ---
            Widgets.Label(new Rect(0f, y, w, 24f), "PP_Guests".Translate() + ": " + p.ActivePassCount);
            y += 28f;
            float half = w / 2f - 4f;
            if (Widgets.ButtonText(new Rect(0f, y, half, 28f), "PP_Invite".Translate())) OpenInviteMenu();
            if (Widgets.ButtonText(new Rect(w / 2f + 4f, y, half, 28f), "PP_RevokeAll".Translate())) p.RevokeAll();
            y += 38f;

            // --- працівники (роботодавець сам вирішує, скільки платити за годину й скільки людей тримати) ---
            Widgets.Label(new Rect(0f, y, w, 24f), "<b>" + "PP_Employees".Translate() + "</b>");
            y += 24f;
            Widgets.Label(new Rect(0f, y, w, 24f), "PP_EmployerRating".Translate(EmploymentRelations.EmployerRating(p).ToString("0")));
            y += 26f;
            var shops = StorageRoles.StoresWithRole(p.map, StorageRole.Shop).Select(s => new ShopStore(s)).Where(s => s.Shop == p).ToList();
            if (shops.Count > 0)
            {
                float rating = shops.Average(s => GameComponent_Reputation.Instance?.CustomerRating(s) ?? 50f);
                Widgets.Label(new Rect(0f, y, w, 24f), "PP_CustomerRating".Translate(rating.ToString("0")));
                y += 26f;
            }
            if (EmploymentPolicy.IsBusiness(p))
            {
                var labor = GameComponent_Labor.Instance;
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (now >= nextWageRefresh || wageOwner != p.Owner)
                {
                    wageOwner = p.Owner;
                    cachedOffer = labor?.OfferFor(p) ?? 0;
                    cachedPayroll = EmploymentPolicy.DailyPayroll(EmploymentPolicy.Businesses(), p.Owner);
                    cachedAvailable = BankUtility.Backed(ThingDefOf.Silver) ? TransactionBudget.Available(p.Owner) : 0L;
                    nextWageRefresh = now + System.Diagnostics.Stopwatch.Frequency;
                }
                Widgets.Label(new Rect(0f, y, w, 24f), "PP_WagePolicyQuote".Translate(
                    (labor?.marketWage ?? GameComponent_Labor.BaseWage).ToString("0.0"), cachedOffer));
                y += 26f;
                Widgets.Label(new Rect(0f, y, w, 24f), "PP_WagePolicyBudget".Translate(cachedPayroll,
                    cachedPayroll > 0 ? (cachedAvailable / (double)cachedPayroll).ToString("0.0") : "—"));
                TooltipHandler.TipRegion(new Rect(0f, y, w, 24f), "PP_WagePolicyBudgetTip".Translate());
                y += 26f;
            }
            if (p.Employees.Count == 0)
            {
                Widgets.Label(new Rect(0f, y, w, 24f), "PP_NoEmployees".Translate());
                y += 24f;
            }
            foreach (Contract contract in p.Employees.ToList())
            {
                Widgets.Label(new Rect(0f, y, w - 110f, 24f),
                    (contract.pawn.LabelShortCap + " — " + "PP_WagePerHour".Translate(contract.wagePerHour).ToString()).Truncate(w - 110f));
                if (Widgets.ButtonText(new Rect(w - 105f, y, 105f, 24f), "PP_Fire".Translate()))
                    EmploymentUtility.Fire(p, contract, "PP_EmployeeFiredIdle");
                y += 24f;
                string loyalty = "PP_EmployeeLoyalty".Translate(contract.loyalty.ToString("+0;-0;0")).ToString();
                if (contract.lastWageDelta != 0 && Find.TickManager.TicksGame - contract.lastWageChangeTick < 3 * GenDate.TicksPerDay)
                    loyalty += "  •  " + "PP_WageRecentChange".Translate(contract.lastWageDelta.ToString("+0;-0;0"));
                Widgets.Label(new Rect(0f, y, w, 22f), loyalty.Truncate(w));
                y += 24f;
            }
            Widgets.CheckboxLabeled(new Rect(0f, y, w, 24f), "PP_AutoHire".Translate(), ref p.autoHire);
            y += 26f;
            Widgets.Label(new Rect(0f, y, w - 110f, 24f), "PP_MaxEmployees".Translate().ToString() + ": " + p.maxEmployees);
            if (Widgets.ButtonText(new Rect(w - 100f, y, 45f, 24f), "-")) p.maxEmployees = Mathf.Max(0, p.maxEmployees - 1);
            if (Widgets.ButtonText(new Rect(w - 50f, y, 45f, 24f), "+")) p.maxEmployees = Mathf.Min(EmploymentUtility.MaxEmployeesLimit, p.maxEmployees + 1);
            y += 26f;
            Widgets.Label(new Rect(0f, y, w, 24f),
                "PP_WorkLoad".Translate(Mathf.RoundToInt(p.busyEma * 100f), p.backlogEma.ToString("0.0")));
            y += 32f;

            if (p.type == PrivateZoneType.Workshop && p.Owner != null)
            {
                Widgets.CheckboxLabeled(new Rect(0f, y, w, 24f), "PP_AutoProduction".Translate(), ref p.autoProduction);
                y += 28f;
                Widgets.CheckboxLabeled(new Rect(0f, y, w, 24f), "PP_AutoRawSupply".Translate(), ref p.autoRawSupply);
                y += 28f;
            }
            // --- резиденти ---
            string names = p.Residents.Count > 0
                ? string.Join(", ", p.Residents.Select(r => r.LabelShortCap))
                : "PP_NoResidents".Translate().ToString();
            Widgets.Label(new Rect(0f, y, w, 24f), ("PP_Residents".Translate().ToString() + ": " + names).Truncate(w));
            y += 26f;
            Widgets.CheckboxLabeled(new Rect(0f, y, w, 24f), "PP_AutoResidents".Translate(), ref p.autoResidents);
            y += 32f;

            // --- домалювати клітинки в цю власність ---
            if (Widgets.ButtonText(new Rect(0f, y, half, 28f), "PP_PaintInto".Translate()))
            { Close(); Find.DesignatorManager.Select(new Designator_PaintProperty(p)); }
            if (Widgets.ButtonText(new Rect(w / 2f + 4f, y, half, 28f), "PP_ShrinkProperty".Translate()))
            { Close(); Find.DesignatorManager.Select(new Designator_ErasePropertyCells(p)); }
            y += 38f;

            // --- видалення ---
            if (Widgets.ButtonText(new Rect(0f, y, half, 28f), "PP_DeleteProperty".Translate()))
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "PP_DeleteConfirm".Translate(),
                    () => { MapComponent_Properties.Of(p.map)?.Delete(p); Close(); },
                    true));
            }
            if (Widgets.ButtonText(new Rect(w / 2f + 4f, y, half, 28f), "PP_ColorClose".Translate())) Close();
            Widgets.EndScrollView();
        }

        private static float Slider(ref float y, float width, string label, float value, float min, float max)
        {
            Widgets.Label(new Rect(0f, y, 90f, 24f), label);
            float v = Widgets.HorizontalSlider(new Rect(95f, y + 4f, width - 95f, 20f), value, min, max);
            y += 28f;
            return v;
        }

        private void OpenOwnerMenu()
        {
            var opts = new List<FloatMenuOption>
            {
                new FloatMenuOption("PP_NoOwner".Translate(), () => ConfirmOwner(null))
            };
            foreach (Pawn colonist in p.map.mapPawns.FreeColonists)
            {
                Pawn pawn = colonist;
                opts.Add(new FloatMenuOption(pawn.LabelShortCap, () => ConfirmOwner(pawn)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void ConfirmOwner(Pawn next)
        {
            if (next == p.Owner) return;
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                "PP_AssetTransferConfirm".Translate(), () =>
                {
                    if (MapComponent_Properties.Of(p.map)?.properties.Contains(p) == true)
                        p.SetOwner(next);
                }, true));
        }

        private void OpenTypeMenu()
        {
            var opts = new List<FloatMenuOption>();
            foreach (PrivateZoneType t in Enum.GetValues(typeof(PrivateZoneType)))
            {
                PrivateZoneType type = t;
                opts.Add(new FloatMenuOption(("PP_Type_" + type).Translate(), () => p.SetType(type)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private void OpenInviteMenu()
        {
            var opts = new List<FloatMenuOption>
            {
                new FloatMenuOption("PP_InviteEveryone".Translate(), () =>
                {
                    foreach (Pawn colonist in p.map.mapPawns.FreeColonists) p.Invite(colonist, GenDate.TicksPerDay);
                })
            };
            foreach (Pawn colonist in p.map.mapPawns.FreeColonists)
            {
                if (colonist == p.Owner) continue;
                Pawn pawn = colonist;
                opts.Add(new FloatMenuOption(pawn.LabelShortCap, () => p.Invite(pawn, GenDate.TicksPerDay)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }
    }
}
