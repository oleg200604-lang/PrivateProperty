using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // One entry point for the existing property system, not a second zone registry.
    public sealed class MainTabWindow_Property : MainTabWindow
    {
        private Vector2 scroll;
        private string query = "";
        private Map previousMap;
        public override Vector2 RequestedTabSize => new Vector2(900f, 395f);

        private void StartTool(Designator designator)
        {
            Find.MainTabsRoot.SetCurrentTab(null);
            Find.DesignatorManager.Select(designator);
        }

        private void OpenProperty(PropertyArea area)
        {
            Find.MainTabsRoot.SetCurrentTab(null);
            foreach (Window w in Find.WindowStack.Windows)
                if (w is Window_Property open && open.Target == area) return;
            Find.WindowStack.Add(new Window_Property(area));
        }

        public override void DoWindowContents(Rect rect)
        {
            Map map = Find.CurrentMap;
            var comp = MapComponent_Properties.Of(map);
            if (map == null || comp == null) return;
            if (map != previousMap) { scroll = Vector2.zero; query = ""; previousMap = map; }
            Text.Font = GameFont.Small;
            var tools = new (string key, System.Action action)[]
            {
                ("PP_PaintLabel", () => StartTool(new Designator_PaintProperty())),
                ("PP_ManageLabel", () => StartTool(new Designator_ManageProperty())),
                ("PP_AssetManage", () => StartTool(new Designator_ManageAsset())),
                ("PP_BankOpen", () => OpenBank(map)),
                ("PP_ColonyOrdersLabel", () => { if (!Find.WindowStack.IsOpen<Window_Orders>()) Find.WindowStack.Add(new Window_Orders(null)); })
            };
            float buttonW = (rect.width - 4f * (tools.Length - 1)) / tools.Length;
            for (int i = 0; i < tools.Length; i++)
                if (Widgets.ButtonText(new Rect(i * (buttonW + 4f), 0f, buttonW, 34f), tools[i].key.Translate()))
                    tools[i].action();
            Widgets.CheckboxLabeled(new Rect(0f, 41f, rect.width * 0.44f, 28f),
                "PP_ShowPropertyOverlay".Translate(), ref comp.showPropertyOverlay);
            float searchX = rect.width * 0.48f;
            Widgets.Label(new Rect(searchX, 41f, 90f, 28f), "PP_PropertySearch".Translate());
            query = Widgets.TextField(new Rect(searchX + 90f, 41f, rect.width - searchX - 90f, 28f), query);
            var areas = comp.properties.Where(p => Matches(p.label, query) ||
                Matches(OwnerLabel(p), query) || Matches(("PP_Type_" + p.type).Translate().ToString(), query))
                .OrderBy(p => p.label).ThenBy(p => p.id).ToList();
            float y = 79f;
            if (areas.Count == 0) Widgets.Label(new Rect(0f, y, rect.width, 30f), "PP_PropertyListEmpty".Translate());
            Rect outRect = new Rect(0f, y, rect.width, rect.height - y);
            float w = outRect.width - 18f;
            const float rowH = 38f;
            Widgets.BeginScrollView(outRect, ref scroll, new Rect(0f, 0f, w, areas.Count * rowH));
            for (int i = 0; i < areas.Count; i++)
            {
                var area = areas[i];
                float rowY = i * rowH;
                if (i % 2 == 0) Widgets.DrawAltRect(new Rect(0f, rowY, w, rowH));
                Widgets.DrawBoxSolid(new Rect(3f, rowY + 9f, 16f, 16f), new Color(area.color.r, area.color.g, area.color.b, 1f));
                float infoWidth = w - 260f;
                Widgets.Label(new Rect(25f, rowY + 2f, infoWidth * 0.54f, 32f), (area.label ?? "").Truncate(infoWidth * 0.54f));
                Widgets.Label(new Rect(25f + infoWidth * 0.54f, rowY + 2f, infoWidth * 0.46f, 32f),
                    (OwnerLabel(area) + " / " + ("PP_Type_" + area.type).Translate()).Truncate(infoWidth * 0.46f));
                if (Widgets.ButtonText(new Rect(w - 230f, rowY + 3f, 74f, 30f), "PP_ManageShort".Translate())) OpenProperty(area);
                if (Widgets.ButtonText(new Rect(w - 152f, rowY + 3f, 74f, 30f), "PP_PaintIntoShort".Translate())) StartTool(new Designator_PaintProperty(area));
                if (Widgets.ButtonText(new Rect(w - 74f, rowY + 3f, 74f, 30f), "PP_ShrinkShort".Translate())) StartTool(new Designator_ErasePropertyCells(area));
            }
            Widgets.EndScrollView();
        }

        private static bool Matches(string value, string filter) => string.IsNullOrEmpty(filter) ||
            (value ?? "").IndexOf(filter, System.StringComparison.CurrentCultureIgnoreCase) >= 0;
        private static string OwnerLabel(PropertyArea p) => p.Owner != null ? p.Owner.LabelShortCap.ToString() : "PP_NoOwner".Translate().ToString();
        private static void OpenBank(Map map)
        {
            var vaults = BankUtility.VaultsOn(map);
            if (vaults.Count == 0)
            {
                Messages.Message("PP_NoVault".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (Find.WindowStack.IsOpen<Window_Bank>()) return;
            Find.WindowStack.Add(new Window_Bank(vaults[0]));
        }
    }
}
