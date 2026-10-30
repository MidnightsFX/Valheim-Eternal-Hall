# EternalHall

Personal boss islands beyond the edge of the world, and a way to give the main world a fresh seed without losing them.

## Features

### Boss islands
- With **Boss Stone Travel** turned on (it is off by default), hang a boss trophy at the Sacrificial Stones, then **Use** the boss stone to travel to *your own* island of that boss's biome:
  Eikthyr: Meadows, The Elder: Black Forest, Bonemass: Swamp, Moder: Mountain, Yagluth: Plains, The Queen: Mistlands, Fader: Ashlands.
  With it off, the boss stones stay vanilla and islands come from admins or other mods.
- Each island is about 20 zones of buildable land. It uses real terrain for its biome, plus that biome's vegetation, creatures, weather and a few of its points of interest (dungeons, camps, ruins).
- Each island is ringed by ocean that ends in a drop off the edge of the world, just like the main world's rim.
- A monument at the centre of every island returns you to the boss stone that opened it.
- Islands are per player. Visit a friend's island through an ordinary portal.
- Respawning is vanilla: a bed works anywhere, islands included, and the Sacrificial Stones are the fallback.
- Islands inside the minimap's area show up on the map.

### World regeneration
- `eh-regen <seed|random> confirm` (admin) schedules a new main world for the next server start.
- On that start the save is backed up, the seed changes, and everything outside the islands is cleared. The main world then generates fresh.
- These carry over:
  - islands and everything built on them;
  - characters;
  - world progression keys (optional);
  - main world tombstones, which are moved next to the new Sacrificial Stones.
- Trophies hung at the old Sacrificial Stones are re-hung on the new ones, so island travel keeps working.
- When a player first joins the regenerated world, their main world map, logout point and bed spawn are reset.

### Islands for other mods
- Other mods can give out islands of a chosen biome, held by something other than a player, such as a clan's hall. Clans uses this for clan halls.
- Mod authors: see `API/README.md` in the source repository.

## Commands
- `eh-islands`: list islands, with the owning mod's key for islands other mods gave out (admin).
- `eh-island-goto <boss|biome> [owner]`: travel to an island; with no owner, your own, created if needed (admin).
- `eh-regen <seed|random> confirm`, `eh-regen cancel`, `eh-regen status` (admin).

## Notes
- The mod is required on the server and every client.
- Island data lives beside the world save in `<world>.eternalhall.yaml`. Each island monument also keeps a copy, so a lost file is rebuilt from the world.
- Mods that change world generation, such as Expand World Data with its world rules on, still shape the main world; islands keep their own biome, weather and map color. Valheim Community Patch needs 0.40.1 or later, or players on an island get Ocean as their biome and weather.
