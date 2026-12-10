# Eternal Hall

An island of your own beyond the edge of the world, and a main world that can be torn down and made new without
losing it.

A player can have an island for each boss biome, out past the world's rim where nothing else reaches. Build your
hall there, and it stays. An admin can then give the main world a fresh seed, and everyone keeps their islands, their
characters and what they built on them.

[![discord logo](https://i.imgur.com/uE6umQE.png)](https://discord.gg/Dmr9PQTy9m) [![github logo](https://i.imgur.com/lvbP5OF.png)](https://github.com/MidnightsFX/Valheim-Eternal-Hall)

![A Meadows island seen from the sea](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/hero.jpg?raw=true)

## Features
- **Islands of your own.** One for each boss biome, about twenty zones of land each, ringed by sea that ends at the
  edge of the world.
- **Real biomes.** Each island has its biome's terrain, trees, plants, creatures and weather.
- **A safe place to build.** Islands sit outside the main world, so nothing that happens to the main world touches
  them.
- **A fresh world when you want one.** Admins can give the main world a new seed. Islands, characters, boss trophies
  and tombstones carry over.
- **The Rune of Returning.** A craftable amulet that takes you to your island, or to an anchor you have found, and
  back to where you were.
- **Anchors.** Rare standing stones scattered through the main world. Attune to one and your rune can take you there.
- **Works with other mods.** Clans uses it for clan halls, and Aesir Lineage's shrines can give you an island of your
  own.

## The islands
Each island is a piece of one biome, set in its own patch of ocean beyond the world's rim. A runestone monument stands
at its centre. Here is what each one can look like:

|  |  |
| :-: | :-: |
| ![A Meadows island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/meadows.jpg?raw=true)<br>**Meadows** · Eikthyr | ![A Black Forest island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/blackforest.jpg?raw=true)<br>**Black Forest** · The Elder |
| ![A Swamp island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/swamp.jpg?raw=true)<br>**Swamp** · Bonemass | ![A Mountain island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/mountain.jpg?raw=true)<br>**Mountain** · Moder |
| ![A Plains island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/plains.jpg?raw=true)<br>**Plains** · Yagluth | ![A Mistlands island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/mistlands.jpg?raw=true)<br>**Mistlands** · The Queen |
| ![An Ashlands island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/ashlands.jpg?raw=true)<br>**Ashlands** · Fader | ![The monument on a Swamp island](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/islands/monument.jpg?raw=true)<br>The monument at an island's centre |

- An island has its biome's land, vegetation, creatures and weather, and nothing else but its monument. A server can
  also give new islands a few of the biome's dungeons, camps and ruins (`Locations Per Island`).
- An Ashlands island is mostly mainland, ringed by a shallow lava sea full of the Ashlands' spikes.
- The land reaches about 160 m from the monument to the shore (`Land Radius`), plenty for a large base.
- Islands are per player: yours is yours alone. To visit a friend's island, build a portal.
- Beds work on islands as anywhere else, so you can make an island your home.
- Islands close enough to the world show on the minimap.

## Getting to your island
How players reach their islands is up to the server:

- **By boss stone**, when an admin turns on `Boss Stone Travel` (it is off by default). Hang a boss's trophy on its
  stone at the Sacrificial Stones, then **use** the stone to travel to your island of that boss's biome. It is made for
  you the first time.

  | Boss | Island |
  | --- | --- |
  | Eikthyr | Meadows |
  | The Elder | Black Forest |
  | Bonemass | Swamp |
  | Moder | Mountain |
  | Yagluth | Plains |
  | The Queen | Mistlands |
  | Fader | Ashlands |

  With `Require Personal Boss Kill` on, you must have defeated that boss yourself, not just found its trophy hung.
- **From another mod**, such as Clans, which gives every clan a hall on an island.
- **From an admin**, with `eh-island-goto`.

To go back, **use the monument** at the island's centre. It takes you to the boss stone that opened the island (or to
the Sacrificial Stones). On an island another mod gave out, that mod may decide what the monument does.

## The Rune of Returning
An amulet set with Raidho, the rune of the journey, that takes you to your island, or to an anchor, and back again.

- **Make it** at a workbench from a Hard antler, 3 Ectoplasm, 10 Stone and a Troll trophy.
- **Use it** and the rune starts to pull. A few seconds later you are on your island, or beside your anchor. Taking
  any damage while it pulls breaks the pull.
- **It glows** once it has taken you there: it remembers where you were. Use it again to go back to that spot, and the
  glow fades.
- **Transference Sickness.** That round trip leaves you unsettled for five minutes, and no rune will work for you
  until it passes. Logging out does not cure it.
- **Choose where it goes** by holding your Alt Place key (Left Shift by default) as you use it: a list of your
  islands, and of the anchors you are attuned to with how far away each one is. The rune only goes to islands you own
  and anchors you have found; with neither, it has nowhere to take you.
- **Carry anything.** By default ores and metals go through with you. A server can make the rune follow portal rules.
- After a fresh main world, a rune that remembers a place in the old world forgets it.

## Anchors
Weathered standing stones with a hole through them, rare and far apart, in every biome of the main world but the Deep
North. A dim light glimmers in the hole.

![An anchor stone by day, and lit at night for a player attuned to it](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/docs/images/anchor.jpg?raw=true)

- **Attune** to one by using it. Its light brightens for you, a pin goes on your map, and your Rune of Returning can
  now take you there, the same way it takes you to your island: the same pull, the same way back, the same sickness.
- **Each player attunes for themselves.** Finding an anchor is the point, so you have to stand beside it yourself.
- **A world has about 20**, at least 800 m apart (`Anchors Per World`, `Min Distance`).
- **A fresh main world takes them.** When an admin remakes the main world, its anchors go with it, and so does every
  attunement. The new world has new anchors in new places, waiting to be found.
- **A world made before anchors existed** gets them where it next generates its locations: an admin can run `genloc`,
  which places them in land nobody has explored yet, or they arrive with the next fresh main world.

## A fresh main world
An admin can replace the main world with a new one: `eh-regen <seed> confirm`, or `eh-regen random confirm`. It
happens the next time the server starts. The save is backed up first, the seed changes, and everything outside the
islands is cleared, so the main world generates fresh.

What carries over:
- every island, and everything built on it;
- every character, with their inventory and skills;
- boss trophies hung at the Sacrificial Stones, which are hung again on the new ones, so island travel keeps working;
- tombstones left in the main world, which are moved next to the new Sacrificial Stones;
- world progress, such as bosses defeated, unless `Reset Global Keys` is on.

What resets: when a player first joins the new world, their map of the main world, their logout spot and any bed
outside the islands are cleared. The old world's anchors are gone, and so is everyone's attunement to them.

## Settings
Server settings, in `BepInEx/config/MidnightsFX.EternalHall.cfg`, are synced to everyone who joins.

| Setting | Default | What it does |
| --- | --- | --- |
| **Islands** | | |
| `Boss Stone Travel` | off | Using an activated boss stone takes you to your island of its biome |
| `Enabled Boss Islands` | all seven | Which boss stones open an island |
| `Land Radius` | 160 | Meters of land around the monument, for new islands |
| `Locations Per Island` | 0 | Dungeons, camps and ruins of its biome placed on each new island |
| `Location Allow List`, `Location Deny List` | | Which of those may be placed. Boss altars and traders are always left out |
| `Require Personal Boss Kill` | off | A boss stone only opens an island for players who defeated that boss |
| **Rune of Returning** | | |
| `Enabled` | on | The rune can be made, and runes work |
| `Recipe` | `HardAntler:1,Ectoplasm:3,Stone:10,TrophyFrostTroll:1` | What it costs at a workbench |
| `Activation Seconds` | 5 | How long the rune pulls before it takes you away |
| `Item Rules` | `Everything` | `Everything`, or `PortalRules` to turn away what a portal would |
| `Transference Sickness`, `Sickness Seconds` | on, 300 | Whether a round trip makes you sick, and for how long |
| **Anchors** | | |
| `Enabled` | on | Anchors are placed in new worlds and can be attuned to |
| `Anchors Per World` | 20 | How many a newly generated world gets |
| `Min Distance` | 800 | Meters between anchors |
| `Map Pin` | on | Attuning to an anchor puts a pin on your map |
| **World Regeneration** | | |
| `Backup Before Regen` | on | Backs the world up before it is regenerated, to `BepInEx/config/EternalHall/Backups` |
| `Shutdown After Request` | off | The server shuts down after `eh-regen`, so a host that restarts on its own applies it at once |
| `Preserve Tombstones` | on | Main world tombstones carry over to the new Sacrificial Stones |
| `Reset Global Keys` | off | A new world also forgets which bosses were defeated |

## Commands
For admins, in the console (F5).

| Command | Does |
| --- | --- |
| `eh-help` | Lists these commands |
| `eh-islands` | Lists every island, with the mod that holds it for islands other mods gave out |
| `eh-island-goto <boss or biome> [owner]` | Travels to an island; with no owner, your own, made if needed |
| `eh-regen <seed or random> confirm` | Schedules a fresh main world for the next server start |
| `eh-regen cancel`, `eh-regen status` | Cancels it, or shows what is scheduled |

## For mod authors
Other mods can give out islands of any biome, held by something other than a player (Clans uses this for clan halls),
and clear their own data when the main world is regenerated. See
[`API/README.md`](https://github.com/MidnightsFX/Valheim-Eternal-Hall/blob/main/EternalHall/API/README.md).

## Good to know
- Eternal Hall must be installed on the server and on every client.
- Island data is kept next to the world save, in `<world>.eternalhall.yaml` (for a world saved to the cloud, in
  `BepInEx/config/EternalHall/SavedData`). Every island's monument also keeps a copy, so if that file is lost the
  islands are rebuilt from the world. Who is attuned to which anchor is kept there too.
- `Anchors Per World` and `Min Distance` take effect after a restart, for worlds whose locations are generated from
  then on.
- Mods that change world generation, such as Expand World Data with its world rules on, still shape the main world;
  islands keep their own biome, weather and map colour.
- Valheim Community Patch needs version 0.40.1 or later. Older versions give players on an island the Ocean's biome
  and weather.
