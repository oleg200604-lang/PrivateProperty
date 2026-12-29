"""v35 source wiring and independent workforce decision models, not a RimWorld runtime test."""
from pathlib import Path
import math
r=Path(__file__).resolve().parents[1]
read=lambda f:(r/'Source'/f).read_text()
emp=read('Employment.cs')
policy=read('EmploymentPolicy.cs')
cycle=read('GameComponent_PrivateProperty.cs')
props=read('PropertyArea.cs')
assert cycle.index('EmploymentUtility.Tick(area, hourly)') < cycle.index('EmploymentUtility.RunDaily()') < cycle.index('DailyUpdate()')
assert emp.index('DailyPrepare(area)') < emp.index('EmploymentPolicy.Review(area, businesses, backed)') < emp.index('var offers = new List<HireOffer>()')
assert 'offers.OrderByDescending(o => o.utility)' in emp and 'moved.Contains(o.pawn)' in emp
assert emp.count('o.area.Employees.Add(')==1 and 'CanConsider(p, area)' in emp
assert 'c.workCreditTicks -= GenDate.TicksPerHour' in emp
assert emp.index('c.workCreditTicks -= GenDate.TicksPerHour') < emp.index('bank.TryTransfer(owner, c.pawn')
assert 'EmployerTarget(p, area, job.targetB)' in emp
assert 'job.workGiverDef = scanner.def' in emp
assert 'c.lastWorkSampleTick = now' in emp and 'Math.Max(c.hiredTick, c.lastWorkSampleTick)' in emp
assert 'lastWageChangeTickV35' in emp and 'workCreditTicksV35' in emp and 'recentDutyHoursV35' in emp
assert 'recruitmentPressureV35' in props and 'payrollStressDaysV35' in props
assert policy.count('CanAfford(')==2 and 'TransactionBudget.Available(owner)' in policy
assert 'r.areaId == area.id && r.ownerId == ownerId' in policy
assert 'd.day < today' in policy and 'today - HistoryDays' in policy
assert 'area.payrollStressDays >= 3 && stillStressed' in policy
assert 'now - Math.Max(c.hiredTick, c.lastWageChangeTick)' in policy
assert 'c.wagePerHour += delta' in policy and 'payroll += (long)delta * hours' in policy
assert 'EmploymentPolicy.DailyPayroll(businesses, o.area.Owner)' in emp
assert 'EmploymentPolicy.EstimatedWage(area)' in read('Orders.cs') and 'EmploymentPolicy.EstimatedWage(area)' in read('AutoProduction.cs')
assert 'PP_WagePolicyBudget' in read('Window_Property.cs') and 'PP_WageMarketRate' in read('Window_Finances.cs')

# One global owner-wide reserve, including employees from other businesses and existing commitments.
def can_afford(bank, committed, current, extra, reserve=2, backed=True):
    return backed and max(0, bank-committed)>=math.ceil((current+extra)*reserve)
assert can_afford(100,20,16,16)
assert not can_afford(100,20,32,16)
assert not can_afford(100,20,16,16,backed=False)
assert not can_afford(100,20,16,16,reserve=3)
# Payroll forecast grows with explicit or observed work, never below 8 hours, never over 24.
def hours(explicit, observed):return min(24,max(8,explicit,math.ceil(observed)))
assert hours(0,0)==8 and hours(12,6)==12 and hours(0,15.2)==16
# Same pawn selects better effective offer, even when winning property is enumerated last.
def match(offers):
    people,plots=set(),set(); result=[]
    for utility,pawn,area in sorted(offers,key=lambda x:(-x[0],x[1],x[2])):
        if pawn in people or area in plots: continue
        result.append((pawn,area));people.add(pawn);plots.add(area)
    return result
offers=[(1.1,1,1),(1.6,1,2),(1.2,2,1)]
assert match(offers)==match(list(reversed(offers)))==[(1,2),(2,1)]
# 10 observed 250-tick samples earn one hour; missing/unobserved samples earn nothing.
credit=0; paid=0
for duty in [True]*5+[False]*10+[True]*5:
    credit+=250 if duty else 0
    if credit>=2500:credit-=2500;paid+=1
assert paid==1 and credit==0
# A change of rate cannot create money, and a failed transfer never records wages.
def transfer(balance,worker,wage,backed=True):
    if not backed or balance<wage:return balance,worker,0
    return balance-wage,worker+wage,wage
assert transfer(20,5,3)==(17,8,3) and transfer(2,5,3)==(2,5,0)
assert sum(transfer(20,5,3)[:2])==25
# Cash-flow average excludes the current day and previous owner. Zero days after first entry count.
rows=[(2,1,50),(4,1,-10),(5,1,1000),(3,2,500)]
today=5
valid=[(d,n) for d,owner,n in rows if d<today and owner==1]
assert sum(n for d,n in valid)/(today-min(d for d,n in valid))==40/3
print('v35: shared reserves, global offer ordering, sampled payroll, wage cooldown, cash signal and localization wiring passed.')
