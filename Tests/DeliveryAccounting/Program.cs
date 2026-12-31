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
record Food(string Name, bool Affordable, bool Feasible);
