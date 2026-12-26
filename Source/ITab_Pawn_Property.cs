using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    /// <summary>Вкладка пішака "Власність": нерухомість і все, що в ній лежить.</summary>
    public class ITab_Pawn_Property : ITab
    {
        private Vector2 scroll;
        private float viewHeight;

        public ITab_Pawn_Property()
        {
            size = new Vector2(460f, 480f);
            labelKey = "PP_TabProperty";
        }

        public override bool IsVisible
        {
            get
            {
                Pawn p = SelPawn;
                return p != null && p.RaceProps.Humanlike && p.Ledger() != null
                       && (p.Faction == Faction.OfPlayer || p.IsPrisonerOfColony || p.IsSlaveOfColony);
            }
        }

        protected override void FillTab()
        {
            Pawn pawn = SelPawn;
            CompPropertyLedger ledger = pawn.Ledger();
            if (ledger == null) return;
            ledger.RefreshIfStale();

            Rect outer = new Rect(0f, 0f, size.x, size.y).ContractedBy(10f);
            Rect view = new Rect(0f, 0f, outer.width - 16f, viewHeight);
            Widgets.BeginScrollView(outer, ref scroll, view);
            float y = 0f;
            float w = view.width;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, y, w, 30f), "PP_TabProperty".Translate());
            Text.Font = GameFont.Small;
            y += 34f;

            PropertyArea home = ResidentUtility.HomeOf(pawn);
            if (home != null)
            {
                Row(ref y, w, "PP_ResidentOf".Translate().ToString(),
                    home.label + (home.Owner != null ? " (" + home.Owner.LabelShort + ")" : ""));
                y += 6f;
            }

            PropertyArea workplace = EmploymentUtility.EmployerAreaOf(pawn);
            if (workplace != null)
            {
                Contract contract = workplace.ContractOf(pawn);
                Row(ref y, w, "PP_EmployeeOf".Translate().ToString(),
                    workplace.label + (contract != null ? " (" + "PP_WagePerHour".Translate(contract.wagePerHour).ToString() + ")" : ""));
                y += 6f;
            }

            BankAccount account = GameComponent_Bank.Instance?.AccountOf(pawn, false);
            if (account != null && account.balances.Count > 0)
            {
                Header(ref y, w, "PP_Bank".Translate());
                foreach (KeyValuePair<ThingDef, int> kv in account.balances.OrderBy(k => k.Key.label))
                    Row(ref y, w, kv.Key.LabelCap.ToString(), kv.Value.ToString("N0"));
                y += 8f;
            }

            Header(ref y, w, "PP_FoodTraceTitle".Translate());
            Widgets.Label(new Rect(4f, y, w - 4f, 72f), FoodShoppingTrace.Describe(pawn));
            y += 78f;

            if (!ledger.OwnsAnything)
            {
                GUI.color = Color.gray;
                Widgets.Label(new Rect(0f, y, w, 40f), "PP_OwnsNothing".Translate());
                GUI.color = Color.white;
                y += 44f;
            }
            else
            {
                Row(ref y, w, "PP_TotalWealth".Translate(), ledger.wealth.ToString("F0"));
                Row(ref y, w, "PP_PropertiesCount".Translate(), ledger.propertyCount.ToString());
                Row(ref y, w, "PP_CellsCount".Translate(), ledger.cellCount.ToString());
                Row(ref y, w, "PP_BuildingsCount".Translate(), ledger.buildingCount.ToString());
                y += 8f;

                Header(ref y, w, "PP_RealEstate".Translate());
                foreach (PropertyArea a in CompPropertyLedger.PropertiesOf(pawn))
                {
                    Rect r = new Rect(0f, y, w, 24f);
                    if (Mouse.IsOver(r)) Widgets.DrawHighlight(r);
                    Widgets.Label(new Rect(r.x + 4f, r.y, r.width * 0.55f, 24f), a.label);
                    Widgets.Label(new Rect(r.x + r.width * 0.55f, r.y, r.width * 0.45f - 4f, 24f),
                        ("PP_Type_" + a.type).Translate() + " · " + a.cells.Count);
                    if (Widgets.ButtonInvisible(r) && a.map == Find.CurrentMap && a.cells.Count > 0)
                        CameraJumper.TryJump(a.cells[0], a.map);
                    y += 24f;
                }
                y += 8f;

                DrawHouses(ref y, w, ledger);

                Header(ref y, w, "PP_Resources".Translate());
                if (ledger.resources.Count == 0)
                {
                    GUI.color = Color.gray;
                    Widgets.Label(new Rect(4f, y, w, 24f), "PP_Empty".Translate());
                    GUI.color = Color.white;
                    y += 24f;
                }
                foreach (var kv in ledger.resources.OrderByDescending(k => k.Value))
                    DefRow(ref y, w, kv.Key, kv.Value);
                y += 8f;

                Header(ref y, w, "PP_Buildings".Translate());
                if (ledger.buildings.Count == 0)
                {
                    GUI.color = Color.gray;
                    Widgets.Label(new Rect(4f, y, w, 24f), "PP_Empty".Translate());
                    GUI.color = Color.white;
                    y += 24f;
                }
                foreach (var kv in ledger.buildings.OrderByDescending(k => k.Value))
                    DefRow(ref y, w, kv.Key, kv.Value);
            }

            viewHeight = y + 10f;
            Widgets.EndScrollView();
        }

        private static void DrawHouses(ref float y, float w, CompPropertyLedger ledger)
        {
            if (ledger.houses.Count == 0) return;

            Header(ref y, w, "PP_House".Translate());
            foreach (HouseEntry house in ledger.houses)
            {
                // Підсумок: скільки кімнат кожного виду (враховуються лише ті, що мають ранг >= 1).
                var parts = new List<string>();
                foreach (RoomCategory cat in System.Enum.GetValues(typeof(RoomCategory)))
                {
                    int n = house.rooms.Count(r => r.category == cat && r.rank >= 1);
                    if (n > 0) parts.Add(CategoryLabel(cat) + " ×" + n);
                }
                string summary = parts.Count > 0 ? string.Join(" · ", parts) : "PP_Empty".Translate().ToString();
                Row(ref y, w, house.area.label, summary);

                foreach (RoomEntry room in house.rooms)
                {
                    Rect r = new Rect(16f, y, w - 16f, 22f);
                    if (Mouse.IsOver(r)) Widgets.DrawHighlight(r);
                    string text = CategoryLabel(room.category) + " — " + ("PP_RoomRank" + room.rank).Translate().ToString()
                                  + " (" + room.score.ToString("F0") + ")";
                    if (room.rank == 0) { GUI.color = Color.gray; text += " · " + "PP_RoomNotCounted".Translate().ToString(); }
                    else if (room.surplus) text += " · " + "PP_Surplus".Translate().ToString() + " +" + room.rank;
                    Widgets.Label(r, text);
                    GUI.color = Color.white;
                    if (Widgets.ButtonInvisible(r) && house.area.map == Find.CurrentMap)
                        CameraJumper.TryJump(room.anyCell, house.area.map);
                    y += 22f;
                }
                y += 4f;
            }

            Rect lr = new Rect(0f, y, w, 24f);
            Row(ref y, w, "PP_Luxury".Translate().ToString(), "+" + ledger.luxuryPoints);
            TooltipHandler.TipRegion(lr, "PP_LuxuryHint".Translate());
            y += 8f;
        }

        private static string CategoryLabel(RoomCategory cat)
        {
            switch (cat)
            {
                case RoomCategory.Bedroom: return "PP_RoomBedroom".Translate().ToString();
                case RoomCategory.Dining: return "PP_RoomDining".Translate().ToString();
                default: return "PP_RoomOther".Translate().ToString();
            }
        }

        private static void Header(ref float y, float w, string text)
        {
            Widgets.Label(new Rect(0f, y, w, 24f), "<b>" + text + "</b>");
            y += 24f;
            Widgets.DrawLineHorizontal(0f, y, w);
            y += 4f;
        }

        private static void Row(ref float y, float w, string label, string value)
        {
            Widgets.Label(new Rect(4f, y, w * 0.6f, 24f), label);
            Text.Anchor = TextAnchor.UpperRight;
            Widgets.Label(new Rect(w * 0.6f, y, w * 0.4f - 4f, 24f), value);
            Text.Anchor = TextAnchor.UpperLeft;
            y += 24f;
        }

        private static void DefRow(ref float y, float w, ThingDef def, int count)
        {
            Rect r = new Rect(0f, y, w, 26f);
            if (Mouse.IsOver(r)) Widgets.DrawHighlight(r);
            Widgets.ThingIcon(new Rect(4f, y + 1f, 24f, 24f), def);
            Widgets.Label(new Rect(34f, y + 2f, w * 0.65f, 24f), def.LabelCap);
            Text.Anchor = TextAnchor.UpperRight;
            Widgets.Label(new Rect(w * 0.65f, y + 2f, w * 0.35f - 4f, 24f), "x" + count);
            Text.Anchor = TextAnchor.UpperLeft;
            if (Widgets.ButtonInvisible(r)) Find.WindowStack.Add(new Dialog_InfoCard(def));
            y += 26f;
        }
    }
}
