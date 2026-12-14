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
tests/                  xUnit tests for Core
docs/SCORING.md         Ranking rules, shared with the planned web tool
```

## Requirements

- XIVLauncher with Dalamud installed (the plugin builds against
  `%AppData%\XIVLauncher\addon\Hooks\dev\`).
- .NET 10 SDK for the plugin. The Core and tests also build with .NET 8.

## Build

```powershell
dotnet test tests/FarmAdvisor.Core.Tests
dotnet build src/FarmAdvisor -c Release
```

## Load in game

1. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations**, add
   the full path to `src\FarmAdvisor\bin\Release\FarmAdvisor.dll`, and save.
2. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable Farm Advisor.
3. `/farm` opens the window; `/farm config` opens settings.

## Commands

| Command | |
|---|---|
| `/farm` | Toggle the ranking window |
| `/farm config` | Settings: sell world, min sold/day, units cap, node filters |
