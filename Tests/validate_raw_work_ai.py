"""v49: verify integration and isolation of the raw-job retry guard (not engine execution)."""
from pathlib import Path
s=Path("Source")
w=(s/"RawWorkSafety.cs").read_text()
g=(s/"RawJobRetryGate.cs").read_text()
e=(s/"Employment.cs").read_text()
r=(s/"RawOwnership.cs").read_text()
d=(s/"Window_Diagnostics.cs").read_text()
sow=(s/"RawSupply.cs").read_text()
assert "RawSupply.Authorized(area, pawn)" in w and "PrivateZoneUtility.CanAccess(area, pawn)" in w
assert 'WorkGiver_GrowerHarvest' in w and 'OfType<Plant>().FirstOrDefault()' in w
for n in ["HasJobOnCell","JobOnCell","HasJobOnThing","JobOnThing"]:
    assert n in w
assert "Patch_RawImmediateFailure" in w and '"EndJobWith"' in w
assert "RawJobRetryGate.ImmediateFailure" in w and "RawWorkSafety.RecordFailure" in w
assert "RawWorkSafety.TryIssue(pawn, __result.Job)" in e and "ThinkResult.NoJob" in e
assert "EmergencyField == null ||" in e and "!IsRaw(job)" in w
assert "EndCurrentJob(JobCondition.Incompletable, false)" in r
assert "RawWorkSafety.RecordFailure" in r and "RawWorkSafety.Describe(pawn)" in d
assert "Cooldown = 120" in g and "MaxFailuresPerTick = 3" in g and "times >= 2" in g
assert "if (forced) return true" in g and "return Authorized(area, pawn) && PrivateZoneUtility.CanAccess(area, pawn);" in sow
assert "GameComponent" in w and "ExposeData" not in w
print("v49 raw job candidate rights, actual failed-job backoff, final issuance breaker and diagnostics checked.")
