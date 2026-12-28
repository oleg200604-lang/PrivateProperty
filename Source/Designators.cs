using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    public abstract class Designator_PropertyBase : Designator
    {
        protected Designator_PropertyBase()
        {
            useMouseIcon = true;
            icon = PPTextures.Type;
            soundDragSustain = SoundDefOf.Designate_DragStandard;
            soundDragChanged = SoundDefOf.Designate_DragStandard_Changed;
            soundSucceeded = SoundDefOf.Designate_ZoneAdd;
        }

        protected static MapComponent_Properties Comp => MapComponent_Properties.Of(Find.CurrentMap);
    }

    /// <summary>Зафарбувати клітинки (кімнати разом зі стінами й дверима) як приватну власність.</summary>
    public class Designator_PaintProperty : Designator_PropertyBase
    {
        public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.FilledRectangle;

        // null = кожне виділення створює нову власність; інакше домальовуємо в цю.
        private readonly PropertyArea target;

        public Designator_PaintProperty()
        {
            defaultLabel = "PP_PaintLabel".Translate();
            defaultDesc = "PP_PaintDesc".Translate();
        }

        /// <summary>Режим «домалювати в існуючу власність» (відкривається з вікна керування).</summary>
        public Designator_PaintProperty(PropertyArea target) : this()
        {
            this.target = target;
            defaultLabel = "PP_PaintIntoLabel".Translate(target.label);
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c)
        {
            if (!c.InBounds(Find.CurrentMap) || Comp == null ||
                (target != null && !Comp.properties.Contains(target))) return false;
            if (Comp.GetAt(c) != null) return "PP_AlreadyOwned".Translate().ToString();
            return true;
        }

        public override void DesignateSingleCell(IntVec3 c)
        {
            PropertyArea p = Comp?.Paint(new[] { c }, target);
            OpenNewProperty(p);
        }

        public override void DesignateMultiCell(IEnumerable<IntVec3> cells)
        {
            PropertyArea p = Comp?.Paint(cells, target);
            Finalize(p != null);
            OpenNewProperty(p);
        }

        private void OpenNewProperty(PropertyArea p)
        {
            if (p == null || target != null) return;
            Find.DesignatorManager.Deselect();
            Find.WindowStack.Add(new Window_Property(p));
        }
    }

    /// <summary>Прибрати клітинки з приватної власності.</summary>
    public class Designator_ErasePropertyCells : Designator_PropertyBase
    {
        public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.FilledRectangle;

        private readonly PropertyArea target;

        public Designator_ErasePropertyCells()
        {
            defaultLabel = "PP_EraseLabel".Translate();
            defaultDesc = "PP_EraseDesc".Translate();
        }

        public Designator_ErasePropertyCells(PropertyArea target) : this()
        {
            this.target = target;
            defaultLabel = "PP_ShrinkProperty".Translate();
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c)
        {
            if (Find.CurrentMap == null || !c.InBounds(Find.CurrentMap) || Comp == null) return false;
            PropertyArea area = Comp.GetAt(c);
            return area != null && (target == null || area == target);
        }

        public override void DesignateSingleCell(IntVec3 c)
        {
            Comp?.Erase(new[] { c }, target);
        }

        public override void DesignateMultiCell(IEnumerable<IntVec3> cells)
        {
            Comp?.Erase(cells, target);
            Finalize(true);
        }
    }

    /// <summary>Клік по власності відкриває вікно керування (власник, тип, колір, гості).</summary>
    public class Designator_ManageProperty : Designator_PropertyBase
    {
        public Designator_ManageProperty()
        {
            defaultLabel = "PP_ManageLabel".Translate();
            defaultDesc = "PP_ManageDesc".Translate();
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c)
        {
            if (!c.InBounds(Find.CurrentMap)) return false;
            return Comp.GetAt(c) != null ? true : (AcceptanceReport)"PP_NoProperty".Translate().ToString();
        }

        public override void DesignateSingleCell(IntVec3 c)
        {
            PropertyArea p = Comp.GetAt(c);
            if (p == null) return;
            foreach (Window w in Find.WindowStack.Windows)
                if (w is Window_Property open && open.Target == p) return; // уже відкрито
            Find.WindowStack.Add(new Window_Property(p));
        }
    }

    /// <summary>Клік відкриває базу замовлень від імені колонії (від імені магазину: кнопка «Замовлення» у вікні магазину).</summary>
    public class Designator_ColonyOrders : Designator_PropertyBase
    {
        public Designator_ColonyOrders()
        {
            defaultLabel = "PP_ColonyOrdersLabel".Translate();
            defaultDesc = "PP_ColonyOrdersDesc".Translate();
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c)
        {
            return c.InBounds(Find.CurrentMap);
        }

        public override void DesignateSingleCell(IntVec3 c)
        {
            if (!Find.WindowStack.IsOpen<Window_Orders>()) Find.WindowStack.Add(new Window_Orders(null));
        }
    }
    /// <summary>Explicit administrative transfer of a physical thing (whole stack).</summary>
    public class Designator_ManageAsset : Designator_PropertyBase
    {
        public Designator_ManageAsset()
        {
            defaultLabel = "PP_AssetManage".Translate();
            defaultDesc = "PP_AssetManageDesc".Translate();
            icon = PPTextures.Owner;
        }

        private static IEnumerable<Thing> AssetsAt(IntVec3 c)
        {
            Map map = Find.CurrentMap;
            if (map == null || !c.InBounds(map)) yield break;
            foreach (Thing t in map.thingGrid.ThingsListAt(c))
                if (AssetOwnership.Trackable(t) && !BankUtility.IsInVault(t)) yield return t;
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c)
        {
            foreach (Thing t in AssetsAt(c)) return true;
            return false;
        }

        public override void DesignateSingleCell(IntVec3 c)
        {
            GameComponent_Assets.Instance?.EnsureMigrated();
            var items = new List<FloatMenuOption>();
            foreach (Thing t in AssetsAt(c))
            {
                Thing chosen = t;
                Pawn owner = AssetOwnership.OwnerOf(t);
                string ownerLabel = owner != null ? owner.LabelShortCap.ToString() : "PP_AssetColony".Translate().ToString();
                items.Add(new FloatMenuOption(t.LabelCap + " — " + ownerLabel, () => ChooseOwner(chosen)));
            }
            if (items.Count > 0) Find.WindowStack.Add(new FloatMenu(items));
        }

        private static void ChooseOwner(Thing t)
        {
            if (t == null || !t.Spawned || BankUtility.IsInVault(t)) return;
            var opts = new List<FloatMenuOption>();
            opts.Add(new FloatMenuOption("PP_AssetColony".Translate(), () => Transfer(t, null)));
            foreach (Pawn p in t.Map.mapPawns.FreeColonists)
            {
                Pawn chosen = p;
                opts.Add(new FloatMenuOption(p.LabelShortCap, () => Transfer(t, chosen)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private static void Transfer(Thing t, Pawn owner)
        {
            if (t == null || !t.Spawned || BankUtility.IsInVault(t) ||
                (owner != null && !AssetOwnership.ValidOwner(owner))) return;
            AssetOwnership.SetOwner(t, owner);
        }
    }
    // Architect command opens the existing list directly, without selecting a random map cell.
    public sealed class Designator_PropertyList : Designator_PropertyBase
    {
        public Designator_PropertyList()
        {
            defaultLabel = "PP_PropertyListCommand".Translate();
            defaultDesc = "PP_PropertyListCommandDesc".Translate();
        }
        public override void ProcessInput(Event ev)
        {
            Find.DesignatorManager.Deselect();
            if (Find.CurrentMap != null && !Find.WindowStack.IsOpen<Window_PropertyList>())
                Find.WindowStack.Add(new Window_PropertyList());
        }
        public override AcceptanceReport CanDesignateCell(IntVec3 c) => false;
        public override void DesignateSingleCell(IntVec3 c) { }
    }

    // Use existing storage role checks and shop/bank windows; no new storage definitions.
    public sealed class Designator_StorageSettings : Designator_PropertyBase
    {
        public Designator_StorageSettings()
        {
            defaultLabel = "PP_StorageSettings".Translate();
            defaultDesc = "PP_StorageSettingsDesc".Translate();
        }
        private static ISlotGroupParent StoreAt(IntVec3 c)
        {
            Map map = Find.CurrentMap;
            return map != null && c.InBounds(map) ? c.GetSlotGroup(map)?.parent : null;
        }
        public override AcceptanceReport CanDesignateCell(IntVec3 c) => StorageRoles.IsAlive(StoreAt(c));
        public override void DesignateSingleCell(IntVec3 c)
        {
            var store = StoreAt(c);
            if (StorageRoles.IsAlive(store)) StorageRoles.OpenSettings(store);
        }
    }

}
