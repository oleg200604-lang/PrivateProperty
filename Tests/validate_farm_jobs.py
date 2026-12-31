"""v52 search regression; validates code paths, not a running RimWorld."""
from pathlib import Path
s=Path("Source")
w=(s/"RawWorkSafety.cs").read_text()
e=(s/"Employment.cs").read_text()
r=(s/"RawSupply.cs").read_text()
assert 'if (!(thing is Plant) || RawSupply.Product(thing) == null) return false;' in w
assert 'job.targetA.IsValid && job.targetA.Cell.InBounds(pawn.Map)' in w
assert 'job.targetA.Thing is Plant' in w
assert w.count('!RawWorkSafety.CandidateAllowed(__0, __result, __2)') == 2
assert 'if (job == null || !RawWorkSafety.CandidateAllowed(pawn, job)) continue;' in e
assert 'job != null && RawWorkSafety.CandidateAllowed(pawn, job)' in e
assert 'if (!CandidateAllowed(pawn, job)) return false;' in w
assert 'RawWorkSafety.TryIssue(pawn, __result.Job)' in e
backlog=r.split('internal static float Backlog',1)[1].split('internal static bool CanSow',1)[0]
assert backlog.index('Growing(area).Any(g => CropWork') < backlog.index('GameComponent_Orders')
assert 'RawSupply.Backlog(area) > 0f' in e
assert 'RawWorkSafety.NoteSowSearch' in e and 'PP_RawRejectedTrace' in w
assert 'RawSupply.Authorized(area, pawn)' in w and 'PrivateZoneUtility.CanAccess(area, pawn)' in w
assert 'AssetOwnership.SetOwner(__result, c.owner)' in (s/"RawOwnership.cs").read_text()
print("v52 rejects absent harvest targets in scanner and optional search; standing crop backlog and live sow diagnostics checked.")
