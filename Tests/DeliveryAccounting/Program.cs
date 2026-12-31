using System.Linq;
using System;
using PrivateProperty;
static void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
}
Check(DeliveryAccounting.LegacyArrived(-1, 23) == 23, "legacy paid counter");
Check(DeliveryAccounting.LegacyArrived(0, 23) == 0, "new pending survives save");
Check(DeliveryAccounting.Unpaid(60, 0) == 60, "failed stage: no change");
Check(DeliveryAccounting.Unpaid(60, 35) == 25, "only unpaid reserved");
Check(!DeliveryAccounting.Complete(60, 60, 35, 25), "paid but not delivered");
Check(!DeliveryAccounting.Complete(60, 60, 35, 0), "lost or cancelled batch not complete");
Check(DeliveryAccounting.Confirm(35, 60, 25) == 60, "confirmed destination");
Check(DeliveryAccounting.Complete(60, 60, 60, 0), "complete");
Check(DeliveryAccounting.Confirm(60, 60, 25) == 60, "no double counting");
Check(DeliveryAccounting.Confirm(int.MaxValue, int.MaxValue, int.MaxValue) == int.MaxValue, "no overflow");
Console.WriteLine("10 executable delivery-accounting checks passed (no game engine).");

// Same selection code the demand sampler runs, with ranked fictional candidates.
var fine = new Food("fine", true, false);
var simple = new Food("simple", true, true);
var vegetarian = new Food("vegetarian", true, true);
var unavailable = new Food("unavailable", true, false);
var expensive = new Food("expensive", false, true);
static Food Choose(params Food[] rows) =>
    FoodSelection.PreferFeasible(rows, r => r.Affordable, r => r.Feasible);
