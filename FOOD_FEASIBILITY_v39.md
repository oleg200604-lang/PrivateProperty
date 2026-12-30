# v39 — food procurement feasibility

## In-game report (v38)
10 colonists, 6 properties, one shop, 10,000 backed silver; after 24 hours, only order #1: seven fine meals. It remained open with “No feasible ingredients, input storage or supplier.” User confirmed only rice was produced and both simple and fine meals were allowed. No delivery job can run if no manufacturer has accepted the sales contract.

## Cause in source
The food forecast preferred the meal with the best theoretical preference/price score from researched recipes. It did not check actual recipe inputs. The manufacturing planner rejected incompatible recipes and could not create a bill, so the input purchasing chain could never begin. A separate v38 inconsistency excluded physical exports from the ingredient planner if the supplier disabled automatic production, even though the order acceptance pipeline permitted them.

## Fix
- Use a cached, read-only one-run feasibility estimate for missing food in each shop. Inspect real uncommitted exports, currently possible raw production, actual recipe input plans, and visiting trader offers. Use the existing ingredient planner rather than a second recipe system.
- Keep the original customer preference score; select the highest ranked affordable feasible alternative. If none exists retain the unmet demand in the market, but do not create an infeasible automatic food order.
- Release only an unpaid, unaccepted automatic top-level food order if the same shop has actual solvent unmet demand for another feasible food. Manual and accepted orders are untouched; there is no unilateral change of product or signed price.
- Planning checks use explicit input storage and eligible suppliers, including physical exports from businesses with autonomous production off. Missing groups report whether the problem is allowed quantities, storage/free space, supplier or producer budget. Diagnostics lists the current food feasibility estimates even if no order exists.
- No literal rice, meat, simple or fine meal IDs in the logic. Recipe and filter definitions drive it, including modded meals; no new shop types.

## Limits
A one-run estimate is not a promise of price, capacity, work assignment or a completed supply chain. Only actual acceptance creates the bill and financial obligations. Ingredient planning still uses the existing bounded production-chain model (future intermediate suppliers may be speculative), and capacity may change between sampling and checkout. The food forecast retains unpaid unmet desires even if no feasible quote exists. Busy workbenches are allowed in the forecast but actual acceptance still checks their workload. External imports and v38 local delivery accounting are unchanged.

## Re-test
1. Existing test colony (or fresh save), rice-only farms, normal and fine meals allowed in the store, ordinary kitchen stockpile accepts rice, export accepts meals.
2. Run 6–24 in-game hours. If a simple or vegetarian recipe is feasible, the forecast chooses an affordable one, old unpaid fine-meal order is released if alternative demand exists, and a new meal order should be accepted. Check rice child order and actual delivery/cooking.
3. Add meat or another valid ingredient later; a viable fine-meal recipe can compete normally on preferences/price.
4. For intentionally impossible filters: confirm unmet demand remains and no new budget commitment; Diagnostics identifies missing ingredients/storage/supplier/budget.
5. If still blocked, send full Economy > Diagnostics and save .rws / Player.log, including the new food procurement feasibility section.
6. Verify manual orders and already accepted/paid contracts remain unchanged.

Python/source checks and isolated C# ranking/accounting tests do not execute RimWorld. Game behavior remains unverified until the next in-game test.
