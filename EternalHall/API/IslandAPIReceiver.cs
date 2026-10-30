using EternalHall.modules.Islands;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EternalHall {
    // Implementation behind the public reflection facade in API/API.cs (EternalHall.IslandAPI). Other mods
    // never reference this directly; the facade finds it with Type.GetType and invokes these static
    // methods. Only framework types and Unity's Vector3 cross that boundary, so an island goes out as a
    // name -> value map (see Describe) and is rebuilt into a class on the other side.
    //
    // Islands handed out here are held by an owner key chosen by the calling mod ("clans:<id>"), not by
    // a player, and a key holds at most one island. Creating, renaming and releasing them is server only:
    // the calling mod checks on its own server who may have one (rank, payment) before asking, so no
    // client can claim islands by calling this directly. Reading them works everywhere, because the
    // island list is synced to every client.
    //
    // Everything here is main thread only.
    public static class IslandAPIReceiver {
        // Bumped when a method is added or changes meaning, so a facade can tell what it is talking to.
        // 2 added RequestIslandWithLocations.
        public const int ApiVersion = 2;

        private class MonumentHandler {
            internal string Prefix;
            internal string UseText;
            internal Func<string, bool> OnUse;
        }

        private static readonly List<MonumentHandler> monumentHandlers = new List<MonumentHandler>();
        private static readonly List<Action> changeListeners = new List<Action>();

        public static int GetApiVersion() {
            return ApiVersion;
        }

        // Whether this machine has the world's island list: on the server once the world has loaded, on a
        // client once the server has sent it.
        public static bool IsReady() {
            if (ZNet.instance == null) { return false; }
            return IslandRegistry.IsServer ? IslandRegistry.Data != null : IslandRegistry.HasSnapshot;
        }

        // The island types that can be requested: the biomes boss islands use.
        public static List<string> GetIslandTypes() {
            return BossIslands.All.Select(b => b.Biome.ToString()).ToList();
        }

        // ---------------------------------------------------------------------------------------
        // Server only
        // ---------------------------------------------------------------------------------------

        // Returns the key's island of this type, creating it if the key has none. Keys:
        //   success (bool), created (bool), error (string, "" on success), island (map, or null).
        // A key that already holds an island of another type fails with "owner_has_other_type" and the
        // island it holds; release that one first to move.
        public static Dictionary<string, object> RequestIsland(string islandType, string ownerKey, string ownerName) {
            return Request(islandType, ownerKey, ownerName, null);
        }

        // As RequestIsland, but a newly created island gets these locations besides its monument instead of the
        // server's configured ones: up to locationCount picked from locationNames, used whatever their biome, or
        // from every eligible location of the island's biome when the list is empty. The server's deny list still
        // applies, and boss stones, Hildir's locations and unique locations are never placed. An island the key
        // already holds is left as it is. Its own name, because the facade finds methods by name alone.
        public static Dictionary<string, object> RequestIslandWithLocations(string islandType, string ownerKey, string ownerName,
                                                                            int locationCount, List<string> locationNames) {
            IslandPopulation.LocationRequest locations = new IslandPopulation.LocationRequest() {
                Count = Math.Max(locationCount, 0),
                Names = new HashSet<string>((locationNames ?? new List<string>()).Where(n => string.IsNullOrWhiteSpace(n) == false).Select(n => n.Trim()),
                    StringComparer.OrdinalIgnoreCase),
                NamesFollowBiome = false,
            };
            return Request(islandType, ownerKey, ownerName, locations);
        }

        private static Dictionary<string, object> Request(string islandType, string ownerKey, string ownerName, IslandPopulation.LocationRequest locations) {
            if (IslandRegistry.IsServer == false) { return Result("not_server", null, false); }
            if (IslandRegistry.Data == null) { return Result("not_ready", null, false); }
            if (TryParseType(islandType, out Heightmap.Biome biome) == false) { return Result("unknown_type", null, false); }
            if (string.IsNullOrWhiteSpace(ownerKey)) { return Result("invalid_owner", null, false); }

            IslandRecord existing = IslandRegistry.FindByKey(ownerKey);
            if (existing != null) {
                if (existing.Biome != biome) { return Result("owner_has_other_type", existing, false); }
                if (string.IsNullOrEmpty(ownerName) == false) { IslandRegistry.RenameKey(ownerKey, ownerName); }
                return Result("", existing, false);
            }
            IslandRecord created = IslandRegistry.CreateForKey(ownerKey, ownerName, biome, locations);
            return created == null ? Result("no_room", null, false) : Result("", created, true);
        }

        // Changes the name the island's monument shows, for example after a clan is renamed.
        public static bool RenameIsland(string ownerKey, string ownerName) {
            return IslandRegistry.IsServer && IslandRegistry.RenameKey(ownerKey, ownerName);
        }

        // The key gives up its island. The island and everything built on it stay, with no owner.
        public static bool ReleaseIsland(string ownerKey) {
            return IslandRegistry.IsServer && IslandRegistry.ReleaseKey(ownerKey);
        }

        // ---------------------------------------------------------------------------------------
        // Any machine
        // ---------------------------------------------------------------------------------------

        public static Dictionary<string, object> GetIsland(string ownerKey) {
            if (string.IsNullOrEmpty(ownerKey)) { return null; }
            return Describe(IslandLayout.Current.All.FirstOrDefault(i => i.OwnerKey == ownerKey));
        }

        // Every island whose key starts with the prefix. An empty prefix lists every keyed island, never a
        // player's boss island.
        public static List<Dictionary<string, object>> GetIslands(string ownerKeyPrefix) {
            string prefix = ownerKeyPrefix ?? "";
            return IslandLayout.Current.All
                .Where(i => i.OwnerKey.Length > 0 && i.OwnerKey.StartsWith(prefix, StringComparison.Ordinal))
                .Select(Describe)
                .ToList();
        }

        // The island whose slot holds the position, its surrounding sea included. Any island, boss islands
        // too (their ownerKey is "").
        public static Dictionary<string, object> GetIslandAt(Vector3 position) {
            return IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island) ? Describe(island) : null;
        }

        // Client: teleports the local player to the key's island. Checks nothing about what they carry;
        // the caller does that first.
        public static bool TravelTo(string ownerKey) {
            Player player = Player.m_localPlayer;
            if (player == null || string.IsNullOrEmpty(ownerKey)) { return false; }
            IslandInfo island = IslandLayout.Current.All.FirstOrDefault(i => i.OwnerKey == ownerKey);
            if (island == null) { return false; }
            return IslandTravel.GoToIsland(player, IslandTravel.ArrivalPoint(island), null);
        }

        // Using the monument on an island whose key starts with the prefix calls onUse(ownerKey) on the
        // client that used it, instead of sending the player back to the Sacrificial Stones. onUse returns
        // true when it dealt with the use (refusing counts), false to fall back to the stones. useText is
        // the action shown on the monument's hover, a $token or plain text. Registering a prefix again
        // replaces it; the longest matching prefix wins.
        public static void RegisterMonumentHandler(string ownerKeyPrefix, string useText, Func<string, bool> onUse) {
            if (string.IsNullOrEmpty(ownerKeyPrefix) || onUse == null) { return; }
            monumentHandlers.RemoveAll(h => h.Prefix == ownerKeyPrefix);
            monumentHandlers.Add(new MonumentHandler() { Prefix = ownerKeyPrefix, UseText = useText, OnUse = onUse });
        }

        // Called on every machine after its island list changes: an island created, renamed or released,
        // and when a client receives the list.
        public static void AddIslandsChangedListener(Action listener) {
            if (listener != null && changeListeners.Contains(listener) == false) { changeListeners.Add(listener); }
        }

        public static void RemoveIslandsChangedListener(Action listener) {
            changeListeners.Remove(listener);
        }

        // ---------------------------------------------------------------------------------------
        // Used by the rest of the mod
        // ---------------------------------------------------------------------------------------

        internal static void RaiseIslandsChanged() {
            foreach (Action listener in changeListeners.ToArray()) {
                try {
                    listener();
                } catch (Exception e) {
                    Logger.LogWarning($"An island change listener from another mod failed: {e}");
                }
            }
        }

        // The hover action for the island's monument, or null for the default.
        internal static string MonumentUseText(IslandInfo island) {
            MonumentHandler handler = HandlerFor(island);
            return string.IsNullOrEmpty(handler?.UseText) ? null : handler.UseText;
        }

        // True when a registered handler dealt with the monument being used.
        internal static bool UseMonument(IslandInfo island) {
            MonumentHandler handler = HandlerFor(island);
            if (handler == null) { return false; }
            try {
                return handler.OnUse(island.OwnerKey);
            } catch (Exception e) {
                Logger.LogWarning($"The monument handler for '{handler.Prefix}' failed: {e}");
                return false;
            }
        }

        private static MonumentHandler HandlerFor(IslandInfo island) {
            if (island == null || island.OwnerKey.Length == 0) { return null; }
            return monumentHandlers
                .Where(h => island.OwnerKey.StartsWith(h.Prefix, StringComparison.Ordinal))
                .OrderByDescending(h => h.Prefix.Length)
                .FirstOrDefault();
        }

        private static bool TryParseType(string islandType, out Heightmap.Biome biome) {
            biome = Heightmap.Biome.None;
            if (string.IsNullOrEmpty(islandType)) { return false; }
            BossIslands.BossIsland match = BossIslands.All.FirstOrDefault(b =>
                string.Equals(b.Biome.ToString(), islandType.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match == null) { return false; }
            biome = match.Biome;
            return true;
        }

        private static Dictionary<string, object> Result(string error, IslandRecord record, bool created) {
            IslandInfo island = record == null ? null : IslandLayout.Current.All.FirstOrDefault(i => i.Id == record.Id);
            return new Dictionary<string, object>() {
                { "success", error.Length == 0 },
                { "created", created },
                { "error", error },
                { "island", Describe(island) },
            };
        }

        private static Dictionary<string, object> Describe(IslandInfo island) {
            if (island == null) { return null; }
            float centerHeight = IslandTerrain.GetHeight(island, island.Center.x, island.Center.y, out _);
            return new Dictionary<string, object>() {
                { "id", island.Id },
                { "type", island.Biome.ToString() },
                { "ownerKey", island.OwnerKey },
                { "ownerName", island.OwnerName },
                { "ownerPlayerId", island.OwnerId },
                { "center", island.CenterPosition(centerHeight) },
                { "arrivalPoint", IslandTravel.ArrivalPoint(island) },
                { "landRadius", island.LandRadius },
            };
        }
    }
}