Check(Choose(fine, simple) == simple, "rice-only colony: feasible basic meal substitutes");
Check(Choose(fine with { Feasible = true }, simple).Name == "fine", "fine meal chosen once ingredients exist");
Check(Choose(fine, vegetarian, simple) == vegetarian, "available preferred vegetarian recipe");
Check(Choose(fine, unavailable) == fine, "no feasible food: preserve unmet desire");
Check(Choose(fine, expensive) == fine, "unaffordable substitute does not erase desire");
Check(Choose() == null, "empty estimate list");
Check(Choose(simple, fine) == simple, "best feasible option retains ranking");
Console.WriteLine("7 executable food feasibility ranking checks passed (no game engine).");
// Exact preview memo helper, including caching false/zero and snapshot isolation.
int calls = 0;
var snapshotA = new System.Collections.Generic.Dictionary<string, bool>();
Check(!ReadMemo.Get(snapshotA, "meat", () => { calls++; return false; }), "missing");
Check(!ReadMemo.Get(snapshotA, "meat", () => { calls++; return true; }) && calls == 1, "negative result cached");
Check(ReadMemo.Get(snapshotA, "rice", () => { calls++; return true; }) && calls == 2, "independent definition");
var snapshotB = new System.Collections.Generic.Dictionary<string, bool>();
Check(ReadMemo.Get(snapshotB, "meat", () => { calls++; return true; }) && calls == 3, "new read sees changed supply");
var zero = new System.Collections.Generic.Dictionary<int, int>();
Check(ReadMemo.Get(zero, 1, () => 0) == 0 && ReadMemo.Get(zero, 1, () => 4) == 0, "zero cached");
Console.WriteLine("5 executable preview memo checks passed (no game engine).");
Check(!RecipeLaborRules.MeetsMinimum(0, 6, false), "novice cannot cook advanced recipe");
Check(!RecipeLaborRules.MeetsMinimum(3, 6, false), "level three cannot cook level six recipe");
Check(RecipeLaborRules.MeetsMinimum(0, 0, false), "novice can make basic recipe");
Check(RecipeLaborRules.MeetsMinimum(6, 6, false), "exact minimum qualifies");
Check(!RecipeLaborRules.MeetsMinimum(20, 6, true), "disabled skill never qualifies");
Check(FoodSelection.BasicsFirst(0, 10, false), "empty shelves favor staples");
Check(!FoodSelection.BasicsFirst(10, 10, false), "full basic reserve enables preference");
Check(FoodSelection.BasicsFirst(10, 10, true), "critical hunger overrides reserve");
Check(FoodSelection.ForecastPriority(true, FoodTier.BasicMeal) < FoodSelection.ForecastPriority(true, FoodTier.PremiumMeal), "basic before premium");
Check(FoodSelection.ForecastPriority(false, FoodTier.BasicMeal) == FoodSelection.ForecastPriority(false, FoodTier.PremiumMeal), "preferences after recovery");
var allFeasible = new[] { fine with { Feasible = true }, simple };
var basicFirst = allFeasible.OrderBy(r => FoodSelection.ForecastPriority(true, r.Name == "simple" ? FoodTier.BasicMeal : FoodTier.PremiumMeal));
Check(FoodSelection.PreferFeasible(basicFirst, r => r.Affordable, r => r.Feasible) == simple, "scarcity: ordinary meal before feasible fine");
Check(FoodSelection.PreferFeasible(basicFirst, r => r.Affordable, r => r.Name != "simple").Name == "fine", "premium fallback if no feasible staples");
Console.WriteLine("12 executable basic food and skill checks passed (no game engine).");
var retries = new JobRetryGate();
Check(retries.Allow("cook:A", 100, -1), "first optional work attempt");
Check(retries.Allow("cook:A", 110, -1), "one retry permitted");
Check(!retries.Allow("cook:A", 120, -1), "third identical failed candidate suppressed");
Check(!retries.CanTry(121), "cooldown survives no job");
Check(retries.Allow("cook:A", 370, -1), "cooldown expires");
Check(retries.Allow("cook:B", 371, -1), "different target resets failure streak");
var running = new JobRetryGate();
Check(running.Allow("cook:A", 100, 95), "running job");
Check(running.Allow("cook:A", 105, 95) && running.Allow("cook:A", 110, 95), "same running job reevaluation not repeated start");
Check(running.Allow("cook:A", 200, 95), "long-running real job is not blocked");
running.Fail(201);
Check(!running.CanTry(202) && running.CanTry(451), "exception temporarily disables only optional stage");
Console.WriteLine("10 executable job retry checks passed (no game engine).");
// v42 reproduction: two cooked units eaten, no delivery; rearm precisely two.
Check(ProductionRecoveryMath.MissingRuns(2, 0, 0, 1, 10) == 2, "two consumed meals need two replacements");
Check(ProductionRecoveryMath.MissingRuns(2, 1, 0, 1, 10) == 1, "one allocated meal is not duplicated");
Check(ProductionRecoveryMath.MissingRuns(2, 1, 1, 1, 10) == 0, "one on export and one still hauling");
Check(ProductionRecoveryMath.MissingRuns(2, 0, 2, 1, 10) == 0, "finished loose output is not manufactured again");
Check(ProductionRecoveryMath.MissingRuns(0, 0, 0, 1, 10) == 0, "paid order needs no replacement");
Check(ProductionRecoveryMath.MissingRuns(5, 1, 1, 4, 10) == 1, "round up multi-output recipe once");
Check(ProductionRecoveryMath.MissingRuns(60, 0, 0, 1, 10) == 10, "same bounded batch size");
Check(ProductionRecoveryMath.MissingRuns(int.MaxValue, 0, long.MaxValue, 1, 10) == 0, "large pending stock safe");
Check(ProductionRecoveryMath.MissingRuns(2, 0, 0, 0, 10) == 0, "invalid recipe never creates runs");
Check(ProductionRecoveryMath.MissingRuns(2, 0, 0, 1, 0) == 0, "no batch capacity");
Console.WriteLine("10 executable production recovery checks passed (no game engine).");
// v45 production ownership defaults, override precedence and invalid recipients.
Check(OutputOwnershipRules.EffectiveMode(OutputOwnerMode.Workbench, OutputOwnerMode.Inherit, false) == OutputOwnerMode.Workbench, "legacy bench");
Check(OutputOwnershipRules.EffectiveMode(OutputOwnerMode.Worker, OutputOwnerMode.Inherit, false) == OutputOwnerMode.Worker, "inherit bench worker");
Check(OutputOwnershipRules.EffectiveMode(OutputOwnerMode.Worker, OutputOwnerMode.Workbench, false) == OutputOwnerMode.Workbench, "explicit bench owner override");
Check(OutputOwnershipRules.EffectiveMode(OutputOwnerMode.Colonist, OutputOwnerMode.Colony, false) == OutputOwnerMode.Colony, "explicit colony override");
Check(OutputOwnershipRules.EffectiveMode(OutputOwnerMode.Colony, OutputOwnerMode.Colonist, true) == OutputOwnerMode.Workbench, "signed contract beats both settings");
Check(OutputOwnershipRules.EffectiveMode(OutputOwnerMode.Inherit, OutputOwnerMode.Inherit, false) == OutputOwnerMode.Workbench, "invalid bench mode fails safe");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Workbench, "seller", "cook", "other") == "seller", "bench owner");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Workbench, (string)null, "cook", "other") == null, "public default");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Colony, "seller", "cook", "other") == null, "explicit public output");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Worker, "seller", "cook", "other") == "cook", "actual worker");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Worker, "seller", (string)null, "other") == "seller", "missing worker fallback");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Colonist, "seller", "cook", "other") == "other", "chosen colonist");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Colonist, "seller", "cook", (string)null) == "seller", "invalid nominee fallback");
Check(OutputOwnershipRules.Choose(OutputOwnerMode.Worker, (string)null, "cook", "other") == "cook", "explicit self-employment from public bench");
Console.WriteLine("14 executable output-ownership rule checks passed (no game engine).");
// v46: same live input cadence and exact backoff arithmetic used by the order scheduler.
Check(WorkshopInputTiming.ScanDue(87500), "hourly acceptance immediately scans inputs");
Check(!WorkshopInputTiming.ScanDue(88430) && WorkshopInputTiming.ScanDue(88500), "next fast scan, not six hours");
Check(WorkshopInputTiming.AttemptDue(88500, -1), "first input bid immediate");
Check(!WorkshopInputTiming.AttemptDue(89000, 88500), "blocked bid rate limited");
Check(WorkshopInputTiming.AttemptDue(89500, 88500), "retry after 1000 ticks");
Check(WorkshopInputTiming.Missing(40, 10, 0) == 30, "kitchen missing rice");
Check(WorkshopInputTiming.Missing(40, 10, 20) == 10, "partial incoming batch");
Check(WorkshopInputTiming.Missing(40, 10, 30) == 0, "incoming covers recipe");
Check(WorkshopInputTiming.Missing(10, 20, 0) == 0, "surplus never orders");
Check(WorkshopInputTiming.Missing(40, 0, 60) == 0, "oversupply never negative");
Check(WorkshopInputTiming.CancelCooldown(88500, 88000, 15000, true, false, true), "short same-contract backoff");
Check(!WorkshopInputTiming.CancelCooldown(89000, 88000, 15000, true, false, true), "auto input retry before six hours");
Check(!WorkshopInputTiming.CancelCooldown(88500, 88000, 15000, true, false, false), "new confirmed contract not blocked by old cancelled order");
Check(WorkshopInputTiming.CancelCooldown(89000, 88000, 15000, true, true, false), "player cancellation respected");
Check(WorkshopInputTiming.CancelCooldown(89000, 88000, 15000, false, false, true), "slow retail backoff unchanged");
Console.WriteLine("15 executable workshop input timing and shortage checks passed (no game engine).");
// v48: quick physical fallback only when no stock is allocated or in transit;
 // staple replenishment stays budgeted but does not wait a six-hour cycle.
