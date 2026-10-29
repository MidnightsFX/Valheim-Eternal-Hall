# EternalHall: design, status and handoff

This document is the complete plan and the current state of the work. Anyone picking it up on another machine should be able to continue from here without the original session.

**State as of 2026-10-29 (second session, Windows).** All code is written and the solution builds with 0 errors (Debug) against the current game, and the build deploys to the Gale `Modtest` profile. **Nothing has been run in the game yet.** Two risks from section 7 were settled from game data instead; one of them turned out real and is now handled by `IslandWater.cs`.

---

## 1. The original request

> Lets build out a new plugin in this repo using my template JotunnTemplatePlugin.
>
> The high level functions of this plugin will be as follows:
> - A space, outside of the typical world area (massively above, below, right or left). Which will allow building.
> - A way to teleport back to the main part of the world after dying.
> - A way to reset/regenerate large portions of the map
>
> For this first edition lets work on building a floating island either massively above or to the right/left of the world.
>
> This floating islands would be generated as relatively small spaces only ~20 chunks of buildable space, with a buffer around them of water, flowing off the edge, similar to the main worldspace.
>
> Each Island would be a singular biome, with full generation details for that biome.
>
> Each island would get a monument in the center of the island that would be linked to its related boss stone. Interacting with the boss stone at the standing stones, after hanging the boss head for that boss would allow a player to teleport to that island.
>
> The islands should be player specific, but a player could always travel to another players island by traveling through a normal portal.
>
> The second part of this is building a system to change the world seed and regenerate the world (would need to re-link the standing stones once placed so players can teleport back to that.)

### Decisions the user made during planning
- **Scope:** build both the islands and the seed change / regeneration in this pass.
- **Respawn:** vanilla. A bed works anywhere, islands included; if it can't be found, the player falls back to the Sacrificial Stones. The monument is the way back from an island.
- **Regeneration wipes main world builds.** Islands are the permanent home. What carries over: islands, player profiles, global keys, and the boss trophies at the stones.

---

## 2. Findings that shape the design

These come from decompiling `assembly_valheim.dll`; see section 9 for how.

