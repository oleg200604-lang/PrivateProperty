# v38 — execution, not new market mechanics

## Changes
- An allocated order opens a scoped access check for the exact source area before vanilla forbiddance, reservation and reachability. Vanilla restrictions remain; temporary entry pass is issued only when a delivery job is selected.
- Ingredient orders prefer real stock to speculative production and price inputs from actual eligible stock first. Explicit export inventory may be sold even without autonomous manufacturing enabled. Stalled raw orders can be replaced at an affordable real quote (higher price only in a new workshop input contract, capped at 125% of indexed value).
- A local collection stages the entire batch before charging; failed stage or payment returns goods to the seller. Existing bank obligations use the old `delivered` counter (paid/collected); the new persisted arrival counter advances only after actual placement. One paid batch can be in flight per order. The exact stack can be delivered again without another payment.
- Parent order progress is updated on arrival instead of collection. Paid goods remain the buyer's property on cancellation. Existing saves migrate historical paid counts as legacy arrival counts; v38 cannot reconstruct their physical destinations. External imports retain their existing completion semantics and are not represented as local shipments.
- UI: the delivery column reports arrival, available quantity and in-flight batch; hover for collected/paid count and execution reason. Diagnostics shows last attempted carrier, tick, reason, available stock and hauling eligibility. No new shop type or market mechanism.

## Required game test
1. Keep the existing 10-colonist, two farms, two kitchens, two stores scenario. Enable hauling for each owner's representative; confirm storage filters, budget and permissions. Test from old save and from fresh colony.
2. On accepted rice order with ready stock, verify a delivery job is selected, rice leaves its seller, money moves once, actual rice is deposited in kitchen's ordinary input storage; then cooking bill starts, finished meal is carried to its shop.
3. For an order with no assigned stock, note exact supplier, offered stock and price in Diagnostics. Ensure affordable alternative physical export/farm stock is chosen. If a normal stockpile is not in the same dedicated crop plot, it is not automatically for sale.
4. Save/load when a paid shipment is in flight, then interrupt the carrier before arrival. If the exact paid stack remains intact, a representative can resume without a second bank transfer. If it is consumed, destroyed or merged such that identity cannot be verified, diagnostics says tracking lost; cancel manually if needed (no refund or duplicate charge).
5. Block path, disable hauling, fill destination, manually forbid source, reserve source with another worker, remove funds and verify specific diagnosis and no improper transfer. Test same-owner zero-price transfer, public orders, shop delivery, no double accounting, and external trade as regression.
6. If still blocked, send the Orders and Economy > Diagnostics screenshots, save .rws and Player.log. A successful build alone is not evidence that these Harmony patches, job drivers and save/load behavior work in-game.

## Verification
All Python checks are static/source checks or independent models; the C# test executes the exact production arithmetic helper in isolation. Github Actions builds against reference assemblies. Local RimWorld runtime is unavailable; game execution, save/load, and transaction rollback behavior remain unverified.