Check(!SupplyResponseRules.MayReplaceRaw(90000, 89900, 5000, true, 55, 0, false), "allow recent raw promise a short grace");
Check(SupplyResponseRules.MayReplaceRaw(90000, 89500, 5000, true, 55, 0, false), "switch stalled input to other physical stock");
Check(!SupplyResponseRules.MayReplaceRaw(90000, 89500, 5000, false, 55, 0, false), "routine raw wait unchanged");
Check(!SupplyResponseRules.MayReplaceRaw(90000, 80000, 5000, true, 55, 1, false), "do not abandon allocated stock");
Check(!SupplyResponseRules.MayReplaceRaw(90000, 80000, 5000, true, 55, 0, true), "do not abandon paid shipment");
Check(!SupplyResponseRules.MayReplaceRaw(90000, 80000, 5000, true, 0, 0, false), "never reorder fully paid contract");
Check(SupplyResponseRules.RetailPass(false, true) && SupplyResponseRules.RetailProduct(false, true), "hourly staple restock");
Check(!SupplyResponseRules.RetailPass(false, false) && !SupplyResponseRules.RetailProduct(false, false), "ordinary goods retain schedule");
Check(SupplyResponseRules.RetailPass(true, false) && SupplyResponseRules.RetailProduct(true, false), "normal full market pass");
Check(SupplyResponseRules.Investment(.25f, true) == 1f, "basic shortage not reduced by investment trait");
Check(SupplyResponseRules.Investment(.25f, false) == .25f, "ordinary investment factor retained");
Check(SupplyResponseRules.MayAddRetailLot(true, 1, true, false, 3f), "remaining net staple demand can employ second kitchen");
Check(!SupplyResponseRules.MayAddRetailLot(false, 1, true, false, 3f), "ordinary procurement keeps single active bid");
Check(!SupplyResponseRules.MayAddRetailLot(true, 2, true, false, 3f), "bounded second lot");
Check(!SupplyResponseRules.MayAddRetailLot(true, 1, false, false, 3f), "do not duplicate open or manual orders");
Check(!SupplyResponseRules.MayAddRetailLot(true, 1, true, true, 3f), "do not double count paid shipment");
Check(!SupplyResponseRules.MayAddRetailLot(true, 1, true, false, 0f), "outstanding demand already covered");
Console.WriteLine("17 executable supply response checks passed (no game engine).");
// v49: a real immediate raw-job failure, not a mere repeated think-tree evaluation.
var rawGate = new RawJobRetryGate();
Check(RawJobRetryGate.ImmediateFailure(100, 100, false), "same tick aborted harvest");
Check(RawJobRetryGate.ImmediateFailure(102, 100, false), "two tick abort");
Check(!RawJobRetryGate.ImmediateFailure(103, 100, false), "later interruption not a rapid loop");
Check(!RawJobRetryGate.ImmediateFailure(100, 100, true), "successful job not a failure");
Check(!RawJobRetryGate.ImmediateFailure(100, -1, false), "unknown start not failure");
rawGate.Failed("map0:cellA", 100);
Check(!rawGate.Allows("map0:cellA", 100, false), "immediate duplicate prevented");
Check(rawGate.Allows("map0:cellB", 100, false), "other ripe crop allowed");
Check(rawGate.Allows("map1:cellA", 100, false), "other map not blocked");
Check(rawGate.Allows("map0:cellA", 100, true), "manual retry permitted within rights");
Check(!rawGate.Allows("map0:cellA", 219, false) && rawGate.Allows("map0:cellA", 220, false), "target cooldown expires");
rawGate.Failed("map0:a", 300);
rawGate.Failed("map0:b", 300);
rawGate.Failed("map0:c", 300);
Check(!rawGate.Allows("map0:d", 300, false), "three distinct same tick raw failures bound");
Check(rawGate.Allows("map0:d", 301, false), "global raw limit resets next tick");
Check(new RawJobRetryGate().Allows("map0:a", 300, false), "other worker unaffected");
var issuance = new RawJobRetryGate();
Check(issuance.TryIssue("A", 500) && issuance.TryIssue("A", 500), "one same tick reevaluation tolerated");
Check(!issuance.TryIssue("A", 500), "same tick duplicate bounded even without failure callback");
Check(issuance.TryIssue("B", 500) && !issuance.TryIssue("C", 500), "distinct raw choices bounded");
Check(issuance.TryIssue("A", 501), "issuance breaker resets immediately next tick");
Console.WriteLine("17 executable raw job retry checks passed (no game engine).");
// v50: a worker cannot cover two concurrent jobs; qualification can be reassigned.
Check(HiringCapacity.Covered(new bool[,] {{true,true}})==1, "one owner cannot cook and haul concurrently");
Check(HiringCapacity.Covered(new bool[,] {{true,true},{true,false}})==2, "specialist frees versatile worker");
Check(HiringCapacity.Covered(new bool[,] {{true,false},{true,false}})==1, "two cooks cannot cover a hauling slot");
Check(HiringCapacity.Covered(new bool[0,2])==0, "vacancy with no workers");
Check(HiringCapacity.Covered(new bool[3,0])==0, "no invented work");
Check(HiringCapacity.Vacancy(true,0,2,2,1), "real second task triggers hire");
Check(!HiringCapacity.Vacancy(true,0,2,1,1), "covered task does not hire");
Check(!HiringCapacity.Vacancy(false,0,2,2,1) && !HiringCapacity.Vacancy(true,2,2,3,1), "player limits respected");
Check(HiringCapacity.RawSlots(0)==0 && HiringCapacity.RawSlots(1)==1 && HiringCapacity.RawSlots(9)==2 &&
    HiringCapacity.RawSlots(100)==3, "bounded real crop work");
