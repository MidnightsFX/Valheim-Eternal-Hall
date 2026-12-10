# Eternal Hall - Island and Regeneration API

## Overview

This API lets other mods hand out Eternal Hall islands: a full biome island beyond the edge of the world, held by
something your mod defines (a clan, a quest, a shop purchase) rather than by a player. Clans uses it for clan halls.

To use it, copy `API.cs` into your project and add a soft dependency on Eternal Hall to your plugin class:

```csharp
[BepInDependency("MidnightsFX.EternalHall", BepInDependency.DependencyFlags.SoftDependency)]
```

All calls go through reflection, so you never need a hard reference to the Eternal Hall assembly. Check
`IslandAPI.IsAvailable` first, and call everything from the main thread. `API.cs` needs only `UnityEngine`
(`Vector3`), which every Valheim mod already references.

## Owner keys

Islands you request are held by an **owner key**: any string you choose, prefixed with your mod's name so it never
collides with another mod's, for example `"clans:1234"`. A key holds at most one island.

## Where each call works

| Call | Where |
| --- | --- |
| `RequestIsland`, `RenameIsland`, `ReleaseIsland` | Server or host only |
| `GetIsland`, `GetIslands`, `GetIslandAt`, `GetIslandTypes`, `IsReady`, `IslandsChanged` | Anywhere (the island list is synced to every client) |
| `TravelTo` | Client: moves the local player |
| `RegisterMonumentHandler` | Client: register it on every client |
| `RegenAPI.WorldRegenerated` | Raised on the server or host |
| `RegenAPI.PlayerWorldReset` | Raised on each player's machine, for its own character |

Requests are server only on purpose. Check on your own server that the player may have an island (rank, payment,
cooldowns), then ask Eternal Hall there. A client cannot request islands by calling Eternal Hall directly.

## Usage

### Request an island (server)

```csharp
EHIslandRequestResult result = IslandAPI.RequestIsland("Swamp", "clans:" + clanId, clanName);
if (!result.Success)
{
    // result.Error is one of EHIslandErrors: not_server, not_ready, unknown_type, invalid_owner,
    // owner_has_other_type (result.Island is the island the key already holds), no_room.
    return;
}
// result.Created is false when the key already had this island. Asking again with a new name renames it.
```

`IslandAPI.GetIslandTypes()` lists the valid types: `Meadows`, `BlackForest`, `Swamp`, `Mountain`, `Plains`,
`Mistlands`, `AshLands`. Matching is case-insensitive. A new island exists as soon as the call returns, and every
client learns about it shortly after (`IslandsChanged`).

### Locations on a new island (server, API version 2)

A new island has its monument and, with the server's default config, nothing else. To give your island a few of
the game's locations (dungeons, camps, ruins), pass `EHIslandLocations`:

```csharp
EHIslandRequestResult result = IslandAPI.RequestIsland("BlackForest", "clans:" + clanId, clanName,
    new EHIslandLocations { Count = 2, Names = new List<string> { "TrollCave02", "Crypt2" } });
```

- **What it replaces:** for this island, the server's own `Locations Per Island` and `Location Allow List`. It
  only applies when the island is created; an island the key already holds is left as it is.
- **`Count`:** how many to place; 0 places none. Each needs a free zone on the island's land, so a default-size
  island fits only a handful, and any that do not fit are left out.
- **`Names`:** the location prefab names to pick from, used whatever their biome. A name can be placed more than
  once when `Count` is larger than the list. Leave it empty to pick from every location of the island's biome.
- **Never placed:** anything on the server's `Location Deny List`, the Sacrificial Stones (they hold the boss
  stones), Hildir's camp and quest locations, and unique locations.
- **Older Eternal Hall:** against an install older than API version 2, the call fails with
  `EHIslandErrors.Unsupported`.

Island locations never count against the world's location quantities, so they never cost the main world one of its
own.

### Rename and release (server)

```csharp
IslandAPI.RenameIsland("clans:" + clanId, newClanName);   // the name shown on the island's monument
IslandAPI.ReleaseIsland("clans:" + clanId);               // the key gives up its island
```

Releasing never deletes anything. The island and everything built on it stay in the world with no owner (admins can
still reach it with `eh-island-goto`), and the key can request a new island.

