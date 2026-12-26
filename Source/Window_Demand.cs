using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    // Compatibility entry point: legacy Orders/Shop links use the same categorized market view.
    public sealed class Window_Demand : Window
    {
        private readonly Map map;
        private readonly EconomyDemandView view;

        public Window_Demand(Map map, string store = null)
        {
            this.map = map;
            view = new EconomyDemandView(store == null ? "" : "S:" + store);
            doCloseX = true; draggable = true; absorbInputAroundWindow = false;
        }
        public override Vector2 InitialSize => new Vector2(1100f, 600f);
        public override void DoWindowContents(Rect rect)
        {
            if (map == null || !Find.Maps.Contains(map) || GameComponent_Market.Instance == null) { Close(); return; }
            Text.Font=GameFont.Medium;
            Widgets.Label(new Rect(0,0,rect.width-220,34),"PP_DemandTitle".Translate());
            Text.Font=GameFont.Small;
            if (Widgets.ButtonText(new Rect(rect.width-210,0,210,32),"PP_ExternalTitle".Translate()))
                Find.WindowStack.Add(new Window_ExternalMarket(map));
            view.Draw(new Rect(0,42,rect.width,rect.height-42),map);
        }
    }
}
