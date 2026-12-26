# v27.1 — autonomous food purchasing

Reported scenario from v27: all food was in a store, colonists did not buy automatically, but manual purchase succeeded and the owner received one silver. This confirms at least one successful retail payment, not a verified runtime root cause.

- The food job hook uses positional Harmony injection, validates the exact target and runs after ordinary food result selection. The food job can replace a hunger-related non-ingest fallback when there is a payable offer.
- Only a genuinely usable free ingest target competes with a paid offer. A desperate vanilla attempt to ingest another owner's listed retail stock is not a free baseline and cannot bypass payment through this hook.
- Existing inventory avoids new purchases only when usable edible nutrition can cover the current deficit; no tiny snack blocks all purchasing. Food-policy and animal/race restrictions still use vanilla FoodUtility.WillEat. Every permitted nutrition-giving item is eligible, including food below MealSimple; the mood, service, price, budget and distance scores continue to rank alternatives.
- A scoped retail-check exemption is limited to the exact buyer and listed item during explicit offer evaluation and reservation. Vanilla forbidden status, reservation, path and policy checks remain. Outside the disposable scope, ownership and retail access protection are unchanged.
- Conservative work-giver fallback checks very hungry eligible pawns only (<=30% fullness), if no food evaluation occurred for 600 ticks; no fallback if an accessible free food or paste dispenser is found. Ordinary food checks remain primary. Emergency work is not intercepted by the fallback.
- Food demand sampling and external personal food arrival checks use the same nutrition sufficiency and retail availability rules. No parallel demand ledger, no changes to payment or bank balances.
- Pawn > Property shows the last automated decision and last retail food job step. Counters show listed edible items, policy-compatible items, affordable/valid transactions, and reachable/reservable items. This information is per-game ephemeral and localized, not saved or sent anywhere.

## Runtime test
1. New or copied colony: create public or private bank with actual silver, fund a colonist, create shop, set price 1 for a public shop or enough balance for a private shop; put all food in the shop. Exclude the owner as buyer. Wait for food bar below 30%; don't draft. Watch selection, walking, purchase, inventory and subsequent vanilla eating. Check physical bank and balances, public/owner proceeds and market history.
2. Repeat with a simple meal then pemmican; test food policy restrictions, forbidden stock, inaccessible room, insufficient funds, a small edible item in inventory, a sufficient meal in inventory and newly available free food. Verify no theft and no forced repeated purchase.
3. If failure persists, open the affected pawn's Property tab and capture the food diagnostics, plus Player.log and the shop window. A diagnostic of no evaluation means need hook/fallback scheduling requires investigation.
4. Retest apparel/drugs, manual shop buys, bank, demand and external trade. Compilation and independent models are not runtime verification.
