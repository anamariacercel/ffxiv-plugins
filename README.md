# Farm Advisor

A Dalamud plugin for FFXIV that tells you what to gather for market board
gil at your current **Miner, Botanist and Fisher** levels.

It reads your job levels and home world in-game, builds the list of
marketable gatherables from the game's own data, pulls prices and sales
velocity from [Universalis](https://universalis.app), and ranks items by
estimated gil per day. If GatherBuddy is installed, the **Go** button sends
the item to `/gather` or `/gatherfish` to locate the node.

How items are scored: [docs/SCORING.md](docs/SCORING.md).

## Layout

```
src/FarmAdvisor.Core/   Pure logic: models, ranking, Universalis client (net8.0, no Dalamud)
src/FarmAdvisor/        Dalamud plugin: game data, levels, ImGui windows (net10.0)
src/BagAdvisor.Core/    Bag Advisor logic: verdicts, saddlebag stash planner, /itemsort (net8.0)
src/BagAdvisor/         Bag Advisor plugin: reads bags, moves items, ImGui windows (net10.0)
src/SupplyAdvisor.Core/ Supply Advisor logic: recipe walk, bag netting, level/zone checks (net8.0)
src/SupplyAdvisor/      Supply Advisor plugin: game data, missions, bags, ImGui windows (net10.0)
src/LevelAdvisor.Core/  Level Advisor logic: EXP table, leveling route planner, calibration (net8.0)
src/LevelAdvisor/       Level Advisor plugin: nodes and EXP from game data, EXP tracking, ImGui windows (net10.0)
tests/                  xUnit tests for the Core projects
docs/SCORING.md         Ranking rules, shared with the planned web tool
```

## Requirements

- XIVLauncher with Dalamud installed (the plugin builds against
  `%AppData%\XIVLauncher\addon\Hooks\dev\`).
- .NET 10 SDK for the plugin. The Core and tests also build with .NET 8.

## Build

```powershell
dotnet test FarmAdvisor.sln
dotnet build src/FarmAdvisor -c Release
dotnet build src/BagAdvisor -c Release
dotnet build src/SupplyAdvisor -c Release
dotnet build src/LevelAdvisor -c Release
```

## Install from the custom repository

All the plugins install from one custom plugin repository, `repo.json` in
this repo:

1. In game: `/xlsettings` → **Experimental** → **Custom Plugin Repositories**,
   paste `https://raw.githubusercontent.com/<owner>/<repo>/main/repo.json`
   (your GitHub user and repo name), tick it, and save.
2. `/xlplugins` → **All Plugins**: Farm Advisor, Bag Advisor, Supply
   Advisor and Level Advisor appear there. Install the ones you want.

If you also load them as dev plugins (below), remove those paths first: the
same plugin can't be loaded twice.

## Release a new version

Push a version tag:

```powershell
git tag v0.2.0
git push origin v0.2.0
```

The **Release** workflow (`.github/workflows/release.yml`) runs the tests,
builds all the plugins as version 0.2.0.0, attaches `FarmAdvisor.zip`,
`BagAdvisor.zip`, `SupplyAdvisor.zip` and `LevelAdvisor.zip` to a GitHub Release, and commits the
updated `repo.json` to `main` (made by `scripts/make-repo.ps1`). Dalamud then
offers the update in game. The repo must be public, so Dalamud can download
`repo.json` and the zips.

The workflow builds against the current Dalamud release. When Dalamud moves to
a new API level, bump `Dalamud.NET.Sdk` in the plugin `.csproj` files.

## Load in game (development)

1. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations**, add
   the full path to `src\FarmAdvisor\bin\Release\FarmAdvisor.dll`, and save.
2. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable Farm Advisor.
3. `/farm` opens the window; `/farm config` opens settings.

## Commands

| Command | |
|---|---|
| `/farm` | Toggle the ranking window |
| `/farm config` | Settings: sell world, min sold/day, units cap, node filters |

## Bag Advisor

A second plugin in this repo. It reads your inventory, armoury chest and
saddlebag and sorts every item into one of these lists:

| List | Rule |
|---|---|
| Market board | The stack nets at least *Min gil per stack* (default 2,000) after 5% tax, sells at least *Min sold/day*, and beats the vendor. HQ uses HQ prices. |
| Grand Company | Green or blue gear not worth listing: an expert delivery, with the seals it pays. |
| Vendor | Not worth listing, but an NPC pays something. |
| Trash | No market, vendor or seal value. |
| Keep | See below. |

**Always kept**, whatever it is worth:

- gear you're wearing, and the glamour items cast on it
- every piece of every gearset, and the glamour items cast on them
- any piece that is glamoured or dyed
- items the game marks as glamour items
- your keep list

**Also kept:**

- items that can go in the Armoire, and pieces of glamour dresser outfit
  sets (both can be turned off in settings)
- collectables
- usable items (potions, unlocks), and items the game won't let you discard,
  when they have no market value

The saddlebag stash never moves worn or gearset pieces or their glamours
(that would break the gearset), glamoured or dyed pieces, or collectables.

Prices come from Universalis, like Farm Advisor's. The plugin never sells,
turns in or discards anything. It only tells you.

**On the item tooltip.** Hover an item in your inventory, armoury chest or
saddlebag and a small box under the game's tooltip shows the verdict for
that exact copy (HQ or NQ, glamoured or plain): for example "Sell on the
market board, ~12,000 gil" or "KEEP: don't sell, In gearset PLD". Gear you're
wearing always shows Keep. When the plugin can't tell which copy you're
hovering (a retainer's, for example), the box lists the advice for each copy
in your own bags, labelled by bag. Turn it off in settings with *Show the
verdict on item tooltips*. Prices are fetched in the background while you're
logged in, so the box works without the window open.

It also:

- **Sorts** the inventory, armoury chest and saddlebag using the game's own
  `/itemsort` (clear, conditions, execute). Set the conditions in settings,
  for example `category asc, id asc`.
- **Stashes into the saddlebag.** While the saddlebag window is open, it moves
  inventory items into the saddlebag when the saddlebag already holds the same
  item and quality. It tops up a stack when the whole stack fits, otherwise it
  uses an empty slot. One move every 400 ms. It re-reads the bags before each
  move and stops if the saddlebag closes. By default this runs when you open
  the saddlebag. Turn that off in settings to use the button or `/bags stash`
  instead.

The saddlebag is only visible to plugins after you open it once per session.

Load it the same way as Farm Advisor, with
`src\BagAdvisor\bin\Release\BagAdvisor.dll`.

| Command | |
|---|---|
| `/bags` | Toggle the Bag Advisor window |
| `/bags stash` | Stash duplicates into the open saddlebag |
| `/bags config` | Settings: sell world, thresholds, auto-stash, sort conditions, keep list |
| `/bags debug` | Toggle a chat line for each hovered item, showing what the tooltip box sees |

## Supply Advisor

A third plugin. It tells you, before you set out, everything to gather for
today's Grand Company **supply** (crafter) and **provisioning** (gatherer)
missions.

1. **Today's missions.** The day's items are picked by the server, so the
   plugin reads them when the game shows them: open **Timers** (Duty menu →
   Timers) and select *Grand Company Supply & Provisioning Missions*, or talk
   to your Grand Company's Personnel Officer. It remembers the list per
   character until the 20:00 UTC reset. Until then it shows each job's
   possible items (up to three) and can plan for all of them.
2. **Down to the gather step.** Each crafted item is walked through its
   recipe, and every crafted ingredient through its own, until every branch
   ends in something to gather. Crafts that make several at once (rivets,
   for example) count their spares toward later needs.
3. **Minus your bags.** Anything already in your inventory, crystal bag,
   saddlebag (and the premium saddlebag) or armoury chest is used first, at
   every level of the tree: holding an ingot removes the ore for it. Armoury
   pieces in a gearset never count.
4. **Checks.** Every item to gather is flagged when:
   - it's above your Miner, Botanist or Fisher level, or the job isn't unlocked
   - none of its zones has an attuned aetheryte (you haven't reached it yet)
   - it's only on timed nodes, hidden, or starred (needs gathering stats)

   When an item grows in several places, the plugin picks one you can use.

The window has these tabs:

| Tab | |
|---|---|
| Gather | Item, amount, job and level, zone, notes. Red rows you can't gather yet. **Go** sends the item to GatherBuddy if installed. **Buy**, on items NPCs also sell, teleports to a vendor instead; its arrow lists the other vendors. Fish show the bait to use in their zone (and the fish to mooch with, if any); **Bait** teleports to a vendor that sells it. |
| Crystals | Shards, crystals and clusters, kept apart. |
| Buy / other | Ingredients nobody gathers: NPC vendor items and monster drops, with the nearest vendor or the monsters that drop them. **Go** teleports you there and flags the vendor or the monsters on the map; the arrow next to it (or a right-click) picks another vendor or monster. |
| Crafts | The crafts on the way, in order, flagged when above your crafter level. Each row says whether your bags hold its ingredients now: **Ready to craft**, **Can craft 2 of 5 now**, or what's missing, listed under it. **Craft** switches to that job's gearset and opens the recipe in the crafting log; **Buy**, on items NPCs also sell, teleports to a vendor instead; its arrow lists the other vendors. |
| From your bags | What the plan takes from your bags instead. |

**Craft** needs a saved gearset for the job. If the crafting log is open on
another job, it closes it first, since the game won't change job while it's
open. It won't switch mid-synthesis, in combat, while gathering or casting.

The craft status counts what's in your bags now, row by row: two rows that
use the same ingredient can both read as ready when you only hold enough for one.

**Buy** (Gather and Crafts) and **Go** (Buy / other) teleport to the nearest attuned aetheryte (it costs gil,
as usual) and puts the map flag on the vendor or the monsters; if you're already
in that zone it only sets the flag. A monster's spot comes from where players
have seen it ([Teamcraft](https://ffxivteamcraft.com)'s monster data, about
10 MB, downloaded once and refreshed weekly): the sightings in its zone are
grouped into camps, and the flag goes on a real sighting in the middle of the
biggest camp. Monsters nobody reported fall back to the area the Hunting Log
names (Bluefog, Raincatcher Gully...), flagged at that area's map label and shown
with a `~`; that is only roughly where they are. Monsters with neither get a
teleport to their zone and no flag. Where vendors stand and which monsters drop
what isn't in the game's own data, so it is looked up once per item, and once per
monster, from [Garland Tools](https://www.garlandtools.org) (only item and monster
ids are sent). Garland's own monster coordinates aren't used: they average every
spawn point, so for a monster with several camps they land between them. Drops
inside dungeons and from quest-only monsters are listed but not offered.

**Outside the window: right-click menu and tooltips.** Right-click an item in
the crafting log (the recipe or an ingredient), its material list, your bags,
item search, a chat link or Timers, and a **Find source** entry lists the vendors
and monsters for it; pick one to teleport and flag it, as **Go** does. On a craft
(Boar Leather) it is **Find materials** and lists the ones you buy or farm
(Boar Hide). On a fish, **Buy bait** names the bait and lists its vendors. A
game tooltip can't hold a button (it closes when the mouse moves), so the
tooltip gets a small box beside it instead, with the best places and the bait.
Both can be turned off in settings. Only crafting materials and fish are looked up.

In the mission list, untick **Plan** to leave a job out (remembered), and tick
**Done** once you've turned it in (clears at the reset). Missions are never
turned in for you: apart from the **Craft**, **Go**, **Buy** and **Bait** buttons and the right-click entries, the plugin only reads.

**On a Steam Deck, or without a mouse.** Nothing in the window needs hover or
right-click: what used to be in tooltips is written in the rows, and every
right-click list also opens from an arrow button. *Larger buttons and rows*
(on by default, in settings) makes everything easier to hit with a touch screen,
trackpad or controller, and column widths follow Dalamud's *Global Font Scale*.
To drive it with the controller: `/xlsettings` → **Look & Feel**, turn on the
gamepad option ("toggle between game and plugin navigation via L1+L3"), then
press L1+L3 to move between the game and plugin windows. A `/gcsupply` macro on
the cross hotbar opens the window without typing.

The saddlebag is only visible to plugins after you open it once per session.

Load it the same way, with `src\SupplyAdvisor\bin\Release\SupplyAdvisor.dll`.

| Command | |
|---|---|
| `/gcsupply` | Toggle the Supply Advisor window |
| `/gcsupply config` | Settings: count the armoury chest, plan all possible items, larger buttons and rows, right-click entries, tooltip box |
| `/gcsupply debug` | Write what the supply and Timers windows show to the log (`/xllog`) |

## Level Advisor

A fourth plugin. It plans the fastest way to level your **Miner, Botanist and
Fisher** from your current level and EXP, a few levels at a time (5 by
default; the arrows next to *Plan to level* change it).

Each gatherer has a tab, opened on the job you're on. The plan is a list of
steps:

1. **Today's Grand Company provisioning mission**, first: one turn-in is worth
   from a few levels (below 50) to about a third of a level (at 90+), far more
   than the same time spent gathering. The step says how many to gather and
   where, the EXP of the turn-in (HQ pays double), and how far it takes you.
   **Go** takes you to the item, **Turn in** to your Grand Company's city. If
   you already hold the items, it says so.
2. **Then a run of spots.** For each stretch of levels: the item to gather (the
   highest level you can), where, about how many gathers and node visits, how
   long, and the level you reach before moving on. It only changes zones when
   the new zone saves more time over the next few levels than a teleport costs
   (about 90 seconds; turn *Fewer zone changes* off to always move to the best
   spot). **Go** teleports to the attuned aetheryte nearest the spot and puts
   the map flag on it; the arrow next to it picks another aetheryte. In the
   zone already, it only sets the flag. **Find** sends the item to GatherBuddy
   if it's installed (for fish, GatherBuddy also gives the bait).

Below the steps, the plan points out a faster spot in a zone you haven't
attuned yet, and a tip for your level.

**Where the numbers come from.** The game's own tables: EXP to the next level
(ParamGrow), EXP for one gather of an item of each level (GatheringExp), and
the mission rewards (GCSupplyDutyReward), so they follow every patch. A gather
counts once however many items it gives. Rested EXP adds 50% until it runs
out. Only regular nodes are used: timed, hidden, starred and quest-only items
are left out. A node's level is the top of its five-level band (a Lv 25 node
holds items of level 21 to 25), so it opens four levels before its own. For
fishing, a cast catches whatever bites, so a hole counts its middle fish.
Times assume about 3.5 seconds a gather, 15 seconds between nodes and 30
seconds a fish.

**It learns your real EXP.** While you gather, it watches your EXP and what
lands in your bags, and compares each gather with the table (rested bonus taken
out). After 5 gathers on a job, the plan counts with the median of what you
really get ("Your gathers give 104% of the EXP table"). Turn it off or forget
the measurements in settings. Gathers it can't match to one item (collectables,
quests, leves) aren't measured.

**Also in the tab:** EXP per hour over the last 15 minutes and the time to the
next level, and a warning when the job's gearset averages 8 or more levels
below the job (newer gear gathers more and more HQ, which doubles mission EXP).

**Grand Company missions tab:** what today's supply and provisioning mission is
worth to every crafter and gatherer: the item, how many you hold, the EXP (NQ
and HQ) and how many levels that is from where you are. A job's mission is
ticked done by itself when the plugin sees the turn-in's EXP while the Grand
Company window is open (or tick it yourself). The day's items are read like
Supply Advisor reads them: open Timers (Duty menu → Timers) and select
*Grand Company Supply & Provisioning Missions*, or talk to your Personnel
Officer. Until then each job shows the items its level can be asked for.
Supply Advisor plans the materials for the crafted ones.

Like Supply Advisor's, the window works on a Steam Deck or with a controller:
*Larger buttons and rows* is on by default, and every list opens from an arrow.
The plugin only teleports and sets the map flag when you press a button, and
otherwise only reads.

Load it the same way, with `src\LevelAdvisor\bin\Release\LevelAdvisor.dll`.

| Command | |
|---|---|
| `/leveling` | Toggle the Level Advisor window |
| `/leveling config` | Settings: levels ahead, fewer zone changes, extra EXP %, EXP measurement, larger buttons |