Check(AdmissionRules.PrivatePrice(0,0,1)==1, "valid minimum admission");
Check(AdmissionRules.PrivatePrice(1000,25,1)==3, "venue value and capacity");
Check(AdmissionRules.PrivatePrice(10000000,1,2)==30, "bounded fee");
Check(AdmissionRules.PrivatePrice(double.NaN,10,float.NaN)==1, "invalid stats safe");
Check(AdmissionRules.MayUse(false,false,false,true), "prospective affordable guest can plan");
Check(!AdmissionRules.MayUse(false,false,false,false), "unaffordable prospective guest rejected");
Check(AdmissionRules.MayUse(true,true,true,false), "paid guest can use even after spending remaining balance");
Check(!AdmissionRules.MayUse(true,true,false,true), "denied physical crossing does not grant use");
Check(AdmissionRules.MayUse(true,false,false,false), "no retroactive fee for initial occupant");
Console.WriteLine("18 executable hiring and admission checks passed (no game engine).");
// v52: a rejected phantom Harvest cannot be the selection that prevents Sow.
Check(!RawJobTargetRules.Valid("Harvest",false,false), "empty harvest target rejected");
Check(!RawJobTargetRules.Valid("Harvest",true,false), "harvest needs a real plant, not empty soil");
Check(RawJobTargetRules.Valid("Harvest",true,true), "real plant target accepted");
Check(!RawJobTargetRules.Valid("HarvestDesignated",true,false), "designated harvest needs plant");
Check(!RawJobTargetRules.Valid("CutPlant",true,false), "cutting needs plant");
Check(RawJobTargetRules.Valid("Sow",true,false), "valid sow cell permitted");
Check(!RawJobTargetRules.Valid("Sow",false,false), "invalid sow rejected");
Check(RawJobTargetRules.Valid("Mine",true,false), "mine cell preserved");
var candidates = new[] { (job: "Harvest", target: false, plant: false),
    (job: "Harvest", target: true, plant: false), (job: "Sow", target: true, plant: false) };
