using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // Observations of completed cash payments, not another balance or inventory-cost ledger.
    public sealed class BusinessCashRow : IExposable
    {
        public int areaId, ownerId;
        public string name, owner;
        public long retail, wholesale, export, procurement, imports, wages, admission;
        public long Income => retail + wholesale + export + admission;
        public long Expenses => procurement + imports + wages;
        public long Net => Income - Expenses;
        public void Add(BusinessCashRow other)
        {
            retail += other.retail; wholesale += other.wholesale; export += other.export;
            procurement += other.procurement; imports += other.imports; wages += other.wages; admission += other.admission;
        }
        public void ExposeData()
        {
            Scribe_Values.Look(ref areaId, "areaId");
            Scribe_Values.Look(ref ownerId, "ownerId", -1);
            Scribe_Values.Look(ref name, "name");
            Scribe_Values.Look(ref owner, "owner");
            Scribe_Values.Look(ref retail, "retail");
            Scribe_Values.Look(ref admission, "admissionV50", 0L);
            Scribe_Values.Look(ref wholesale, "wholesale");
            Scribe_Values.Look(ref export, "export");
            Scribe_Values.Look(ref procurement, "procurement");
            Scribe_Values.Look(ref imports, "imports");
            Scribe_Values.Look(ref wages, "wages");
        }
    }

    public sealed class CashFlowDay : IExposable
    {
        public long retail, wholesale, exports, imports, privateWages, publicWages, admission;
        public int unpaidPublicHours;
        public List<BusinessCashRow> businesses = new List<BusinessCashRow>();
        public BusinessCashRow Row(PropertyArea area)
        {
            if (area == null) return null;
            int ownerId = area.Owner?.thingIDNumber ?? -1;
            var row = businesses.Find(r => r.areaId == area.id && r.ownerId == ownerId);
            if (row == null)
            {
                row = new BusinessCashRow { areaId = area.id, ownerId = ownerId };
                businesses.Add(row);
            }
            row.name = area.label;
            row.owner = area.Owner?.LabelShortCap.ToString() ?? "PP_AssetColony".Translate().ToString();
            return row;
        }
        public void ExposeData()
        {
            Scribe_Values.Look(ref retail, "retail");
            Scribe_Values.Look(ref admission, "admissionV50", 0L);
            Scribe_Values.Look(ref wholesale, "wholesale");
            Scribe_Values.Look(ref exports, "exports");
            Scribe_Values.Look(ref imports, "imports");
            Scribe_Values.Look(ref privateWages, "privateWages");
            Scribe_Values.Look(ref publicWages, "publicWages");
            Scribe_Values.Look(ref unpaidPublicHours, "unpaidPublicHours");
            Scribe_Collections.Look(ref businesses, "businesses", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (businesses == null) businesses = new List<BusinessCashRow>();
                businesses.RemoveAll(r => r == null);
            }
        }
    }

    public partial class GameComponent_Market
    {
        // History uses the existing 30-day DemandDay lifecycle. No separate economic history.
        private void ObserveCash(Map map, Action<CashFlowDay> record)
        {
            if (map == null || !map.IsPlayerHome) return;
            try
            {
                var day = CurrentDay(map);
                if (day.cashFlow == null) day.cashFlow = new CashFlowDay();
                record(day.cashFlow);
            }
            catch (Exception e) { Log.Warning("[PrivateProperty] Cash-flow observation failed: " + e.GetBaseException().Message); }
        }
        private static PropertyArea ScopeArea(Map map, string scope)
        {
            if (string.IsNullOrEmpty(scope)) return null;
            if (scope.StartsWith("S:"))
            {
                var store = StorageRoles.FindByKey(scope.Substring(2));
                return StorageRoles.MapOf(store) == map ? new ShopStore(store).Shop : null;
            }
            if (scope.StartsWith("W:") && int.TryParse(scope.Substring(2), out int id))
                return MapComponent_Properties.Of(map)?.properties.Find(a => a.id == id);
            return null;
        }
        internal void ObserveAdmissionCash(PropertyArea area, int amount)
        {
            if (area == null || amount <= 0) return;
            ObserveCash(area.map, day =>
            {
                day.admission += amount;
                var row = day.Row(area);
                if (row != null) row.admission += amount;
            });
        }
        internal void ObserveRetailCash(Map map, string store, int amount)
        {
            if (amount <= 0) return;
            ObserveCash(map, day =>
            {
                day.retail += amount;
                var row = day.Row(ScopeArea(map, "S:" + store));
                if (row != null) row.retail += amount;
            });
        }
        internal void ObserveWholesaleCash(Map map, ProductionOrder order, int amount)
        {
            if (order == null || order.internalTransfer || amount <= 0) return;
            ObserveCash(map, day =>
            {
                day.wholesale += amount; // one market payment, two enterprise sides
                var seller = day.Row(order.sourceStoreKey == null ? order.Supplier() : ScopeArea(map, "S:" + order.sourceStoreKey));
                var buyer = day.Row(OrderUtility.BuyerShopArea(order));
                if (seller != null) seller.wholesale += amount;
                if (buyer != null) buyer.procurement += amount;
            });
        }
        internal void ObserveExternalCash(Map map, int amount, bool importing, string scope)
        {
            if (amount <= 0) return;
            ObserveCash(map, day =>
            {
                var row = day.Row(ScopeArea(map, scope));
                if (importing) { day.imports += amount; if (row != null) row.imports += amount; }
                else { day.exports += amount; if (row != null) row.export += amount; }
            });
        }
        internal void ObservePrivateWage(PropertyArea area, int amount)
        {
            if (area == null || amount <= 0) return;
            ObserveCash(area.map, day =>
            {
                day.privateWages += amount;
                var row = day.Row(area);
                if (row != null) row.wages += amount;
            });
        }
        internal void ObserveColonyWage(Map map, int amount, bool paid)
        {
            ObserveCash(map, day =>
            {
                if (paid && amount > 0) day.publicWages += amount;
                else day.unpaidPublicHours++;
            });
        }
    }
}
