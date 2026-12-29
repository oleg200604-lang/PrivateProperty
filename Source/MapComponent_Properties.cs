using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    public class MapComponent_Properties : MapComponent
    {
        public List<PropertyArea> properties = new List<PropertyArea>();
        private PropertyArea[] grid;
        private int nextId = 1;
        // Presentation only; not serialized, and never affects property access.
        public bool showPropertyOverlay;


        public MapComponent_Properties(Map map) : base(map) { }

        public static MapComponent_Properties Of(Map map)
        {
            return map?.GetComponent<MapComponent_Properties>();
        }

        private void EnsureGrid()
        {
            if (grid != null) return;
            grid = new PropertyArea[map.cellIndices.NumGridCells];
            foreach (PropertyArea p in properties)
                foreach (IntVec3 c in p.cells)
                    if (c.InBounds(map)) grid[map.cellIndices.CellToIndex(c)] = p;
        }

        public PropertyArea GetAt(IntVec3 c)
        {
            if (properties.Count == 0 || !c.InBounds(map)) return null;
            EnsureGrid();
            return grid[map.cellIndices.CellToIndex(c)];
        }

        /// <summary>
        /// Додає вільні клітинки. Якщо target заданий (і існує) — у нього, інакше створює НОВУ власність:
        /// сусідні будинки стіна в стіну не зливаються й можуть мати різних власників.
        /// </summary>
        public PropertyArea Paint(IEnumerable<IntVec3> cells, PropertyArea target = null)
        {
            EnsureGrid();
            List<IntVec3> free = cells.Where(c => c.InBounds(map) && GetAt(c) == null).Distinct().ToList();
            if (free.Count == 0) return null;

            if (target != null && !properties.Contains(target)) return null;
            GameComponent_Assets.Instance?.EnsureMigrated();
            if (target == null)
            {
                target = new PropertyArea
                {
                    map = map,
                    id = nextId,
                    label = "PP_PrivateZoneLabel".Translate().ToString() + " " + nextId
                };
                nextId++;
                properties.Add(target);
            }
            foreach (IntVec3 c in free)
            {
                target.cells.Add(c);
                grid[map.cellIndices.CellToIndex(c)] = target;
            }
            if (target.Owner != null)
                foreach (IntVec3 c in free)
                    foreach (Thing t in map.thingGrid.ThingsListAt(c))
                        if (t.Position == c && AssetOwnership.Trackable(t) && !BankUtility.IsInVault(t) && AssetOwnership.OwnerOf(t) == null)
                            AssetOwnership.SetOwner(t, target.Owner);
            target.MarkCellsDirty();
            LedgerUtility.Invalidate(target.Owner);
            map.reachability.ClearCache();
            return target;
        }

        public void Erase(IEnumerable<IntVec3> cells, PropertyArea target = null)
        {
            EnsureGrid();
            var byProperty = new Dictionary<PropertyArea, HashSet<IntVec3>>();
            foreach (IntVec3 c in cells)
            {
                PropertyArea p = GetAt(c);
                if (p == null || (target != null && p != target)) continue;
                if (!byProperty.TryGetValue(p, out HashSet<IntVec3> set))
                    byProperty[p] = set = new HashSet<IntVec3>();
                set.Add(c);
            }
            foreach (var kv in byProperty)
            {
                PropertyArea p = kv.Key;
                GameComponent_Assets.Instance?.EnsureMigrated();
                OrderUtility.CancelForArea(p);
                foreach (Thing t in AssetOwnership.InArea(p).ToList()) AssetOwnership.Remember(t);
                foreach (Pawn resident in p.Residents.ToList())
                {
                    Building_Bed bed = resident?.ownership?.OwnedBed;
                    if (bed != null && kv.Value.Contains(bed.Position)) p.RemoveResident(resident);
                }
                p.cells.RemoveAll(kv.Value.Contains);
                LedgerUtility.Invalidate(p.Owner);
                foreach (IntVec3 c in kv.Value) grid[map.cellIndices.CellToIndex(c)] = null;
                p.MarkCellsDirty();
                if (p.cells.Count == 0) Remove(p);
            }
            map.reachability.ClearCache();
        }

        public void Delete(PropertyArea p)
        {
            if (p == null || !properties.Contains(p)) return;
            Erase(p.cells.ToList());
            Remove(p); // на випадок, якщо власність уже була порожня
        }

        private void Remove(PropertyArea p)
        {
            if (!properties.Remove(p)) return;
            if (PropertyArea.Highlighted == p) PropertyArea.Highlighted = null;
            EmploymentUtility.EndAll(p);
            p.Dispose();
            LedgerUtility.Invalidate(p.Owner);
        }

        public override void MapComponentUpdate()
        {
            base.MapComponentUpdate();
            if (properties.Count == 0 || map != Find.CurrentMap) return;
            bool editing = Find.DesignatorManager.SelectedDesignator is Designator_PropertyBase;
            if (editing || showPropertyOverlay)
            {
                foreach (PropertyArea p in properties)
                    p.Draw(true);
            }
            else
            {
                // A single property is visible only while its management window is open.
                PropertyArea selected = PropertyArea.Highlighted;
                if (selected != null && selected.map == map && properties.Contains(selected))
                    selected.Draw(true);
            }
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref properties, "properties", LookMode.Deep);
            Scribe_Values.Look(ref nextId, "nextId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (properties == null) properties = new List<PropertyArea>();
                properties.RemoveAll(p => p == null);
                var used = new HashSet<IntVec3>();
                var ids = new HashSet<int>();
                nextId = System.Math.Max(nextId, properties.Count == 0 ? 1 : properties.Max(p => p.id) + 1);
                foreach (PropertyArea p in properties)
                {
                    p.map = map;
                    if (p.id <= 0 || !ids.Add(p.id)) { p.id = nextId++; ids.Add(p.id); }
                    p.cells = p.cells.Where(c => c.InBounds(map) && used.Add(c)).ToList();
                    p.MarkCellsDirty();
                }
                properties.RemoveAll(p => p.cells.Count == 0);
                grid = null;
            }
        }
    }
}
