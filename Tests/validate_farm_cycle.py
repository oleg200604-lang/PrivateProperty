"""Regression against the contract-only sow veto; source checks, not game execution."""
from pathlib import Path
s=Path("Source")
r=(s/"RawSupply.cs").read_text()
sow=r.split("internal static bool CanSow(",1)[1].split("internal static void NoteSown",1)[0]
assert "Authorized(area, pawn) && PrivateZoneUtility.CanAccess(area, pawn)" in sow
for forbidden in ("rawGrowCells", "GameComponent_Orders", "autoRawSupply", "AutoProduction.Enabled", "order.def"):
    assert forbidden not in sow, forbidden
assert "RawSow.Available" not in r
assert "if (__result != null" in r and "!RawSupply.CanSow" in r
assert "area.autoRawSupply && export != null && Product(t) == o.def" in r
assert "rawGrowCells.RemoveAll" in r and "o.rawGrowCells.Clear()" in r
assert "bool allowed = !(Member(zone, \"allowSow\") is bool sow) || sow;" in r
work=r.split("internal static IEnumerable<(string workType, int tasks)> RecruitmentWork",1)[1].split("internal static float Backlog",1)[0]
assert work.index("foreach (var g in Growing(area))") < work.index("foreach (var o in orders")
assert "orders.Count == 0" not in work and "CropWork(g.Key, g.Value, area.map)" in work
assert "PlantUtility.GrowthSeasonNow" in r and "fertilityMin" in r
assert "AssetOwnership.SetOwner(__result, c.owner)" in (s/"RawOwnership.cs").read_text()
assert "RawWorkSafety.TryIssue" in (s/"Employment.cs").read_text()
assert 'lines.Add("PrivateProperty v53")' in (s/"Window_Diagnostics.cs").read_text()
print("v51 standing vanilla crop instruction, independent farm workload, rights, forecast cleanup and build stamp checked.")
