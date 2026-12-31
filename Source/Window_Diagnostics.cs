using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace PrivateProperty
{
    internal sealed class FoodPreviewMetrics
    {
        public int calls;
        public double milliseconds;
        public bool basicFoodFirst, criticalHunger;
        public float basicNutrition, basicReserve;
    }

    public partial class GameComponent_Market
    {
        internal sealed class SampleStatus
        {
            public int tick;
            public double milliseconds;
            public string error;
            public FoodPreviewMetrics food;
        }
        // Per-game, nonpersistent sample status including the current food priority.
        private readonly Dictionary<int, SampleStatus> sampleStatus = new Dictionary<int, SampleStatus>();
        internal string ProcurementError { get; private set; }
        internal SampleStatus StatusFor(Map map) =>
            map != null && sampleStatus.TryGetValue(map.uniqueID, out var status) ? status : null;
        private void RecordSample(Map map, int tick, double milliseconds, string error, FoodPreviewMetrics food)
        {
            sampleStatus[map.uniqueID] = new SampleStatus { tick = tick, milliseconds = milliseconds, error = error, food = food };
        }
    }

    // Read-only snapshot for test reports. A registered hook is not proof of correct runtime behavior.
    internal sealed class Window_Diagnostics : Window
    {
        private readonly Map map;
        private Vector2 scroll;
        private string report;
        public Window_Diagnostics(Map map)
        {
            this.map = map;
            doCloseX = true; draggable = true;
            Refresh();
        }
        public override Vector2 InitialSize => new Vector2(700f, 550f);
        private void Refresh()
        {
            var lines = new List<string>();
            var bank = GameComponent_Bank.Instance;
            var market = GameComponent_Market.Instance;
            var sample = market?.StatusFor(map);
            lines.Add("PrivateProperty v53");
            lines.Add("PP_DiagnosticsScope".Translate(map?.uniqueID ?? -1, Find.TickManager.TicksGame));
            lines.Add("PP_DiagnosticsBank".Translate(BankUtility.AllVaults().Count,
                BankUtility.PhysicalCount(ThingDefOf.Silver), bank?.TotalClaims(ThingDefOf.Silver) ?? 0L,
                (BankUtility.Backed(ThingDefOf.Silver) ? "PP_DiagnosticsOK" : "PP_DiagnosticsCheck").Translate()));
            lines.Add("PP_DiagnosticsCounts".Translate(map == null ? 0 : map.mapPawns.FreeColonists.Count(),
                MapComponent_Properties.Of(map)?.properties.Count ?? 0,
                StorageRoles.ShopStores(map).Count, GameComponent_Orders.Instance?.Orders.Count(AutoProduction.Active) ?? 0));
            lines.Add(sample == null ? "PP_DiagnosticsNoSample".Translate().ToString() :
                "PP_DiagnosticsSample".Translate(sample.tick, sample.milliseconds.ToString("0.0"),
                    sample.error ?? "PP_DiagnosticsOK".Translate().ToString()).ToString());
            if (sample?.food != null)
            {
                lines.Add("PP_DiagnosticsFoodTiming".Translate(sample.food.calls, sample.food.milliseconds.ToString("0.0")));
                lines.Add("PP_DiagnosticsBasicFood".Translate(
                    (sample.food.basicFoodFirst ? "PP_FoodBaseFirst" : "PP_FoodPreferencesMode").Translate(),
                    sample.food.basicNutrition.ToString("0.0"), sample.food.basicReserve.ToString("0.0")));
            }
            if (market?.ProcurementError != null) lines.Add("PP_DiagnosticsProcurement".Translate(market.ProcurementError));
            lines.Add("");
            var orderComponent = GameComponent_Orders.Instance;
            if (map != null && orderComponent != null && orderComponent.InputScans.TryGetValue(map.uniqueID, out var inputScan))
            {
                lines.Add("PP_InputLiveSummary".Translate(inputScan.tick, inputScan.contracts, inputScan.shortages, inputScan.created));
                lines.AddRange(inputScan.lines);
                lines.Add("");
            }
            if (map != null)
            {
                lines.Add("PP_FarmDiagnosticsTitle".Translate());
                foreach (var area in MapComponent_Properties.Of(map)?.properties ?? new List<PropertyArea>())
                {
                    try
                    {
                        string farm = RawSupply.DescribeFarm(area);
                        if (farm != null) lines.Add(farm);
                    }
                    catch (Exception e) { lines.Add(area.label + ": " + e.GetBaseException().Message); }
                }
                lines.Add("");
                lines.Add("PP_HireTitle".Translate());
                var plans = new Dictionary<PropertyArea, RecruitmentPlan>();
                foreach (var area in EmploymentPolicy.Businesses().Where(a => a.map == map))
                {
                    try { plans[area] = RecruitmentPlan.Build(area); }
                    catch (Exception e) { lines.Add(area.label + ": " + e.GetBaseException().Message); }
                }
                var busyOwners = new HashSet<Pawn>(plans.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key.Owner));
                foreach (var kv in plans)
                {
                    try { lines.Add(EmploymentUtility.RecruitmentStatus(kv.Key, kv.Value, busyOwners)); }
                    catch (Exception e) { lines.Add(kv.Key.label + ": " + e.GetBaseException().Message); }
                }
                foreach (var area in (MapComponent_Properties.Of(map)?.properties ?? new List<PropertyArea>()).Where(PublicAdmission.Venue))
                    lines.Add(PublicAdmission.Describe(area));
                lines.Add("");
            }
            lines.Add("PP_DiagnosticsHooks".Translate());
            Type[] expected = {
                typeof(Patch_IsForbidden_Thing), typeof(Patch_InAllowedArea), typeof(Patch_IsGoodStoreCell),
                typeof(Patch_DoorPawnCanOpen), typeof(Patch_AssetSplit), typeof(Patch_AssetCanStack),
                typeof(Patch_AssetAbsorb), typeof(Patch_AssetSpawn), typeof(Patch_AssetDespawn), typeof(Patch_AssetRecipe), typeof(Patch_WorktableOutputGizmos),
                typeof(Patch_RecipeFinishToil), typeof(Patch_RecipeEarlyProduct), typeof(Patch_RecipePostProcessProduct),
                typeof(Patch_GetFood_PreferShop), typeof(Patch_OptimizeApparel_Shopping), typeof(Patch_JobGiver_Work_PreferEmployer),
                typeof(Patch_Demand_Ingested), typeof(Patch_Demand_RecipeConsumption), typeof(Patch_Demand_Construction),
                typeof(ProductionIngredients), typeof(Patch_ProductionBillJob), typeof(Patch_RawDriver), typeof(Patch_RawProduct), typeof(RawSow), typeof(Patch_RawHasCell), typeof(Patch_RawJobCell),
                typeof(Patch_RawHasThing), typeof(Patch_RawJobThing), typeof(Patch_RawImmediateFailure),
                typeof(Patch_PublicAdmissionPosition), typeof(Patch_PublicAdmissionStep)
            };
            try
            {
                var installed = new HashSet<Type>();
                foreach (var original in Harmony.GetAllPatchedMethods())
                {
                    var patches = Harmony.GetPatchInfo(original);
                    if (patches == null) continue;
                    foreach (var patch in patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers))
                        if (patch.owner == "you.privateproperty" && patch.PatchMethod?.DeclaringType != null)
                            installed.Add(patch.PatchMethod.DeclaringType);
                }
                foreach (Type t in expected)
                    lines.Add((installed.Contains(t) ? "PP_DiagnosticsOK" : "PP_DiagnosticsCheck").Translate() + "  " + t.Name);
            }
            catch (Exception e) { lines.Add("PP_DiagnosticsInspectionFailed".Translate(e.GetBaseException().Message)); }
            lines.Add("");
            lines.Add("PP_RecipeOutputTitle".Translate());
            var recipeTrace = GameComponent_Assets.Instance?.RecipeTrace(map).ToList();
            if (recipeTrace == null || recipeTrace.Count == 0) lines.Add("PP_RecipeOutputNoTrace".Translate());
            else lines.AddRange(recipeTrace);
            lines.Add("");
            lines.Add("PP_DiagnosticsPawnWorkTitle".Translate());
            if (map != null)
                foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned.OrderBy(p => p.thingIDNumber))
                    {
                        lines.AddRange(WorkDecisionTrace.Describe(pawn));
                        string raw = RawWorkSafety.Describe(pawn);
                        if (raw != null) lines.Add(raw);
                    }
            lines.Add("");
            lines.Add("PP_OrdersTitle".Translate());
            foreach (var o in (GameComponent_Orders.Instance?.Orders ?? new List<ProductionOrder>()).Where(o =>
                AutoProduction.Active(o) && StorageRoles.MapOf(StorageRoles.FindByKey(o.destKey)) == map).OrderBy(o => o.id))
            {
                string reason = o.planningReason.NullOrEmpty() ? ("PP_OrderStatus" + o.status).Translate().ToString() : o.planningReason.Translate().ToString();
                lines.Add("#" + o.id + " " + o.def.LabelCap + " " + o.Arrived + "/" + o.quantity + " (+" + o.ready + ") — " + reason);
                // An order that has not been accepted is blocked in planning, before any delivery.
                if (!o.planningDetail.NullOrEmpty()) lines.Add("  " + o.planningDetail);
                if (o.status != OrderStatus.Accepted)
                {
                    lines.Add("PP_DiagnosticsOpenBudget".Translate(TransactionBudget.Available(o.buyerPawn, o), o.offerPerUnit, o.maxPerUnit));
                    continue;
                }
                lines.Add("PP_DeliveryProgress".Translate(o.Arrived, o.delivered, o.quantity));
                if (!o.deliveryReason.NullOrEmpty())
                    lines.Add(o.deliveryReason.Translate() + " — " + (o.deliveryCarrier ?? "") + " @ " + o.deliveryAttemptTick);
                string seller = OrderUtility.Seller(o)?.LabelShort.ToString() ?? "PP_OrderColony".Translate().ToString();
                long stock = OrderUtility.SourceThings(o).Where(t => OrderUtility.AcceptsActual(o, t)).Sum(t => (long)t.stackCount);
                int carriers = map.mapPawns.FreeColonistsSpawned.Count(p => OrderUtility.CanCarryFor(p, o));
                lines.Add("PP_DiagnosticsOrderStock".Translate(seller, stock, o.ready, carriers, TransactionBudget.Available(o.buyerPawn, o)));
                foreach (var area in OrderUtility.Enterprises().Where(a => a.map == map))
                {
                    long offered = OrderUtility.ExportStock(area, o.def);
                    long owned = AssetOwnership.InArea(area).Where(t => t.def == o.def && AssetOwnership.OwnerOf(t) == area.Owner)
                        .Sum(t => (long)t.stackCount);
                    if (owned > 0 || offered > 0)
                        lines.Add("PP_DiagnosticsSupplierStock".Translate(area.Owner.LabelShort, area.label, owned, offered));
                }
                if (!o.rawProduction && !o.stockOnly)
                {
                    if (ProductionRecovery.Manufacturing(o))
                        lines.Add("PP_DiagnosticsProductionRecovery".Translate(o.Remaining, o.ready,
                            ProductionRecovery.PendingOutput(o), o.rearmCount, o.lastRearmTick));
                    if (ProductionRecovery.Manufacturing(o))
                    {
                        var tagged = ProductionRouting.TaggedOnMap(o).ToList();
                        long inExport = tagged.Where(t => ProductionRouting.IsExport(o, t.Position, map, t)).Sum(t => (long)t.stackCount);
                        long outside = tagged.Sum(t => (long)t.stackCount) - inExport;
                        long publicStock = map.listerThings.ThingsOfDef(o.def).Where(t => t.Spawned &&
                            AssetOwnership.OwnerOf(t) == null).Sum(t => (long)t.stackCount);
                        lines.Add("PP_DiagnosticsOutputRouting".Translate(o.producedOutputUnits, o.lastOutputTick, inExport, outside, publicStock));
                    }
                    var bills = ProductionWorkforce.ContractBills(o).ToList();
                    if (bills.Count == 0 && o.ready == 0)
                        lines.Add("  " + "PP_WorkforceMissingBill".Translate());
                    foreach (var b in bills)
                    {
                        bool ok = ProductionWorkforce.CanMake(o.Supplier(), b.bench, b.bill.recipe, out string why);
                        lines.Add("PP_DiagnosticsBill".Translate(b.bench.LabelCap, b.bill.recipe.LabelCap,
                            b.bill.repeatCount, ok ? "PP_WorkforceQualified".Translate().ToString() : why));
                        if (b.bill.suspended) lines.Add("  " + "PP_DiagnosticsBillSuspended".Translate());
                    }
                }
                if (o.ready == 0 || o.rawProduction)
                    AddPhysicalStock(lines, o);
            }
            lines.Add("");
            lines.Add("PP_DiagnosticsFoodPlans".Translate());
            var orders = GameComponent_Orders.Instance;
            var planning = new PlanningReadSnapshot(orders, map);
            foreach (var shop in planning.Shops.Where(s => AutoProduction.Enabled(s)))
            {
                var wanted = GameComponent_Market.Instance?.CurrentDemand(map).Where(r =>
                    r.scope == "S:" + shop.Key && r.def != null && r.def.IsNutritionGivingIngestible && !r.def.IsDrug &&
                    (r.solventUnmet > 0 || r.procurement > 0)).OrderByDescending(r => r.solventUnmet).Take(8).ToList();
                if (wanted == null) continue;
                foreach (var row in wanted)
                {
                    try
                    {
                        bool feasible = AutoProduction.CanProcureFood(orders, shop, row.def, out string why, planning);
                        lines.Add(shop.Shop?.label + " / " + row.def.LabelCap + ": " +
                            (feasible ? "PP_FoodPlanFeasible".Translate().ToString() : why));
                    }
                    catch (Exception e)
                    {
                        lines.Add("PP_DiagnosticsInspectionFailed".Translate(e.GetBaseException().Message));
                    }
                }
            }
            report = string.Join("\n", lines);
        }
        private void AddPhysicalStock(List<string> lines, ProductionOrder o)
        {
            if (map == null || o.def == null) return;
            var supplier = o.Supplier();
            var seller = OrderUtility.Seller(o);
            var offered = new HashSet<Thing>(OrderUtility.SourceThings(o));
            var groups = map.listerThings.ThingsOfDef(o.def).Where(t => t.Spawned && t.def.category == ThingCategory.Item)
                .Select(t =>
                {
                    var plot = PrivateZoneUtility.GetAt(t.Position, map);
                    var owner = AssetOwnership.OwnerOf(t);
                    var store = t.Position.GetSlotGroup(map)?.parent;
                    string reason;
                    // Report eligibility of the stock's own enterprise first,
                    // even when a contract is currently assigned to another farmer.
                    string ownExport = plot?.type == PrivateZoneType.Workshop && owner == plot.Owner
                        ? OrderUtility.ExportBlocker(t, plot) : null;
                    if (ownExport != null) reason = ownExport;
                    else if (owner != seller && plot?.type == PrivateZoneType.Workshop && owner == plot.Owner)
                        reason = OrderUtility.AcceptsActual(o, t) ? "PP_StockAlternativeEligible" : "PP_StockDestinationFilter";
                    else if (owner != seller) reason = "PP_StockWrongOwner";
                    else if (t.IsForbidden(Faction.OfPlayer) || BankUtility.IsInVault(t)) reason = "PP_StockForbidden";
                    else if (o.sourceStoreKey == null && plot != supplier) reason = "PP_StockOtherPlot";
                    else if (!offered.Contains(t)) reason = "PP_StockNotOffered";
                    else if (!OrderUtility.AcceptsActual(o, t)) reason = "PP_StockDestinationFilter";
                    else reason = "PP_StockEligible";
                    return new { t, plot, owner, store, reason };
                })
                .GroupBy(x => new { x.plot, x.owner,
                    storage = x.store == null ? "PP_StockLoose".Translate().ToString() : StorageRoles.RoleLabel(StorageRoles.RoleOf(x.store)),
                    x.reason })
                .Select(g => new { g.Key, count = g.Sum(x => (long)x.t.stackCount) })
                .OrderByDescending(g => g.Key.plot == supplier).ThenByDescending(g => g.count).ToList();
            lines.Add("PP_PhysicalStockTotal".Translate(o.def.LabelCap, groups.Sum(g => g.count)));
            foreach (var g in groups.Take(12))
                lines.Add("PP_PhysicalStockGroup".Translate(g.count,
                    g.Key.owner?.LabelShort.ToString() ?? "PP_AssetColony".Translate().ToString(),
                    g.Key.plot?.label ?? "PP_StockOutsidePlot".Translate().ToString(),
                    g.Key.storage, g.Key.reason.Translate()));
            if (groups.Count > 12) lines.Add("PP_PhysicalStockMore".Translate(groups.Count - 12));
        }
        public override void DoWindowContents(Rect r)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0,0,r.width-40,34), "PP_DiagnosticsTitle".Translate());
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0,40,r.width,44), "PP_DiagnosticsHint".Translate());
            if (Widgets.ButtonText(new Rect(0,88,150,30), "PP_DiagnosticsRefresh".Translate())) Refresh();
            if (Widgets.ButtonText(new Rect(158,88,170,30), "PP_DiagnosticsCopy".Translate())) GUIUtility.systemCopyBuffer = report;
            Rect outer = new Rect(0,126,r.width,r.height-126);
            float width = outer.width - 22;
            float height = Mathf.Max(outer.height, Text.CalcHeight(report, width) + 10);
            Widgets.BeginScrollView(outer, ref scroll, new Rect(0,0,width,height));
            Widgets.Label(new Rect(0,0,width,height), report);
            Widgets.EndScrollView();
        }
    }
}
