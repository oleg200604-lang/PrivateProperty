"""v45: single asset ledger, persistent bill IDs, ownership/contract precedence, native UI."""
from pathlib import Path
s=Path("Source")
a=(s/"AssetOwnership.cs").read_text()
o=(s/"OutputOwnership.cs").read_text()
r=(s/"OutputOwnershipRules.cs").read_text()
p=(s/"ProductionRouting.cs").read_text()
u=(s/"Window_OutputOwnership.cs").read_text()
ctx=(s/"RecipeOutputContext.cs").read_text()
for atom in ["benchOutputModeV45", "benchOutputRecipientV45", "billOutputOwnersV45",
             "OutputOwnership.Prune(record)"]:
    assert atom in a, atom
for atom in ["bill.GetUniqueLoadID()", "Scribe_References.Look(ref recipient", "record.benchOutputMode",
             "billOutputOwners.RemoveAll", "OutputOwnershipRules.Choose", "RecipientValid(worker)",
             "RecipientValid(nominated)", "ContractLocked(bench, bill, bill.recipe)",
             "order != null || (bill == null && ProductionRouting.HasContractOnBench"]:
    assert atom in o, atom
assert "GameComponent_Assets.Instance" in o and "GameComponent_" not in o.replace("GameComponent_Assets", "")
assert "OutputOwnership.Resolve(bench, bill, recipe, worker, order)" in ctx
assert "AssetOwnership.SetOwner" not in o and "TryPay(" not in o
assert "if (signed) return OutputOwnerMode.Workbench" in r
assert "worker ?? owner" in r and "recipient ?? owner" in r
assert "SignedManufacturing(o)" in p and "OrderUtility.Seller(o) == seller" in p
assert "ProductionRecovery.Manufacturing(o)" in p[p.index("internal static void RecordOutput"):]
assert 'AccessTools.Method(typeof(Building_WorkTable), "GetGizmos")' in u
assert "OutputOwnership.ContractLocked(bench, bill, bill.recipe)" in u
assert "OutputOwnership.SetBill" in u and "OutputOwnership.SetBench" in u
assert "Patch_WorktableOutputGizmos" in (s/"Window_Diagnostics.cs").read_text()
print("v45 single ownership ledger, persistence, individual bills, contract precedence and native UI checked.")
