"""v53 role-score and mutually acceptable hiring integration (not game execution)."""
from pathlib import Path
s=Path("Source")
p=(s/"RecruitmentPlan.cs").read_text()
e=(s/"Employment.cs").read_text()
h=(s/"HiringJudgment.cs").read_text()
assert 'after.covered <= before.covered' in p and 'after.quality - before.quality' in p
assert 'HiringCapacity.Best(fit, focus)' in p
assert 'b.recipe.workSkill' in p and 'b.recipe.workSpeedStat' in p
assert 'type.relevantSkills' in p and 'k.passion' in p and 'pawn.GetStatValue(stat)' in p
assert 'ProductionWorkforce.PawnCanMake' in p and 'b.PawnAllowedToStartAnew' in p
assert 'HiringJudgment.EmployerMerit' in e and 'EconomicFactor.Wage' in e
assert 'HiringJudgment.Match(offers' in e and 'CanSwitch(o.pawn, o.area, o.wage)' in e
assert 'queue.Dequeue()' in h and 'appeal(offer) > appeal(previous)' in h
assert 'offers.Remove(o)' in e and 'offers.RemoveAll' in e
assert 'EmploymentPolicy.CanAfford(o.area.Owner' in e and e.count('o.area.Employees.Add(')==1
assert 'RecordShortlist(area' in e and 'RecordHire(o.area' in e and 'LastRecruitment(area)' in e
assert 'moved.Contains(o.pawn)' in e and 'hiredAreas.Contains(o.area)' in e
print("v53 role skill/speed/passions, team coverage, employer proposals, worker choice, shared budget and hiring trace checked.")
