"""v42: structural checks for optional work search and vanilla fallback, not an engine test."""
from pathlib import Path
s=Path("Source")
w=(s/"Employment.cs").read_text()
t=(s/"WorkDecisionTrace.cs").read_text()
d=(s/"Window_Diagnostics.cs").read_text()
assert "t.IsForbidden(pawn)" in w and w.count("!scanner.AllowUnreachable && !pawn.CanReach(")>=2
assert "ForbidUtility.InAllowedArea(c, pawn)" in w
assert "scanner is WorkGiver_DeliverOrders" in w
assert "HasLiveProduction(a)" in w and "a.backlogEma > .25f" not in w
assert 'WorkDecisionTrace.Try(pawn, "food"' in w
assert 'WorkDecisionTrace.Try(pawn, "delivery"' in w
assert 'WorkDecisionTrace.Try(pawn, "external"' in w
assert 'WorkDecisionTrace.Try(pawn, "private-work"' in w
assert "WorkDecisionTrace.Vanilla(pawn);\n                return true;" in w
assert "stage.gate.Fail(now)" in t and "catch (Exception e)" in t
assert "stage.gate.Allow(Signature(pawn, job)" in t
assert "WorkDecisionTrace.Describe(pawn)" in d
assert "EmergencyField == null ||" in w
print("v42 route checks, live workload, independent optional search stages and diagnostics checked.")
