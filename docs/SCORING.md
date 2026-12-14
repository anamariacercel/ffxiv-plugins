# Scoring: what to farm

How the advisor ranks gatherable items. The Dalamud plugin implements this in
`src/FarmAdvisor.Core/FarmRanker.cs`; the planned "What to farm" tab in the
UniversalisScanner web app must follow the same rules so both give the same answer.

## Inputs

- **Catalog**: every marketable item (tradable, has a market board category)
  that Miner, Botanist or Fisher can gather, with its required level, stars,
  and whether it's hidden or only on timed nodes. The plugin reads it from the
  game sheets (`GatheringPoint` → `GatheringPointBase` → `GatheringItem`,
  `FishParameter`, `SpearfishingItem`); the web tool would read the same sheets
  from XIVAPI v2.
- **Levels**: your MIN/BTN/FSH levels. The plugin reads them in-game; the web
  tool asks for them.
- **Market**: Universalis `GET /api/v2/aggregated/{world}/{ids}` (≤100 ids per call),
  NQ, world-level numbers only (gathered items have no HQ since Endwalker):
  `minListing.world.price`, `averageSalePrice.world.price`,
  `dailySaleVelocity.world.quantity`.

## Eligibility

An item is considered when all of these hold:

1. Its level ≤ your level in that job.
2. It isn't timed-node-only, unless "include timed nodes" is on.
   (An item counts as timed-node-only if every node it appears on is unspoiled,
   legendary or ephemeral. Ocean fishing catches count as timed too: they're
   level 1 but only caught on the boat, which sails every two hours.)
3. It isn't hidden-only, unless "include hidden" is on (on by default).
4. It has no stars, unless "include starred" is on. Stars mean stat gates the
   level check can't see.
5. It sells at least **min sold/day** units on the world (default 1).

## Sell price

Same bait rule as the flip scanner's reference price:

| Situation | Price used |
|---|---|
| Live listing ≤ 5× average sale price | Live listing (what you'd undercut) |
| Live listing > 5× average sale price | Average sale price (listing is bait) |
| No live listing | Average sale price (you'd be the only seller) |
| Neither | Item dropped |

## Score

```
sellableUnitsPerDay = min(dailySaleVelocity, maxUnitsPerDay)   // default cap 500
gilPerDay           = price × 0.95 × sellableUnitsPerDay       // 5% market tax
```

Sorted by `gilPerDay`, highest first.

**Why the cap:** daily velocity is the whole world's demand. Cheap mats that sell
20,000 a day would otherwise win on volume no single gatherer could produce or
sell. The cap is the share one player can realistically move in a day; raise it
if you farm in bulk.

## Not modelled yet

- Gathering speed (items per hour differs a lot between nodes and jobs).
- Competition: how many other sellers are listed, and how deep the undercut war is.
- Big-fish windows (weather and time). Fish are treated as always available.
- Crafting (planned v2: sell price minus cheapest material cost).