Check(candidates.First(c => RawJobTargetRules.Valid(c.job,c.target,c.plant)).job == "Sow",
    "search continues past phantom harvest to sow");
Console.WriteLine("9 executable raw target and search progression checks passed (no game engine).");
// v53: actual role quality, staffing coverage and two-sided preferences.
Check(HiringJudgment.Quality(16, 0, 1) > HiringJudgment.Quality(3, 0, 1), "relevant specialist preferred");
Check(HiringJudgment.Quality(8, 2, 1) > HiringJudgment.Quality(8, 0, 1), "passion improves training potential");
Check(HiringJudgment.Quality(8, 0, 1.5) > HiringJudgment.Quality(8, 0, .5), "actual speed matters");
Check(HiringJudgment.Quality(-1, 0, 1) == 1, "unskilled role gets neutral skill factor");
Check(HiringJudgment.Quality(8, 0, double.NaN) == HiringJudgment.Quality(8, 0, 1), "missing stat neutral");
Check(HiringJudgment.EmployerMerit(1.7,3,2,1,0,1,0) > HiringJudgment.EmployerMerit(.9,2,2,1,0,1,0),
    "real skill advantage outweighs modest higher wages");
Check(HiringJudgment.EmployerMerit(1,2,2,1,0,1,0) > HiringJudgment.EmployerMerit(1,3,2,1,0,1,0),
    "equal productivity favors lower cost");
