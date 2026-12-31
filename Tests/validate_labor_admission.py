"""v50 live hiring and physical public admission wiring, not a game test."""
from pathlib import Path
s=Path("Source")
w=(s/"Employment.cs").read_text()
p=(s/"RecruitmentPlan.cs").read_text()
g=(s/"GameComponent_PrivateProperty.cs").read_text()
a=(s/"PublicAdmission.cs").read_text()
z=(s/"PrivateZoneUtility.cs").read_text()
o=(s/"AssetOwnership.cs").read_text()
f=(s/"BusinessFinance.cs").read_text()
r=(s/"PropertyArea.cs").read_text()
assert "GenDate.TicksPerHour * 2" in w and "RunRecruitment()" in g
assert "plans[area].Useful(p)" in w and "plans[o.area].Useful(o.pawn)" in w
assert "ProductionWorkforce.PawnCanMake" in p and "b.ShouldDoNow()" in p and "b.PawnAllowedToStartAnew(p)" in p
assert "o.ready > 0 || o.InTransit" in p and "HiringCapacity.Covered(fit)" in p
assert "EmploymentPolicy.CanAfford" in w and "baseOffer + premium" in w
assert 'name == "PP_DeliverOrder"' in w and "EmployerTarget(p, area, job.targetB)" in w
assert 'AccessTools.PropertySetter(typeof(Thing), "Position")' in a
assert "PublicAdmission.Exit(from, pawn)" in a and "PublicAdmission.Enter(to, pawn)" in a
assert a.count("TryPaySale(")==1 and "CanPaySale" in a
assert "a.admissionVisits.RemoveAll(v => v.pawn == p)" in a
assert "PublicAdmission.CanAccess(area, pawn)" in z and "PublicAdmission.CanAccess(a, pawn)" in o
assert "PublicAdmission.AllowsHauling" in (s/"Patches.cs").read_text()
assert "ObserveAdmissionCash(a, fee)" in a and "day.admission += amount" in f
assert "admissionVisitsV50" in r and "chargeAdmissionV50" in r and "colonyAdmissionFeeV50" in r
assert "TryEnterNextPathCell" in a and "EndCurrentJob(JobCondition.Incompletable, false)" in a
print("v50 live work coverage, wage reserve, actual crossing, access and cash-history wiring checked.")
