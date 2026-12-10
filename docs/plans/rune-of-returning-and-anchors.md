# Plan: Rune of Returning and anchors

Two features that build on each other:

1. **Rune of Returning**, a craftable amulet that takes you to one of your islands and, used again, back to where
   you were.
2. **Anchors**, rare places in the main world that the rune can also take you to once you have found them. A fresh
   main world (`eh-regen`) wipes them along with the rest of the main world.

Anchors use the regeneration event added to the API in this change (`RegenAPI.WorldRegenerated` on the server), so
the mod clears its own anchors the same way another mod would.

## Status

- **Built:** all of [Order of work](#order-of-work). The rune and its Alt Use list are in `EternalHall/modules/Rune/`
  (`RuneItem.cs`, `RuneUse.cs`, `RuneTargets.cs`); anchors in `EternalHall/modules/Anchors/` (`AnchorLocation.cs`,
  `Anchor.cs`, `AnchorRegistry.cs`, `AnchorNetwork.cs`, `AnchorClient.cs`, `AnchorData.cs`). In-game test steps:
  `VALHEIM_TEST_RUNE=only`, `VALHEIM_TEST_ANCHORS=only`, or the full run.
- **Open questions** were all settled as this plan recommends: 3 Ectoplasm and 10 Stone at a level 1 workbench; no
  island means a message; the way back belongs to the rune; anchors are known per player; clan halls are not offered;
  Alt Use is Use with the Alt Place key held.
- **Art is a stand-in.** There is still no asset bundle. The rune is the vanilla Bronze Pendant (`TrinketBronzeStamina`),
  and its icons are drawn at startup from the pendant's: the red gem becomes a dark rune-stone carved with Raidho,
  lit teal while the rune glows, and dimmed for the sickness's icon. A dedicated server, with no graphics device, keeps
  the pendant's icon. The anchor is the vanilla holed standing stone (`MemorialStone_Large`) with its own parts taken
  out and a teal light in its hole, faint until the player attunes. Real art can replace both later without changing
  anything else.
- **Differences from the plan below:**
  - The status effects live in `RuneItem.cs` and `RuneUse.cs` rather than a `RuneEffects.cs`, and a rune used from a
    chest is refused ("carry the rune"), since the way back would stay in the chest.
  - The server checks an attune request against the anchor stone's ZDO near the player's character, as boss stones
    are checked, rather than against the location instances. The key (the stone's position to the meter, `x,z`) is
    saved in the stone's ZDO by the machine that placed it, so every machine reads the same one.
  - The sidecar keeps `Anchors: { Places: key -> x,y,z, Attuned: playerId -> [key] }`, and only for anchors someone
    has attuned to.
  - The Ashlands has a location of its own (`EH_Anchor_Ashlands`, one biome's share of seven), the only one with a
    limit on the terrain mask's alpha, which is lava there and always 1 in most other biomes, so it keeps anchors off
    lava. Both locations share a group, so every anchor stays the set distance from every other.
  - The player's list is asked for when they spawn (one player id per connection),
    rather than pushed when they join.
  - The arrival point beside a stone is on the ground as the world generated it, which a client can work out without
    the zone being loaded.

Decisions that are yours to make are collected in [Open questions](#open-questions), each with the recommendation this
plan follows.

---

## 1. Rune of Returning

### What the player sees

- Crafted at a **workbench** from 1 Hard antler, 3 Ectoplasm, 10 Stone and 1 Troll trophy. On by default.
- **Use** it (right-click in the inventory, or its hotbar key) and the rune starts to pull: a 5 second countdown shows
  on the status bar. Taking any damage in that time breaks the pull. When it finishes you are on your selected
  island.
- The rune now **glows** (its icon changes: the rune set in the amulet lights up). Use it again and, after the same
  countdown, it takes you back to the spot where you first used it. The glow fades.
- That round trip leaves you with **Transference Sickness** for 5 minutes, and the rune will not work for you until it
  passes.
- **Alt Use** (use it while holding your Alt Place key, Left Shift by default) opens a list of where the rune can take
  you: your islands, and later any anchors you have found. The choice is remembered for your character.
- By default the rune carries **everything**, ores and metals included. A server can make it follow portal rules
  instead.

### The item

| Part | Plan |
| --- | --- |
| Prefab | `EH_RuneOfReturning`, registered with Jotunn's `ItemManager`. Item type `Misc`, stack of 1, light, teleportable |
| Recipe | Workbench level 1: `HardAntler` 1, `Ectoplasm` 3, `Stone` 10, `TrophyFrostTroll` 1. A server-synced setting holds the list, so admins can change it |
| Enabled | `[Rune of Returning] Enabled`, on. Off removes the recipe and makes the rune refuse to work; the item itself stays registered so runes already made do not vanish from chests |
| Icons | Two sprites in `m_shared.m_icons`: dormant (index 0) and glowing (index 1). `ItemData.GetIcon()` picks the icon by `m_variant`, so setting a rune's `m_variant` to 1 makes it glow everywhere it is drawn (inventory, hotbar, chests, tooltips) with no UI patches, and the variant is saved with the item |
| Variants | Keep `m_shared.m_variants` at 1. Above 1, the crafting panel offers a style picker (`InventoryGui`, the variant button), which the rune must not get |
| Model | The mod has no asset bundle yet. It needs one (from `EternalHallUnity`) for the amulet's model and both icons. No owned or free amulet model turned up in the asset library; it does have REXARD's **Jewelry Icons** (owned on Humble, not downloaded yet), a good start for the two icons. The model can be made in Blender |

### Using it

**Hooking the use.** A prefix on `Humanoid.UseItem` for the rune, local player only. Vanilla first offers a used item
to whatever the player is hovering (an item stand, say) when the use comes from the hotbar; the prefix lets that
happen first and takes over only when nothing there wanted it. It returns false, so vanilla never tries to equip the
rune.

**Alt Use or Use.** `ZInput.GetButton("AltPlace")` held at the moment of use means Alt Use. It follows the player's own
key bindings and has a gamepad binding, which a hard-coded key would not.

**Where a dormant rune goes.** The character's selected target (`Player.m_customData["eh_rune_target"]`, as
`island:<id>` or `anchor:<key>`). With none selected, or one that no longer exists, it goes to the lowest-numbered
island the player owns. A player who owns no island gets a message and nothing happens (see open question 2).

**The pull.** A custom status effect, *Returning* (Jotunn `CustomStatusEffect`, `SE_Stats` underneath), lasting
`Activation Seconds` (5). It gives the countdown on the status bar, an effect others can see, and a place to end:
when it runs out without being removed, the teleport happens. It is removed, with a message, when:

- the player takes damage: a postfix on the local player's damage (`Character.ApplyDamage`, or `Player.OnDamaged`)
  when the hit's total damage is above 0;
- the player dies, starts another teleport, or the rune leaves their inventory;
- the target becomes unreachable (the island is released).

**Item rules.** Checked when the pull starts and again when it ends, since a player can pick something up meanwhile:

| `Item Rules` | Behaviour |
| --- | --- |
| `Everything` (default) | Carries anything |
| `PortalRules` | As a portal does: refused while carrying anything not teleportable, unless the world has the *teleport all* world modifier (`Humanoid.IsTeleportable(false)` already handles both) |

**The trip.** `Player.TeleportTo(target, rotation, distantTeleport: true)`. To an island it lands on the island's
arrival point (`IslandTravel.ArrivalPoint`), as the monument and the API's `TravelTo` do.

**Charging.** When the outbound trip lands, the rune itself remembers the way back, in `ItemData.m_customData`:

| Key | Value |
| --- | --- |
| `eh_rune_return` | where it was used, `x,y,z` |
| `eh_rune_world` | the world's uid |
| `eh_rune_generation` | the world's regeneration count at the time |

and `m_variant` becomes 1. The return trip lands there, removes the keys and sets `m_variant` back to 0.

The return point belongs to the rune, not the character (open question 3), so the glow is simply what that rune knows.

**A return point that no longer exists.** When the world's uid or regeneration count differs from what the rune
remembers, the place is gone: the rune goes dormant with a message instead of teleporting. Runes in the player's
inventory are cleared when they spawn; runes in chests are cleared the first time they are used, which covers any rune
however long it sat in storage.

### Transference Sickness

- A custom status effect applied when a **return** trip lands, so only a full round trip causes it. Off with
  `Transference Sickness` (on by default); its length is `Sickness Seconds` (300).
- While it lasts, using any rune is refused with the time left. Alt Use still opens the target list.
- It belongs to whoever completes the round trip.
- Status effects are not saved with a character, so logging out would clear it. Its end is also stored in
  `Player.m_customData["eh_rune_sick_until"]` (world time), and it is put back on spawn with the time that is left.

### Settings (server-synced, `[Rune of Returning]`)

| Setting | Default | Meaning |
| --- | --- | --- |
| `Enabled` | on | The recipe exists and runes work |
| `Recipe` | `HardAntler:1,Ectoplasm:3,Stone:10,TrophyFrostTroll:1` | Crafted at a workbench, level 1 |
| `Activation Seconds` | 5 | Length of the pull; 0 teleports at once |
| `Item Rules` | `Everything` | `Everything` or `PortalRules` |
| `Transference Sickness` | on | A round trip makes the player sick |
| `Sickness Seconds` | 300 | How long the sickness lasts |

### Where the code goes

`EternalHall/modules/Rune/`:

| File | Holds |
| --- | --- |
| `RuneItem.cs` | Prefab, icons, recipe, the `Enabled` and `Recipe` settings applied |
| `RuneUse.cs` | The `UseItem` prefix, the pull, item rules, the teleport, charging and the stale check |
| `RuneEffects.cs` | *Returning* and *Transference Sickness*, the damage cancel, sickness kept across logout |
| `RuneTargets.cs` | The list of places, the selection on the character, the Alt Use list (built like `ConfigUIPicker`, an overlay on `CustomGUIFront`) |

Plus localization in `Localizations/English.json` (`$eh_rune_*`), and, once the rune has art of its own, an
embedded asset bundle to load it from (the mod ships none yet).

### Testing

New steps in `tools/EternalHallAutoTest`:

- the recipe exists at the workbench with the configured ingredients, and not when `Enabled` is off;
- Use: the pull starts, the player lands on their island after the activation time, the rune's `m_variant` is 1;
- damage during the pull (`HitData` on the player) cancels it, and the player stays put;
- Use again: back within a couple of meters of the starting point, the rune is dormant, sickness is on with the set
  length, and a third use is refused;
- `PortalRules` with copper ore in the inventory refuses; `Everything` carries it;
- a second run as a client of a dedicated server (`-Dedicated windows -Players 1`), since the trip and the item data
  are client side.

---

## 2. Anchors

### What the player sees

- Scattered through the main world, far apart and rare: weathered standing stones with a dim rune.
- Use one (**E**) to *attune* to it. The rune brightens, a pin goes on your map, and the anchor joins the places your
  Rune of Returning can take you.
- The rune treats an anchor like an island: same pull, same glow, same trip back, same sickness.
- When an admin gives the main world a fresh seed, every anchor goes with the old world, and everyone's attunements
  with them. The new world has new anchors in new places, waiting to be found.

### The location

- A Jotunn custom location (`ZoneManager.AddCustomLocation`), `EH_Anchor`, with its prefab cloned from vanilla stone
  pieces the way the island monument is cloned from a Vegvisir. An interactable component on it handles hover and
  attuning, and a light or emissive rune shows when the local player is attuned.
- Placed by vanilla location generation, so every new world and every regenerated world gets its own anchors at
  random spots with nothing else to do. Quantity 20, at least 800 m apart (`m_minDistanceFromSimilar`), in every
  land biome but the Deep North and Ocean, never prioritized over vanilla's own locations.
- Never on islands: add `EH_Anchor` to the locations island population never places, beside the Sacrificial Stones
  and Hildir's.
- **Existing worlds.** Vanilla generates a world's locations once. An existing world gets anchors when an admin runs
  `genloc` (vanilla places missing locations in zones not yet generated, so mostly in unexplored land), or at its
  next `eh-regen`. The README should say so.

### Attuning and storage

- Attuning is decided on the server. The client sends an RPC; the server checks the player stands within 10 m of a
  registered `EH_Anchor` location instance and records it. The player is known by their connection, so a client
  cannot attune itself to anchors it has never visited.
- Kept in the island registry's sidecar (`<world>.eternalhall.yaml`): `Anchors: playerId -> [anchor key]`, the key
  being the location instance's position rounded to whole meters, which stays the same for the world's life.
- Each player's own list is sent to them when they join and whenever it changes (per-connection RPC, like the island
  registry).
- **Names.** Each anchor gets a name from its key, the same on every machine: one of the Elder Futhark runes and its
  biome, such as *Anchor of Algiz, Black Forest*. Localized.
- Known **per player** (open question 4).

### Targeting

- The Alt Use list gets an *Anchors* section under *Islands*, with each attuned anchor's name and how far away it is.
- A trip to an anchor lands beside the stone. Its zone has been generated, since the player stood there to attune.

### `eh-regen`

- **Server**, on `RegenAPI.WorldRegenerated` as the world loads: empty `Anchors` and save the sidecar. The old
  anchors' location instances are already gone (`WorldRegen.ClearMainWorld` drops every main world location), and
  location generation then places the new world's set.
- **Each player** gets the empty list when they join. A selected anchor target that is no longer in it falls back to
  an island. Anchor pins are main world pins, which Eternal Hall's reset already removes.

### Settings (server-synced, `[Anchors]`)

| Setting | Default | Meaning |
| --- | --- | --- |
| `Enabled` | on | Anchors are placed in new worlds and can be attuned |
| `Anchors Per World` | 20 | How many a newly generated world gets. Read at startup, when the location is registered |
| `Min Distance` | 800 | Meters between anchors |
| `Map Pin` | on | Attuning adds a pin to the player's map |

### Where the code goes

`EternalHall/modules/Anchors/`: `AnchorLocation.cs` (prefab and location), `Anchor.cs` (hover, attune, glow),
`AnchorRegistry.cs` (server storage, checks, clearing on regeneration), `AnchorNetwork.cs` (attune request, the
player's list).

### Testing

- After a fresh world or an `eh-regen`, the server's location instances hold about the configured number of
  `EH_Anchor` locations, none inside an island slot.
- Travel to one, interact, and it is in the player's list (and on the map); an attune request from far away is
  refused.
- The rune takes the player there and back.

---

## Order of work

1. **Rune, islands only:** item and icons, recipe, use, pull and cancel, charge and glow, return, sickness, item
   rules, settings, tests.
2. **Alt Use list** for islands.
3. **Anchors:** location, attuning, server storage and sync, the list's anchor section, clearing on regeneration,
   tests.
4. README and changelog for each as it lands.

## Open questions

1. **Recipe amounts.** You named the ingredients but not how many Ectoplasm and Stone. This plan uses 3 Ectoplasm and
   10 Stone, at a level 1 workbench.
2. **A player with no island.** Boss Stone Travel is off by default, so on most servers players own no island until an
   admin or another mod gives them one, and the rune would do nothing for them. It could instead give them a Meadows
   island. That would hand out islands on servers that chose not to. Recommended: the rune only goes
   to islands the player already owns, and to anchors, and says so when there are none.
3. **Who the return point belongs to.** To the rune (recommended: the glow is then simply what that rune remembers,
   and a glowing rune handed to a friend takes them to the same spot), or to the character (every rune a player
   carries would have to keep its glow in step).
4. **Anchors per player or shared.** Each player attunes to anchors themselves (recommended: finding them is the
   point), or one player finding an anchor opens it to everyone in the world.
5. **Islands from other mods.** Should the rune reach a clan hall? Recommended: not at first, then through a new API
   hook so the mod that owns the island decides who may arrive, as monument handlers let it decide who leaves.
6. **Alt Use.** Hold Alt Place while using it (recommended: it follows the player's key bindings and gamepads), or a
   separate key of its own.