Check(HiringJudgment.EmployerMerit(1,3,2,.5,0,1,0) < HiringJudgment.EmployerMerit(1,3,2,2,0,1,0),
    "cost-sensitive owner weighs salary more");
Check(HiringJudgment.EmployerMerit(1,2,2,1,.8,1,0) > HiringJudgment.EmployerMerit(1,2,2,1,-.8,1,0),
    "social preference breaks near ties");
var best = HiringCapacity.Best(new double[,] {{2,1.5},{1.6,0}},1);
Check(best.covered == 2 && Math.Abs(best.quality-3.1)<1e-8 && best.focusSlot==0,
    "specialist fills first slot, versatile owner covers second");
best = HiringCapacity.Best(new double[,] {{5,.1},{.1,0}},1);
Check(best.covered==2 && Math.Abs(best.quality-.2)<1e-8, "coverage dominates raw quality");
best = HiringCapacity.Best(new double[,] {{0,0},{0,0}},1);
Check(best.covered==0 && best.focusSlot==-1, "ineligible edges never fill vacancies");
best = HiringCapacity.Best(new double[,] {{1,1},{1,2},{2,0}},2);
Check(best.covered==2 && best.quality==4 && best.focusSlot==0, "more workers than slots with optimal assignment");
// Exhaustive oracle for small random matrices, including many impossible edges.
var random = new Random(53);
for (int iteration=0; iteration<180; iteration++)
{
    int n=random.Next(0,5), m=random.Next(0,6);
    var matrix=new double[n,m];
    for(int w=0;w<n;w++) for(int k=0;k<m;k++) matrix[w,k]=random.Next(0,5)*.25;
    (int count,double score) Brute(int row,int mask)
    {
        if(row==n)return (0,0);
        var chosen=Brute(row+1,mask);
        for(int k=0;k<m;k++) if(matrix[row,k]>0 && (mask&(1<<k))==0)
        {
            var next=Brute(row+1,mask|(1<<k));
            next=(next.count+1,next.score+matrix[row,k]);
            if(next.count>chosen.count || next.count==chosen.count && next.score>chosen.score)chosen=next;
        }
        return chosen;
    }
    var expected=Brute(0,0); var actual=HiringCapacity.Best(matrix);
    Check(actual.covered==expected.count && Math.Abs(actual.quality-expected.score)<1e-8, "weighted assignment equals exhaustive oracle");
}
var bids = new[] {
    (firm:0,person:0,merit:3d,appeal:1d), (firm:0,person:1,merit:1d,appeal:4d),
    (firm:1,person:0,merit:3d,appeal:2d), (firm:1,person:2,merit:1d,appeal:1d)
};
var winners=HiringJudgment.Match(bids,b=>b.firm,b=>b.person,b=>b.merit,b=>b.appeal);
Check(winners.Count==2 && winners.Any(b=>b.firm==1 && b.person==0) && winners.Any(b=>b.firm==0 && b.person==1),
    "worker accepts better employer, rejected employer proposes to next candidate");
Check(winners.SequenceEqual(HiringJudgment.Match(bids.Reverse(),b=>b.firm,b=>b.person,b=>b.merit,b=>b.appeal)),
    "matching independent of input order");
var chosen=HiringJudgment.Match(bids.Where(b=>b.firm==0),b=>b.firm,b=>b.person,b=>b.merit,b=>b.appeal);
Check(chosen.Count==1 && chosen[0].person==0, "manager picks better candidate, not highest worker appeal");
Check(winners.Select(b=>b.person).Distinct().Count()==winners.Count, "no double hiring");
Console.WriteLine("v53: 197 executable quality, optimal assignment and two-sided matching checks passed (no game engine).");
record Food(string Name, bool Affordable, bool Feasible);
