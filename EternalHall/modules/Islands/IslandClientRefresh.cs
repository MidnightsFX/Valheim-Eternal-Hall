using BepInEx;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Keeps what this machine has already generated in step with the island registry.
    //
    // Terrain, biome caches and the minimap texture are all built from WorldGenerator and kept. When an
    // island appears, anything built for its slot beforehand shows open void, so it is thrown away and
    // rebuilt. A client also holds off spawning until the server's registry has arrived, so it never
    // builds void where an island stands.
    internal static class IslandClientRefresh {
        // Long enough for a slow handshake, short enough that a server without the mod (which Jotunn's
        // version check should already have refused) cannot hang a client at the loading screen.
        private const float SpawnWaitLimit = 30f;
        private static float spawnWaitStarted = -1f;
        private static bool generationChecked;

        private const float MinimapRegenDelay = 2f;
        private static Coroutine pendingMinimapRegen;
        private static bool firstSnapshotThisSession = true;

        // ---------------------------------------------------------------------------------------
        // Local state: what this client last saw, per world.
        // ---------------------------------------------------------------------------------------

        public class ClientState {
            // "<playerID>_<worldUID>" -> world generation the player last spawned into.
            public Dictionary<string, int> WorldGenerations = new Dictionary<string, int>();
            // "<worldUID>_<seed>" -> the islands baked into the cached minimap texture.
            public Dictionary<string, string> MinimapSignatures = new Dictionary<string, string>();
        }

        private static ClientState state;

        private static string StatePath => Path.Combine(Paths.ConfigPath, ValConfig.cfgFolder, "SavedData", "ClientState.yaml");

        private static ClientState State {
            get {
                if (state != null) { return state; }
                try {
                    if (File.Exists(StatePath)) {
                        state = YamlFormat.Default.Deserializer.Deserialize<ClientState>(File.ReadAllText(StatePath));
                    }
                } catch (Exception e) {
                    Logger.LogWarning($"Could not read {StatePath}: {e.Message}");
                }
                state ??= new ClientState();
                state.WorldGenerations ??= new Dictionary<string, int>();
                state.MinimapSignatures ??= new Dictionary<string, string>();
                return state;
            }
        }

        private static void SaveState() {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
                File.WriteAllText(StatePath, YamlFormat.Default.Serializer.Serialize(State));
            } catch (Exception e) {
                Logger.LogWarning($"Could not save {StatePath}: {e.Message}");
            }
        }

        // ---------------------------------------------------------------------------------------
        // Snapshot changes
        // ---------------------------------------------------------------------------------------

        internal static void OnSnapshotChanged(IslandSnapshot previous, IslandSnapshot next) {
            HashSet<int> known = new HashSet<int>(previous.All.Select(i => i.Id));
            List<IslandInfo> added = next.All.Where(i => known.Contains(i.Id) == false).ToList();
            if (added.Count == 0 && previous.All.Count == next.All.Count) { return; }

            // Vanilla's own biome caches, keyed by position, may hold answers from before the island.
            lock (WorldGenerator.s_cachedBiomes) { WorldGenerator.s_cachedBiomes.Clear(); }
            lock (WorldGenerator.s_cachedBiomeAreas) { WorldGenerator.s_cachedBiomeAreas.Clear(); }

            foreach (IslandInfo island in added) {
                InvalidateTerrain(island, next.SlotSize);
            }
            IslandWater.RefreshLoadedWater();
            RefreshMinimap(next);
        }

        private static bool Overlaps(Vector3 center, float halfExtent, IslandInfo island, int slotSize) {
            float half = slotSize * 0.5f + halfExtent;
            return Math.Abs(center.x - island.Center.x) < half && Math.Abs(center.z - island.Center.y) < half;
        }

        private static void InvalidateTerrain(IslandInfo island, int slotSize) {
            HeightmapBuilder builder = HeightmapBuilder.instance;
            if (builder != null) {
                lock (builder.m_lock) {
                    builder.m_ready.RemoveAll(d => Overlaps(d.m_center, d.m_width * d.m_scale * 0.5f, island, slotSize));
                }
            }
            foreach (Heightmap heightmap in Heightmap.GetAllHeightmaps()) {
                if (heightmap == null) { continue; }
                if (Overlaps(heightmap.transform.position, heightmap.m_width * heightmap.m_scale * 0.5f, island, slotSize) == false) { continue; }
                heightmap.m_buildData = null;
                heightmap.Poke();
            }
        }

        // Islands inside the minimap's area are drawn into its texture, which vanilla caches on disk per
        // seed. Regenerate it when the set of islands it should show has changed since it was cached.
        private static void RefreshMinimap(IslandSnapshot snapshot) {
            Minimap minimap = Minimap.instance;
            if (minimap == null || ZNet.World == null) { return; }
            string key = $"{ZNet.World.m_uid}_{ZNet.World.m_seed}";
            string signature = string.Join(",", snapshot.All
                .Where(i => IslandLayout.IsInsideMinimap(i, snapshot.SlotSize))
                .Select(i => i.Id)
                .OrderBy(id => id));
            // The map can be drawn before the registry arrives (a client draws it as soon as it knows the
            // seed), in which case this session's texture lacks the islands whatever the cache said.
            bool drawnWithoutIslands = firstSnapshotThisSession && minimap.m_hasGenerated && signature.Length > 0;
            firstSnapshotThisSession = false;
            State.MinimapSignatures.TryGetValue(key, out string cached);
            if (cached == signature && drawnWithoutIslands == false) { return; }
            State.MinimapSignatures[key] = signature;
            SaveState();

            if (minimap.m_hasGenerated == false) {
                // Not drawn yet this session: make sure it draws fresh rather than loading the old cache.
                Minimap.DeleteMapTextureData(ZNet.World.m_name);
                return;
            }
            if (pendingMinimapRegen != null) { minimap.StopCoroutine(pendingMinimapRegen); }
            pendingMinimapRegen = minimap.StartCoroutine(RegenerateMinimapSoon(minimap));
        }

        // Debounced, because a burst of island creation should cost one regeneration.
        private static IEnumerator RegenerateMinimapSoon(Minimap minimap) {
            yield return new WaitForSeconds(MinimapRegenDelay);
            pendingMinimapRegen = null;
            if (minimap != null) { minimap.ForceRegen(); }
        }

        // ---------------------------------------------------------------------------------------
        // Spawning
        // ---------------------------------------------------------------------------------------

        [HarmonyPatch(typeof(Game), nameof(Game.FindSpawnPoint))]
        private static class Game_FindSpawnPoint_Patch {
            private static bool Prefix(Game __instance, ref Vector3 point, ref bool usedLogoutPoint, ref bool __result) {
                if (ZNet.instance == null || ZNet.instance.IsServer()) {
                    CheckWorldGeneration(__instance.m_playerProfile);
                    return true;
                }
                if (IslandRegistry.HasSnapshot == false) {
                    if (spawnWaitStarted < 0f) { spawnWaitStarted = Time.realtimeSinceStartup; }
                    if (Time.realtimeSinceStartup - spawnWaitStarted < SpawnWaitLimit) {
                        point = Vector3.zero;
                        usedLogoutPoint = false;
                        __result = false;
                        return false;
                    }
                    Logger.LogWarning("The server's island registry never arrived; spawning without it.");
                }
                CheckWorldGeneration(__instance.m_playerProfile);
                return true;
            }
        }

        // After a regeneration the main world under a player's logout point, bed and explored map is
        // gone. Clear those so they spawn at the new Sacrificial Stones with a blank map. Island spawn
        // points are left alone, since islands are unchanged.
        private static void CheckWorldGeneration(PlayerProfile profile) {
            if (generationChecked || profile == null || ZNet.World == null) { return; }
            if (ZNet.instance.IsServer() == false && IslandRegistry.HasSnapshot == false) { return; }
            generationChecked = true;

            int generation = IslandLayout.Current.WorldGeneration;
            string key = $"{profile.GetPlayerID()}_{ZNet.World.m_uid}";
            bool known = State.WorldGenerations.TryGetValue(key, out int seen);
            if (known && seen == generation) { return; }
            State.WorldGenerations[key] = generation;
            SaveState();
            // A player new to this world, or to this mod, has nothing stale to clear.
            if (known == false && generation == 0) { return; }
            if (known == false && profile.HaveLogoutPoint() == false && profile.HaveCustomSpawnPoint() == false) { return; }

            Logger.LogInfo($"The world has been regenerated since this character last played here (generation {seen} -> {generation}); resetting main world spawn points and map.");
            if (profile.HaveLogoutPoint() && IslandLayout.IsInIslandSlot(profile.GetLogoutPoint()) == false) {
                profile.ClearLoguoutPoint();
            }
            if (profile.HaveCustomSpawnPoint() && IslandLayout.IsInIslandSlot(profile.GetCustomSpawnPoint()) == false) {
                profile.ClearCustomSpawnPoint();
            }
            profile.SetMapData(null);
            if (Minimap.instance != null && Minimap.instance.m_hasGenerated) {
                Minimap.instance.Reset();
            }
        }

        // Back to a clean slate when leaving a world.
        [HarmonyPatch(typeof(ZNet), nameof(ZNet.OnDestroy))]
        private static class ZNet_OnDestroy_Patch {
            private static void Postfix() {
                IslandRegistry.Unload();
                spawnWaitStarted = -1f;
                generationChecked = false;
                pendingMinimapRegen = null;
                firstSnapshotThisSession = true;
            }
        }
    }
}