### Read islands (anywhere)

```csharp
EHIsland hall = IslandAPI.GetIsland("clans:" + clanId);          // null when the key has none
List<EHIsland> halls = IslandAPI.GetIslands("clans:");           // every island your mod holds
EHIsland here = IslandAPI.GetIslandAt(player.transform.position); // is the player on an island, and whose?
```

`EHIsland` has `Id`, `Type`, `OwnerKey`, `OwnerName`, `OwnerPlayerId` (players' boss islands only), `Center` (the
monument), `ArrivalPoint` (where travel lands) and `LandRadius`. `GetIslandAt` covers the island's whole slot,
including its sea, and finds players' boss islands too (their `OwnerKey` is empty).

### Travel (client)

```csharp
if (MayTravel(Player.m_localPlayer)) IslandAPI.TravelTo("clans:" + clanId);
```

`TravelTo` checks nothing about what the player carries, so apply your own rules (teleportable items and so on)
before calling it. It shows no message; show your own.

### The monument

Every island has a monument at its centre. By default, using it teleports the player back to the Sacrificial Stones,
with no item checks. To apply your own rules when players leave your islands, register a handler on every client:

```csharp
IslandAPI.RegisterMonumentHandler("clans:", "$clans_hall_leave", ownerKey =>
{
    if (!MayLeave(Player.m_localPlayer)) { Player.m_localPlayer.Message(MessageHud.MessageType.Center, "..."); return true; }
    SendHome(Player.m_localPlayer);
    return true;    // handled, refusals included; false falls back to the Sacrificial Stones
});
```

The handler runs on the client that used the monument, for islands whose key starts with the prefix. The text is the
action shown on the monument's hover (a `$token` or plain text). Registering a prefix again replaces it, and the
longest matching prefix wins. A released island has no key, so its monument goes back to the default.

### Changes

```csharp
IslandAPI.IslandsChanged += RefreshMyUi;   // any machine: an island was created, renamed or released
```

## When the main world is regenerated (API version 3)

`RegenAPI`, in the same `API.cs`, tells your mod when an admin's `eh-regen` has replaced the main world: everything
outside the islands is gone and the world has a new seed. If your mod keeps anything about the old main world (positions, places players found, per-world
progress tied to a spot), forget it in one of these two events. Islands and everything built on them are not touched,
so data about islands can stay.

```csharp
// Server (or host): data your mod keeps on the server.
RegenAPI.WorldRegenerated += regeneration =>
{
    // regeneration.Generation: how many times this world has been regenerated, this time included
    // regeneration.Seed:       the main world's new seed
    MyServerData.ForgetMainWorldPlaces();
};

// Each player's machine: data your mod keeps with the character (custom data, map pins of its own).
RegenAPI.PlayerWorldReset += reset =>
{
    PlayerProfile profile = Game.instance.GetPlayerProfile();   // the player may not have spawned yet
    MyCharacterData.ForgetMainWorldPlaces(profile);
};
```

- **`WorldRegenerated`** is raised on the server once the main world has been cleared and given its new seed, before
  the new world's dungeons, camps and other locations are placed: while the world loads at the next server start,
  before anyone has joined. It is never raised on a client of a dedicated server.
- **`PlayerWorldReset`** is raised on a player's machine once Eternal Hall has reset that character's logout point, bed
  and map in the old main world, as they next join that world and before their character spawns: use
  `Game.instance.GetPlayerProfile()`, not `Player.m_localPlayer`. It comes once per character and regeneration, and not
  at all for a character joining the world for the first time.
- A host gets both: `WorldRegenerated` first, then `PlayerWorldReset` for its own character.
- Subscribe once, for example in your plugin's `Awake`; the events outlive worlds. `-=` unsubscribes. A handler that
  throws is logged and does not stop the others.
- Against an Eternal Hall older than API version 3, subscribing does nothing.

## Versions

`IslandAPI.ApiVersion` is the installed Eternal Hall's API version (0 when it is not installed). This is version 3.

| Version | Added |
| --- | --- |
| 1 | The island API, without locations |
| 2 | `RequestIsland` with `EHIslandLocations`, and `EHIslandErrors.Unsupported` |
| 3 | `RegenAPI.WorldRegenerated` and `RegenAPI.PlayerWorldReset` |
