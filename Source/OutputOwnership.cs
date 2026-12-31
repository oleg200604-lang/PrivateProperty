using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace PrivateProperty
{
    // A bill override belongs to the physical bench and exact vanilla bill ID.
    // Copies/new bills do not silently inherit another bill's private recipient.
    public sealed class BillOutputOwner : IExposable
    {
        public string billId;
        public OutputOwnerMode mode = OutputOwnerMode.Inherit;
        public Pawn recipient;

        public void ExposeData()
        {
            Scribe_Values.Look(ref billId, "billId");
            Scribe_Values.Look(ref mode, "mode", OutputOwnerMode.Inherit);
            Scribe_References.Look(ref recipient, "recipient");
        }
    }

    internal static class OutputOwnership
    {
        internal static bool Configurable(Building_WorkTable bench) =>
            bench != null && !bench.Destroyed && bench.Spawned && bench.Faction == Faction.OfPlayer &&
            AssetOwnership.Trackable(bench) && GameComponent_Assets.Instance != null;

        internal static bool RecipientValid(Pawn pawn) =>
            AssetOwnership.ValidOwner(pawn) && pawn.Faction == Faction.OfPlayer &&
            pawn.RaceProps.Humanlike && !pawn.IsPrisoner && !pawn.IsSlaveOfColony;

        private static AssetRecord Read(Thing bench)
        {
            var registry = GameComponent_Assets.Instance;
            return registry != null && registry.TryGet(bench, out var r) ? r : null;
        }

        internal static OutputOwnerMode BenchMode(Building_WorkTable bench) =>
            Read(bench)?.benchOutputMode ?? OutputOwnerMode.Workbench;

        internal static Pawn BenchRecipient(Building_WorkTable bench) => Read(bench)?.benchOutputRecipient;

        internal static BillOutputOwner OverrideFor(Building_WorkTable bench, Bill bill)
        {
            if (bill == null) return null;
            string id = bill.GetUniqueLoadID();
            return Read(bench)?.billOutputOwners?.FirstOrDefault(p => p != null && p.billId == id);
        }

        internal static bool HasBill(Building_WorkTable bench, Bill bill) =>
            bill != null && bench?.BillStack?.Bills.Contains(bill) == true;

        // A pending signed order always owns its output. Also fail safe if a
        // recipe adapter didn't provide the exact bill while a live contract uses the bench.
        internal static bool ContractLocked(Building_WorkTable bench, Bill bill, RecipeDef recipe) =>
            ProductionRouting.ForBill(bench, bill, recipe) != null ||
            (bill == null && ProductionRouting.HasContractOnBench(bench, recipe));

        internal static Pawn Resolve(Thing bench, Bill bill, RecipeDef recipe, Pawn worker, ProductionOrder order)
        {
            Pawn owner = AssetOwnership.OwnerOf(bench);
            if (!(bench is Building_WorkTable table) || !Configurable(table)) return owner;
            if (order != null || (bill == null && ProductionRouting.HasContractOnBench(table, recipe))) return owner;
            // Do not apply a foreign Bill ID from a modded recipe call to this table.
            if (bill != null && !HasBill(table, bill)) return owner;
            var record = Read(table);
            if (record == null) return owner;
            var entry = OverrideFor(table, bill);
            var mode = OutputOwnershipRules.EffectiveMode(record.benchOutputMode,
                entry?.mode ?? OutputOwnerMode.Inherit, false);
            Pawn nominated = entry != null && entry.mode != OutputOwnerMode.Inherit
                ? entry.recipient : record.benchOutputRecipient;
            return OutputOwnershipRules.Choose(mode, owner,
                RecipientValid(worker) ? worker : null, RecipientValid(nominated) ? nominated : null);
        }

        private static AssetRecord Editable(Building_WorkTable bench)
        {
            if (!Configurable(bench)) return null;
            AssetOwnership.Remember(bench);
            return Read(bench);
        }

        internal static bool SetBench(Building_WorkTable bench, OutputOwnerMode mode, Pawn recipient)
        {
            if (mode == OutputOwnerMode.Inherit || (mode == OutputOwnerMode.Colonist && !RecipientValid(recipient)))
                return false;
            var record = Editable(bench);
            if (record == null) return false;
            record.benchOutputMode = mode;
            record.benchOutputRecipient = mode == OutputOwnerMode.Colonist ? recipient : null;
            return true;
        }

        internal static bool SetBill(Building_WorkTable bench, Bill bill, OutputOwnerMode mode, Pawn recipient)
        {
            if (!HasBill(bench, bill) || ContractLocked(bench, bill, bill.recipe) ||
                (mode == OutputOwnerMode.Colonist && !RecipientValid(recipient))) return false;
            var record = Editable(bench);
            if (record == null) return false;
            if (record.billOutputOwners == null) record.billOutputOwners = new List<BillOutputOwner>();
            string id = bill.GetUniqueLoadID();
            var validIds = new HashSet<string>(bench.BillStack.Bills.Select(b => b.GetUniqueLoadID()));
            record.billOutputOwners.RemoveAll(p => p == null || p.billId == id || !validIds.Contains(p.billId));
            if (mode != OutputOwnerMode.Inherit)
                record.billOutputOwners.Add(new BillOutputOwner { billId = id, mode = mode,
                    recipient = mode == OutputOwnerMode.Colonist ? recipient : null });
            return true;
        }

        // Never change bills or produced assets during save. Removed bill overrides
        // are pruned on edit/save and don't transfer to other benches.
        internal static void Prune(AssetRecord record)
        {
            if (record?.billOutputOwners == null || !(record.thing is Building_WorkTable bench) ||
                bench.BillStack == null) return;
            var ids = new HashSet<string>(bench.BillStack.Bills.Select(b => b.GetUniqueLoadID()));
            record.billOutputOwners.RemoveAll(p => p == null || !ids.Contains(p.billId));
        }
    }
}