### Islands go horizontally outside the world, not above it
- **Not above.** Zones are keyed by x/z only, `ZoneSystem.GetZonePos` puts y = 0, and water at 30m is hard-coded in many places, so a vertical offset can't work.
- **Not too far out.** `ZoneSystem.SectorToIndex` maps every zone beyond ±256 zones (±16,352m) into sector 0, and `ZNet` builds `new ZDOMan(512)`. Past that line every object shares one bucket, and every far player would load all of them.
- **The resulting band:** at least about 10.8km from the origin (the main world's ocean ends at 10,500m), and within ±16,256m on each axis.
- **Minimap coverage:** the vanilla minimap texture spans about ±12,288m. Islands inside that are drawn on the map automatically.

### Vanilla treats far coordinates as world edge
- `WorldGenerator.GetBiome` checks `IsAshlands` and `IsDeepnorth` before it checks for ocean, so far points come back as AshLands or DeepNorth.
- `GetBiomeHeight` returns -400 when the distance from the origin exceeds 10,500.
- `GetBiomeSector` clamps to the 2048² alt-biome grid.
- **Everything in this path must be thread-safe:** `HeightmapBuilder` calls `GetBiomeSector`, `GetBiome` and `GetBiomeHeight` on a worker thread.

### Generation is split between server and clients
- **The server places objects:** `ZoneSystem.SpawnZone` runs in `SpawnMode.Full` for local zones and `Ghost` for peers' zones; clients use `SpawnMode.Client`.
- **Clients build terrain themselves** from `WorldGenerator`.
- **Consequence:** every machine needs the island registry before it builds terrain near an island. The mod is required everywhere (`NetworkCompatibility(EveryoneMustHaveMod, Minor)`).

### Boss stones
- **Prefabs:** `BossStone_Eikthyr`, `_TheElder`, `_Bonemass`, `_DragonQueen`, `_Yagluth`, `_TheQueen`, `_Fader`.
- **Activation:** a `BossStone` has a child `ItemStand`, and `BossStone.IsActivated()` reports whether a trophy is hung.
- **Free input:** `ItemStand.Interact(user, hold, alt)` ignores `alt` on boss stones, so Shift+E is free to use.
- **Trophy storage:** `ItemStand` uses `m_netViewOverride`, which should make the trophy live on the boss stone's own ZDO (`ZDOVars.s_item`, `s_variant`, `s_quality`). **This is not verified in game; see the risks in section 7.**

### Respawn and teleporting
- **Respawn:** `Game.FindSpawnPoint` already handles a bed at any distance (it moves the reference position there and waits for the area to load). The fallback is the `StartTemple` location icon.
- **Teleporting:** `Player.TeleportTo(pos, rot, distantTeleport: true)` waits for the area to load and finds the floor.

### The world seed
- **Server:** `ZNet.Awake` calls `WorldGenerator.Initialize(m_world)`. Later, `ServerLoadWorld` runs in this order:
  1. `LoadWorld()` (or `LoadOldWorld()`)
  2. `AltBiomeWorldData.VerifyBiomeData`, which always rebuilds the alt-biome data from the generator
  3. `ZoneSystem.GenerateLocationsIfNeeded`
- **Clients** only receive the seed in `RPC_PeerInfo`, so a seed change needs a restart or reconnect.
- **The `.fwl` file** (which holds the seed) is written by the normal world save thread from the in-memory `m_world`.

### Island terrain has to ignore the world seed
- The per-biome height functions use the noise offsets `m_offset0` to `m_offset4`, which come from the seed.
- Islands therefore use a **second `WorldGenerator`** seeded with a fixed island noise seed that is stored in the registry. A regeneration then leaves island terrain unchanged.

### Code that measures distance from the origin
These all need an island-aware equivalent:
- `Player.EdgeOfWorldKill` (push past 10,420m, death below y = -10)
- `Ship.ApplyEdgeForce`
- `WaterVolume.GetWaterSurface` (water drops 100m past 10,500m)
- `EnvMan.UpdateWind` (forced outward wind past 10,000m)
- the `Utils.LengthXZ` vegetation filter in `ZoneSystem.PlaceVegetation`

---

## 3. Design as implemented

### Layout: `modules/Islands/IslandLayout.cs`
- **Slot grid.** Islands sit on a square grid of slots, 640m each (10×10 zones), with slot (i, j) centred at (i·640, j·640).
- **Which slots count.** A slot qualifies if its nearest point is at least 10,800m from the origin and its far edge is within ±16,256m.
- **Allocation order:**
  1. slots that sit wholly inside the minimap area (±12,288m);
  2. then by distance from the origin;
  3. then by angle.
- **Capacity:** about 2,000 slots in total.
- **Thread-safe lookup.** `IslandSnapshot` is immutable and published with `Volatile.Write`.
  - `TryGetIsland(x, z)` rejects anything within 10,500m of the origin first.
  - It then does an O(1) dictionary lookup by slot key.
- **Rim.** The rim radius is `slotSize/2 - 40`, which is 280m. Beyond the rim the slot is void.
  - This leaves 80m of void between neighbouring rims. That is wider than a 64m zone, which `IslandWater` needs, because it draws each zone's water as one island's sea or as void. It was 296m (`- 24`) until the second session.

### Data: `IslandData.cs` and `IslandRegistry.cs`
- **`IslandRecord`** fields: `Id`, `OwnerId` (the PlayerProfile player ID), `OwnerName`, `Biome`, `SlotX`, `SlotZ`, `Seed`, `VirtualX`, `VirtualZ`, `LandRadius`, `CreatedUtcTicks`.
  - Each island stores its own land radius, so changing the config never reshapes an existing island.
- **`IslandRegistryData`** fields:
  - `SlotSize`, `IslandNoiseSeed` and `NextId`;
  - `WorldGeneration`, a counter bumped by each regeneration;
  - `Islands`;
  - `BossStones`: the last known position of each stone, keyed by stone prefab;
  - `PendingRegen`, `PendingTrophies` and `PendingTombstones`.
- **Persistence (server only).** The registry is YAML in a sidecar file, `<SaveSystem worlds root>/<world>.eternalhall.yaml`.
  - For cloud-sourced worlds it goes to `BepInEx/config/EternalHall/SavedData/` instead.
  - It is loaded in a `ZNet.Awake` prefix and saved in a `ZNet.SaveWorld` postfix.
- **Allocation.** `GetOrCreate(ownerId, name, biome)` keeps one island per (owner, biome) and takes the next free slot.
- **Self-heal.**
  - Each monument ZDO stores the full island record, including the island noise seed and slot size.
  - After load, `IslandPopulation.RecoverFromMonuments` scans monument ZDOs and re-adds any island missing from the registry.
  - When the registry is empty, it adopts the monuments' noise seed and slot size, because a fresh registry would have rolled new ones.
- **Network format.** `WriteSnapshot` and `ApplyFromServer` send a versioned ZPackage carrying every island and every boss stone position.

### Terrain: `IslandTerrain.cs` and `WorldGenPatches.cs`
- **Island generator.** `IslandTerrain.Generator` is a `new WorldGenerator(World{ m_seed = IslandNoiseSeed, m_menu = true })`.
  - `m_menu = true` skips river and lake pregeneration; it is reset to `false` immediately after construction.
  - The generator is built on the main thread, and the `UnityEngine.Random` state is restored afterwards.
- **Virtual coordinates.** An island point at local offset (lx, lz) is sampled at `island.Virtual + (lx, lz)` on the island generator. This uses vanilla's real per-biome height code.
  - Each island gets a random virtual centre within ±4,000m of the origin.
  - **AshLands islands** are anchored at (±1,500, -9,300 ±100), inside the Ashlands ring. This is what makes the lava and relief masks work.
- **Island context.** While an island is being sampled, a `[ThreadStatic]` field holds it, and the `GetBaseHeight` prefix (island generator only) returns the island shape instead of the continent shape.
  - **Coast:** the land radius × (0.82 + 0.36 × Perlin noise around the circle).
  - **Beach:** a blend 24m wide.
  - **Target base height by biome** (raw units; water is 0.15, multiply by 200 for meters):

    | Biome | Target |
    |---|---|
    | Mountain | 0.3 + 0.32 × inland |
    | BlackForest | 0.24 |
    | DeepNorth | 0.13 |
    | Mistlands | 0.19 |
    | Everything else | 0.21 |

  - Plus a gentle rolling noise term.
- **Final height (meters).** Blend from the ocean floor (16m at the shore down to -20m at the rim) up to the biome height, using the land mask. Past the rim, drop to -400 over 8m.
- **Rivers.** The island generator has no rivers because its river data is empty.
- **Patches.** Every patch checks `IslandLayout` first and falls through to vanilla outside island slots.
  - **`GetBiome`** (the float overload, main generator only): returns the island biome inside the rim and Ocean in the void.
  - **`GetBiomeHeight`** (main generator only): returns `IslandTerrain.GetHeight` and passes the colour mask through.
  - **`GetBaseHeight`:** island generator only, and only while the sampling context is set.
  - **`GetBiomeSector`** (float and Vector3 overloads): returns a cached `new BiomeSector(null, biome)` per biome. This feeds heightmap corner biomes, weather, spawns and vegetation.
  - **`IsAshlands` / `IsDeepnorth` / `GetAshlandsOceanGradient` / `DeepNorthWaveFade`:** answer according to the island's biome. Only an Ashlands island gets the boiling sea.

### Island edge: `EdgePatches.cs`
- **Edge rules from the island centre.** `Player.EdgeOfWorldKill`, `Ship.ApplyEdgeForce` and `EnvMan.UpdateWind` are replaced inside island slots with versions measured from the island centre.
  - The push starts at the rim minus 80m and ends at the rim.
  - Death below y = -10 is unchanged.
- **Water surface.** The `WaterVolume.GetWaterSurface` postfix undoes vanilla's -100m drop inside the rim. The void beyond the rim keeps the drop.

### Island water drawing: `IslandWater.cs`
- **Why.** The water shader keeps its own copy of the world edge, set as material properties rather than in code. Every water material (sea, far-water LOD, dungeon, hot tub) has:
  - `_WaterEdge = 10500`: the shader lowers the surface past this distance from the origin. Expand World Size moves this same property to move the visible edge.
  - `_AshlandsDistance = 12000` and `_AshlandsYOffset = 4000`: the shader blends to Ashlands colours past vanilla's Ashlands ring, the same one `WorldGenerator.IsAshlands` uses.
  - Without a fix, every island's sea would be drawn 100m down with its floor showing, and islands in the south or far out would be tinted red, while the physics kept them afloat at 30m.
- **Zone sea.** A `WaterVolume.SetupMaterial` postfix sets a `MaterialPropertyBlock` on the water renderer:
  - `_WaterEdge` = 1,000,000, so the shader never drops it;
  - each normal and `_Ashlands*` colour pair is made equal, taking the Ashlands pair for an Ashlands island and the normal pair otherwise.
  - Vanilla's `Water` component reads the block before writing its draw distance into it, so both survive.
- **Which water.**
  - Sea water (no forced depth) is drawn as sea when any part of its zone lies inside an island's rim. The shader only measures from the origin, so the drawn edge follows zones, up to one zone outside the round rim. Things pushed off the island sink through flat-looking water in that strip.
  - Water with a forced depth (pools, hot tubs, dungeon water) follows whichever island slot it stands in.
- **Far water.** An `EnvMan.Update` postfix applies the same block to `_Environment/WaterPlane/watersurface` while the camera is in an island slot, and clears it otherwise. From an island, the void past the loaded zones therefore looks like open sea.
- **New islands.** `IslandClientRefresh.OnSnapshotChanged` calls `RefreshLoadedWater()`, so zones loaded before an island arrived are redrawn as sea.

### Population: `IslandPopulation.cs` and `IslandMonument.cs`
- **Monument prefab.**
  - Built on `PrefabManager.OnVanillaPrefabsAvailable` by cloning `EH_IslandMonument` from the first runestone that exists: `Vegvisir_Eikthyr`, `Vegvisir_DragonQueen`, `Vegvisir_Fader` or `Vegvisir_placeofmystery`. If none exists, it falls back to an empty prefab.
  - The `Vegvisir` component is removed, an `IslandMonument` component (`Hoverable` and `Interactable`) is added, and the ZNetView is made persistent.
- **Monument location.** The prefab is wrapped in a Jotunn `CustomLocation` named `EH_IslandMonumentLocation`.
  - `Quantity = 0`, so vanilla never places it.
  - `ClearArea` with a 12m exterior radius keeps vegetation off it.
- **Registering locations.** When an island is created, the server calls the private `ZoneSystem.RegisterLocation` for:
  - the monument at the island centre;
  - `LocationsPerIsland` (default 4) vanilla locations for that biome.
    - **Eligible:** enabled, quantity > 0, not unique, not snap-to-water, and not on the deny list.
    - **Selection:** weighted by √quantity and distinct where possible.
    - **Placement:** in inland zones outside the monument's 3×3, subject to the location's altitude limits.
  - Vanilla's `PlaceLocations` spawns all of these when a zone first generates, dungeons included.
- **`ClearNonPlacedLocations` patch.** A prefix and postfix re-register unplaced island location instances, which `genloc` or a regeneration would otherwise drop.
- **Vegetation distance.** A transpiler on `PlaceVegetation` replaces `Utils.LengthXZ(p)` with `IslandTerrain.DistanceForVegetation(p)`, which returns the distance the biome normally grows at:

  | Biome | Distance |
  |---|---|
  | Meadows | 1,500 |
  | Black Forest | 3,500 |
  | Swamp | 4,500 |
  | Mountain | 5,000 |
  | Plains | 6,500 |
  | Mistlands | 8,000 |
  | Ashlands and Deep North | 9,500 |

- **Monument behaviour.**
  - On `Awake`, as owner, it writes the island record into its ZDO.
  - Its hover text reads "<owner>'s <biome> Island".
  - Use teleports the player to the matching boss stone, standing on the temple side of it.

### Travel and networking: `BossStonePatches.cs`, `IslandNetwork.cs` and `IslandTravel.cs`
- **Boss stone input.**
  - A prefix on `ItemStand.Interact` handles alt (Shift) + Use on a boss stone. The client checks that the stone is enabled, that it is activated, and (if configured) the personal kill. It then calls `IslandNetwork.RequestIsland`, with a 3s cooldown.
  - A postfix on `GetHoverText` adds the "Travel to your X island" line.
- **RPCs.** These use per-peer ZRpc registered in `ZNet.OnNewConnection`, following the pattern in `Valheim_Star_Levels_Expanded/.../LocationResetNetwork.cs`. The sender is trustworthy, and they avoid the routed teleport RPC that valheim_enforcer blocks.
  - `MidnightsFX.EternalHall.Registry` (server to client): sent from a server-side `ZNet.RPC_PeerInfo` postfix, so before the client spawns, and broadcast again on every change.
  - `.RequestIsland(stonePrefab)` (client to server). The server:
    1. finds the player ID from the peer's character ZDO;
    2. finds that boss stone's ZDO within 12m of the player and requires `s_item != 0`;
    3. records the stone's position;
    4. calls `GetOrCreate`;
    5. replies with `.IslandTarget(ok, pos, error)`.
  - `.AdminIsland(bossOrBiome, ownerName)`: the server checks `ZNet.IsAdmin`, then sends the player to the named owner's island, or to their own (created if needed).
- **Host shortcut.** On a host, each of these runs locally.
- **Arrival.** `IslandTravel.GoToIsland` teleports with `distantTeleport` to the island centre plus (0, 0, -8).

### Client consistency: `IslandClientRefresh.cs`
- **Spawn gate.** A prefix holds `Game.FindSpawnPoint` until the registry has arrived, for at most 30s. A logout or respawn on an island therefore never builds void terrain.
- **When a snapshot adds islands:**
  - clear `WorldGenerator.s_cachedBiomes` and `s_cachedBiomeAreas`;
  - drop `HeightmapBuilder.m_ready` entries that overlap a new island's slot;
  - for every `Heightmap` overlapping the slot, null `m_buildData` and call `Poke()`.
- **Minimap.**
  - The client remembers which in-map islands are baked into the cached texture, keyed by world UID and seed, in `BepInEx/config/EternalHall/SavedData/ClientState.yaml`.
  - When that set changes: if the map isn't drawn yet, delete the cache; if it is drawn, run `ForceRegen()` after a 2s debounce.
  - It also regenerates if the map was drawn this session before the first snapshot arrived.
- **After a regeneration**, checked once per session on spawn:
  - `ClientState.WorldGenerations["<playerID>_<worldUID>"]` is compared with the snapshot's `WorldGeneration`.
  - On a mismatch, the client clears the logout point and custom spawn point, but only if they are in the main world. It also clears the map data and calls `Minimap.Reset()`.
- **On leaving.** A `ZNet.OnDestroy` postfix unloads the registry and resets the flags.

### Regeneration: `modules/Regen/WorldRegen.cs` and `ServerLifecyclePatches.cs`
- **Commands** (`eh-regen`, admin, server-authoritative):
  - `eh-regen <seed|random> confirm`
    1. sets `PendingRegen`;
    2. saves the sidecar and the world;
    3. broadcasts a message;
    4. with `ShutdownAfterRegenRequest` on a dedicated server, calls `Application.Quit()`; otherwise it tells the admin to restart.
  - `eh-regen cancel`
  - `eh-regen status`
- **On the next load:**
  1. **`ZNet.Awake` prefix**, before `WorldGenerator.Initialize`:
     - load the registry;
     - if a regeneration is pending, back up the world save paths and the sidecar to `BepInEx/config/EternalHall/Backups/<world>_<timestamp>/`;
     - set `m_seedName` and `m_seed`;
     - increment `WorldGeneration`.
  2. **`ZNet.LoadWorld` / `LoadOldWorld` postfix:**
     - capture each boss stone's trophy (`s_item`, `s_variant`, `s_quality`) into `PendingTrophies`;
     - keep `Player_tombstone` ZDOs and record their IDs in `PendingTombstones` (when `PreserveTombstonesOnRegen` is on);
     - destroy every other ZDO outside an island slot, using `ZDOMan.HandleDestroyedZDO` directly at boot;
     - remove non-island zones from `m_generatedZones`;
     - rebuild `m_locationInstances` and the three location caches with only island instances;
     - set `m_locationsGenerated = false`;
     - call `ResetGlobalKeys()`, but only if `ResetGlobalKeysOnRegen` is on.
  3. **Vanilla takes over:** `VerifyBiomeData` rebuilds the alt-biome data from the new seed, and `GenerateLocationsIfNeeded` places new main world locations.
  4. **`ZNet.SaveWorld` postfix:** the first save after a regeneration clears `PendingRegen`. The save thread writes the `.db` and the `.fwl` with the new seed together. If the server crashes before that save, the regeneration simply reruns on the next boot.
  5. **`TempleUpkeep` coroutine**, every 10s once locations exist:
     - find StartTemple with `FindClosestLocation`;
     - move pending tombstones into a ring outside the stone circle;
     - once the temple is placed, scan its 3×3 zones for `BossStone_*` ZDOs, update `BossStones` positions (this re-links the monuments), and write pending trophies onto stones that have none.

### Config (`Common/ValConfig.cs`, server-synced)

| Section | Setting | Default |
|---|---|---|
| Islands | Enabled | true |
| Islands | Enabled Boss Islands | `Eikthyr,TheElder,Bonemass,DragonQueen,Yagluth,TheQueen,Fader` |
| Islands | Land Radius | 160 (80–220; used only for new islands) |
| Islands | Locations Per Island | 4 |
| Islands | Location Deny List | `StartTemple`, the boss altars, `Vendor_BlackForest`, `Hildir_camp`, `BogWitch_Camp`, `Mistlands_Excavation1-3` |
| Islands | Require Personal Boss Kill | false (enforced client-side, because unique keys live in the profile) |
| World Regeneration | Backup Before Regen | true |
| World Regeneration | Shutdown After Request | false |
| World Regeneration | Preserve Tombstones | true |
| World Regeneration | Reset Global Keys | false |

### Commands (`Common/Terminal/Commands/EternalHallCommands.cs`, prefix `eh`)

| Command | Who | Purpose |
|---|---|---|
| `eh-help` | anyone | List the mod's commands |
| `eh-islands` | admin, server-authoritative | List every island |
| `eh-island-goto <boss\|biome> [owner]` | admin; runs on the client, server checks admin | Travel to an island |
| `eh-regen …` | admin, server-authoritative | Schedule, cancel or check a regeneration |

### Boss to biome mapping (`BossIslands.cs`)

| Boss | Biome | Defeat key |
|---|---|---|
| Eikthyr | Meadows | `defeated_eikthyr` |
| TheElder | BlackForest | `defeated_gdking` |
| Bonemass | Swamp | `defeated_bonemass` |
| DragonQueen | Mountain | `defeated_dragon` |
| Yagluth | Plains | `defeated_goblinking` |
| TheQueen | Mistlands | `defeated_queen` |
| Fader | AshLands | `defeated_fader` |

DeepNorth has no boss stone yet.

---

## 4. File map

```
EternalHall/
  EternalHall.cs                      Plugin entry: GUID MidnightsFX.EternalHall, NetworkCompatibility, Harmony.CreateAndPatchAll
  Common/ValConfig.cs                 Config entries (template framework + island/regen settings)
  Common/Config/YamlConfigRegistrations.cs  Empty RegisterConfigFiles (template yaml framework kept)
  Common/Terminal/Commands/EternalHallCommands.cs  eh-islands, eh-island-goto, eh-regen
  Localizations/English.json          eh_* strings
  modules/Islands/
    BossIslands.cs                    Boss stone <-> biome table, enabled check
    IslandData.cs                     Serializable records
    IslandLayout.cs                   Slot grid, snapshot, thread-safe lookup
    IslandRegistry.cs                 Server data, sidecar load/save, allocation, network snapshot, recovery
    IslandTerrain.cs                  Island generator, virtual sampling, shape, heights, vegetation distance
    WorldGenPatches.cs                WorldGenerator patches
    EdgePatches.cs                    Edge push/kill, ship force, water surface, wind
    IslandWater.cs                    Water shader edge and Ashlands tint per island (zone sea, pools, far plane)
    IslandPopulation.cs               Location registration, ClearNonPlaced protection, vegetation transpiler, monument recovery
    IslandMonument.cs                 Monument prefab/location setup and component
    IslandTravel.cs                   Client teleports
    BossStonePatches.cs               Shift+E on boss stones, hover text
    IslandNetwork.cs                  ZRpc registry sync, island requests, admin travel
    IslandClientRefresh.cs            Spawn gate, terrain/minimap invalidation, post-regen client cleanup
  modules/Regen/
    WorldRegen.cs                     Schedule/cancel, seed swap, wipe, trophy/tombstone relink
    ServerLifecyclePatches.cs         ZNet Awake/LoadWorld/ServerLoadWorld/SaveWorld hooks, temple upkeep
```

---

## 5. Build setup on a new machine

Three things differ from the stock template:

1. **JotunnLib is 2.29.2, not the template's 2.27.1.** It is set in the csproj, `packages.config` and `Package/manifest.json`. Version 2.27.1 hardcodes `Valheim_Data` in its reference paths, which breaks on Linux where the folder is `valheim_Data`.
2. **`Directory.Build.props`** was copied from `../valheim_enforcer`. It resolves `VALHEIM_INSTALL`, `VALHEIM_MANAGED` and `BEPINEX_PATH`, including mod-manager profiles, on Windows and Linux.
3. **`Environment.props` is gitignored and machine-specific.** Copy `Environment.props.example` and edit it.
   - Set `ExecutePrebuild=true` on a fresh machine, so JotunnLib generates `<Valheim>/valheim_Data/Managed/publicized_assemblies/*_publicized.dll`.
   - Set `MOD_DEPLOYPATH`, or `scripts/publish.sh` will create `BepInEx/plugins` inside the vanilla game folder.

Build with `dotnet build EternalHall.sln -c Debug`. Debug builds copy the DLL and pdb to `$MOD_DEPLOYPATH/EternalHall/`. Release builds zip the `Package/` folder.

The code calls private game members directly. That works because it compiles against the publicized assemblies, and `Properties/IgnoreAccessModifiers.cs` skips access checks at runtime.

Other template changes:
- the example commands, yaml config and config panel were removed;
- the Windows-only `CopyToModManagers` target was removed;
- `Localizations/*.json` are embedded resources;
- the command prefix is `eh`;
- the `Localization` instance is created in `Awake`.

---

## 6. Status by plan step

| Step | Status |
|---|---|
| 0. Project setup from template | Done |
| 1. Island data and layout | Done |
| 2. Island terrain and world-gen patches | Done |
| 3. Edge patches | Done |
| 4. Population (monument, locations, vegetation, recovery) | Done |
| 5. Boss stone teleport and networking | Done |
| 6. World regeneration | Done |
| 7. Island water drawing (added in the second session) | Done |
| In-game verification (section 8) | **Not started** |

Ways the build differs from the original plan:
- **Regen completion** is tied to the first world save after the load, not to the moment the load finishes, so a crash reruns the regeneration safely.
- **Global key reset** uses vanilla `ResetGlobalKeys()`. This keeps the world modifier keys from `m_startingGlobalKeys`.
- **Admin travel** got its own RPC (`AdminIsland`), because relayed console commands can't identify the requesting player.

---

## 7. Known risks (check these first in game)

1. **Water visuals past 10,500m.** *Confirmed real from the materials and now handled by `IslandWater.cs` (see section 3).* What still needs eyes in game:
   - island seas are flat at 30m, near and far, with no floor showing;
   - the zone-shaped drop at the edge looks acceptable;
   - a non-Ashlands island in the south has normal-coloured water, and the Ashlands island has Ashlands water;
   - pools and hot tubs built on an island sit at their normal level.

   If the property block doesn't take (for example, if something else replaces it every frame), set the same values on `m_waterSurface.material` instead. That is already a per-renderer instance, because vanilla's `SetupMaterial` uses `.material`.
2. **Where the trophy is stored.** *Verified from prefab data; no longer a risk.* In the 2026-09-09 Deep North rip, all seven `BossStone_*` prefabs have the `ItemStand` on a child `itemstand` object, with `m_netViewOverride` pointing at the root's persistent ZNetView. The trophy is on the boss stone's own ZDO, as `IslandNetwork` and `WorldRegen` assume.
3. **Monument model.** It depends on `Vegvisir_Eikthyr` (or a fallback) being resolvable through `PrefabManager.GetPrefab` at `OnVanillaPrefabsAvailable`. The log line "Island monument cloned from …" confirms which one was used.
4. **Ashlands island.** It is the most complex terrain function, and its lava mask and boiling sea are untested. Mistlands spires and Mountain cliffs also need a visual check.
5. **The island `WorldGenerator`.** Building a second instance clears vanilla's static biome caches and logs "Worldgenerator version setup". Watch for side effects at world load.
6. **Location placement.** Altitude limits on some locations may mean fewer than 4 get placed. The debug log reports how many were placed.
7. **Respawn to a far island bed.** Vanilla moves the reference position to the bed and waits; confirm it works at 11 to 16km.
8. **Performance.** Every `GetBiome`, `GetBiomeHeight` and `GetBiomeSector` call now does a distance check. Main-world calls exit on the 10,500m check, but this is worth profiling.
9. **Minimap regeneration** costs a few seconds when the set of in-map islands changes.

---

## 8. Verification plan

1. **Build.** `dotnet build EternalHall.sln -c Debug` should deploy to the test profile. The log should show the plugin loading, "Island monument cloned from …", and no Harmony patch errors.
2. **Single player with `devcommands`.**
   1. Run `eh-island-goto Eikthyr` and check:
      - the terrain shape, beach, shallows and rim drop;
      - the sea is drawn at 30m in the right colours, both nearby and past the loaded zones (risk 1);
      - swimming or sailing out pushes you off the edge and kills you;
      - vegetation, creatures and weather match the biome;
      - the island appears on the minimap;
      - the monument is at the centre and the locations were generated.
   2. Repeat for every biome, leaving AshLands for last.
3. **Boss stone travel.**
   1. Go to the Sacrificial Stones, `spawn TrophyEikthyr`, and hang it.
   2. Shift+E on the stone should land you on your Meadows island.
   3. The monument should return you to the Eikthyr stone.
   4. Die on the island with no bed: you should respawn at the stones.
   5. Set an island bed and die: you should respawn on the island.
4. **Dedicated server with two clients.**
   - Each player gets a separate island.
   - Build a portal pair with matching tags between the main world and player A's island; player B travels through and sees correct terrain.
   - Log out on an island and back in: no void terrain.
   - `eh-islands` lists every island.
5. **Persistence.**
   - Restart the server: the islands persist.
   - Delete `<world>.eternalhall.yaml` and restart: the islands come back from their monuments. This only covers islands whose centre zone has generated.
6. **Regeneration, on a copy of the world.**
   1. Run `eh-regen random confirm` and restart.
   2. Check that a backup exists in `BepInEx/config/EternalHall/Backups`.
   3. Check the main world has a new seed and its builds are gone, while islands and their builds are unchanged.
   4. Visit the new stones: the trophies are re-hung within about 10s and the monuments return there.
   5. Check tombstones sit next to the stones.
   6. Clients should have a reset map and spawn at the stones; island beds should still work.

---

## 9. Research tips

- **Decompiling game types:**
  ```
  ilspycmd -t <Type> <Valheim>/valheim_Data/Managed/assembly_valheim.dll
  ```
  On the original machine `ilspycmd` was at `~/.dotnet/tools/ilspycmd`; it is not on PATH. `Localization` lives in `assembly_guiutils.dll` and `DUtils` in `assembly_utils.dll`.
- **On the Windows machine** (paths under `C:\Users\carls\Documents\projects\Valheim_Stuff\`):
  - `DecompiledProject/assembly_valheim/` holds decompiled game source, readable without `ilspycmd`.
  - `Valheim_Rips/<date>/Assets/` holds AssetRipper exports. Prefabs are in `GameObject/`, materials in `Material/` and shader property lists in `Shader/`. Use the newest dated folder. This is how prefab fields such as `m_netViewOverride` and material values such as `_WaterEdge` were checked.
  - `OtherModders/valheim-expand_world_size/` shows how another mod moves the world edge (`features/WorldSize.cs`, `features/WaterColor.cs`).
- **Reference patterns in sibling repos:**
  - `Valheim_Star_Levels_Expanded/StarLevelSystem/modules/LocationReset/`: ZRpc networking, zone and location reset.
  - `Valheim-Community-Patch/ValheimCommunityPatch/Patches/`: map of the world-gen pipeline.
  - `OtherModders/Jotunn/TestMod/TestMod.cs`: custom locations.
