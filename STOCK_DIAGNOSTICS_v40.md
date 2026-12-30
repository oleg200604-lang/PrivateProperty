# v40 — stock visibility and read-only demand performance

## In-game report (v39)
Both orders were accepted: 4 vegetarian fine meals and 60 rice, with one authorized hauler for each. The rice order's supplier had no eligible stock; physical rice had been spawned using Dev Mode on the farm. New non-building items with no explicit ownership record are colony property, even if inside private territory. This behavior is intentional to prevent accidental appropriation. A player can explicitly assign the whole stack under Architect → Property → Manage asset → pick rice → pick its intended owner (Hicklin). Do not change the territory's owner to do this. After assigning the stacks, wait for the next order allocation; if an actually harvested item has incorrect ownership, report it separately with the stock diagnosis.

## Changes
- Show physical stacks of every waiting/raw order grouped by item owner, plot, storage role and precise exclusion reason. Distinguishes colony assets from seller assets, forbidden/bank goods, wrong plot, contract-ineligible goods, destination filters and eligible stock. Never automatically transfers ownership.
- Count physically present public/foreign goods in an export cell as physical goods instead of silently excluding them from all stock figures. They still cannot be sold on the owner's export contract without the correct ownership and eligibility.
- Use vanilla spawned per-definition item index for export enumeration instead of scanning all farm/stockpile cells per item definition. Exact existing export eligibility is revalidated.
- One short-lived read-only planning snapshot per uninterrupted demand scan: memoize workshop benches, storage groups, farm crop definitions, raw/recipe potential, physical exports, retail stock, input inventory, FIFO uncommitted stock, input-room checks and input offers/prices. Actual acceptance and delivery use live checks; every later scan builds fresh caches, including false results.
- Avoid reflecting on growing-zone sow settings for every single cell. Cache per zone iteration.
- Report distinct food feasibility checks and their total elapsed milliseconds separately from total demand calculation. No fixed TPS gain is promised; prior v39 sample measured 294.6 ms, requiring in-game comparison.

## Re-test
1. Keep v39/v40 save and same settings. In the existing test, explicitly assign Dev Mode rice stacks to Hicklin. Normal farm storage is eligible for the plot's own crop. Do not auto-reassign any other items.
2. Run until allocation/delivery; inspect whether the rice order shows ready quantities, collected and arrived amounts, and the kitchen begins cooking. If the stock is still ineligible, copy the new physical-stock lines.
3. For a real crop harvest, verify item ownership is assigned to farm owner without player input. Registration of Harmony hooks does not prove runtime ownership.
4. Compare total demand and food-probe timing after several samples (avoid comparing cold first sample with warm steady-state). Repeat with more colonists/mods later.
5. Existing orders, ownership save fields, pricing and transaction behavior are unchanged. Static checks and isolated C# tests are not in-game proof.
