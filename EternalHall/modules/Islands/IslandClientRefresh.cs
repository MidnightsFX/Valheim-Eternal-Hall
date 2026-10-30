using BepInEx;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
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

        // Island slots drawn into the minimap texture this session; null until the map is drawn.
        private static HashSet<string> drawnSlots;

        // ---------------------------------------------------------------------------------------
        // Local state: what this client last saw, per world.
        // ---------------------------------------------------------------------------------------

        public class ClientState {
            // "<playerID>_<worldUID>" -> world generation the player last spawned into.
            public Dictionary<string, int> WorldGenerations = new Dictionary<string, int>();
            // "<worldUID>_<seed>" -> the island slots baked into vanilla's cached minimap texture on disk.
            public Dictionary<string, List<string>> MinimapSlots = new Dictionary<string, List<string>>();
        }

        private static ClientState state;

        private static string StatePath => Path.Combine(Paths.ConfigPath, ValConfig.cfgFolder, "SavedData", "ClientState.yaml");

        private static ClientState State {
            get {
                if (state != null) { return state; }
                try {
                    if (File.Exists(StatePath)) {
                        // Tolerant, because older versions stored the minimap cache under another key.
                        state = YamlFormat.Default.TolerantDeserializer.Deserialize<ClientState>(File.ReadAllText(StatePath));
                    }
                } catch (Exception e) {
                    Logger.LogWarning($"Could not read {StatePath}: {e.Message}");
                }
                state ??= new ClientState();
                state.WorldGenerations ??= new Dictionary<string, int>();
                state.MinimapSlots ??= new Dictionary<string, List<string>>();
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
            SyncMinimap();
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

        // ---------------------------------------------------------------------------------------
        // Minimap
        // ---------------------------------------------------------------------------------------

        // Islands inside the minimap's area are drawn into its texture. Vanilla can only redraw the whole
        // texture, which samples every pixel of the map on the main thread and froze every client for about
        // six seconds whenever anyone created an island. Instead only the pixels inside slots whose island
        // came or went are redrawn, with vanilla's own sampling, which costs milliseconds per island.
        //
        // Vanilla caches the texture on disk per seed, and only its own full draw writes that cache, so the
        // client state remembers which slots that draw included. After the cache loads, the slots created
        // since are drawn in. There are only so many slots inside the map, so this stays well under a
        // second, and the registry always arrives while the loading screen is still up.

        private static string MinimapKey => $"{ZNet.World.m_uid}_{ZNet.World.m_seed}";

        private static string SlotId(IslandInfo island, int slotSize) {
            return $"{Mathf.RoundToInt(island.Center.x)},{Mathf.RoundToInt(island.Center.y)},{slotSize / 2}";
        }

        // The slots the minimap should show: every island slot that overlaps its texture.
        private static HashSet<string> MapSlots(Minimap minimap) {
            IslandSnapshot snapshot = IslandLayout.Current;
            float mapHalf = minimap.m_textureSize * minimap.m_pixelSize * 0.5f;
            float half = snapshot.SlotSize * 0.5f;
            return new HashSet<string>(snapshot.All
                .Where(i => Math.Abs(i.Center.x) - half < mapHalf && Math.Abs(i.Center.y) - half < mapHalf)
                .Select(i => SlotId(i, snapshot.SlotSize)));
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.GenerateWorldMap))]
        private static class Minimap_GenerateWorldMap_Patch {
            // A full draw shows whatever islands are known now, and vanilla caches it on disk.
            private static void Postfix(Minimap __instance) {
                if (ZNet.World == null) { return; }
                drawnSlots = MapSlots(__instance);
                if (FileHelpers.LocalStorageSupport != LocalStorageSupport.Supported) { return; }
                State.MinimapSlots[MinimapKey] = drawnSlots.OrderBy(s => s, StringComparer.Ordinal).ToList();
                SaveState();
            }
        }

        [HarmonyPatch(typeof(Minimap), nameof(Minimap.TryLoadMinimapTextureData))]
        private static class Minimap_TryLoadMinimapTextureData_Patch {
            private static void Postfix(bool __result) {
                if (__result == false || ZNet.World == null) { return; }
                State.MinimapSlots.TryGetValue(MinimapKey, out List<string> cached);
                drawnSlots = new HashSet<string>(cached ?? new List<string>());
                SyncMinimap();
            }
        }

        // Redraws the slots where the texture and the registry disagree.
        private static void SyncMinimap() {
            Minimap minimap = Minimap.instance;
            if (minimap == null || drawnSlots == null || IslandRegistry.HasSnapshot == false) { return; }
            if (WorldGenerator.instance == null) { return; }

            HashSet<string> wanted = MapSlots(minimap);
            List<string> changed = wanted.Where(s => drawnSlots.Contains(s) == false)
                .Concat(drawnSlots.Where(s => wanted.Contains(s) == false))
                .ToList();
            drawnSlots = wanted;
            if (changed.Count == 0) { return; }

            Stopwatch timer = Stopwatch.StartNew();
            int drawn = 0;
            foreach (string slot in changed) {
                string[] parts = slot.Split(',');
                if (parts.Length != 3 || int.TryParse(parts[0], out int x) == false
                    || int.TryParse(parts[1], out int z) == false || int.TryParse(parts[2], out int half) == false) { continue; }
                if (DrawArea(minimap, x, z, half)) { drawn++; }
            }
            if (drawn == 0) { return; }
            minimap.m_forestMaskTexture.Apply();
            minimap.m_mapTexture.Apply();
            minimap.m_heightTexture.Apply();
            Logger.LogDebug($"Redrew {drawn} island slot(s) on the minimap in {timer.ElapsedMilliseconds} ms.");
        }

        // Redraws every pixel that samples inside the square, exactly as Minimap.GenerateWorldMap draws it.
        // Callers Apply the textures afterwards.
        private static bool DrawArea(Minimap minimap, int centerX, int centerZ, int half) {
            int size = minimap.m_textureSize;
            float pixelSize = minimap.m_pixelSize;
            if (PixelRange(centerX, half, size, pixelSize, out int x0, out int x1) == false) { return false; }
            if (PixelRange(centerZ, half, size, pixelSize, out int y0, out int y1) == false) { return false; }

            int width = x1 - x0 + 1;
            int height = y1 - y0 + 1;
            Color32[] biomeColors = new Color32[width * height];
            Color32[] maskColors = new Color32[width * height];
            Color[] heights = new Color[width * height];
            WorldGenerator generator = WorldGenerator.instance;
            int textureHalf = size / 2;
            float pixelHalf = pixelSize / 2f;
            for (int i = 0; i < height; i++) {
                float wy = (float)(y0 + i - textureHalf) * pixelSize + pixelHalf;
                for (int j = 0; j < width; j++) {
                    float wx = (float)(x0 + j - textureHalf) * pixelSize + pixelHalf;
                    Heightmap.Biome biome = generator.GetBiome(wx, wy);
                    float biomeHeight = generator.GetBiomeHeight(biome, wx, wy, out _);
                    int index = i * width + j;
                    biomeColors[index] = minimap.GetPixelColor(biome);
                    maskColors[index] = minimap.GetMaskColor(wx, wy, biomeHeight, biome);
                    heights[index].r = biomeHeight;
                }
            }
            minimap.m_forestMaskTexture.SetPixels32(x0, y0, width, height, maskColors);
            minimap.m_mapTexture.SetPixels32(x0, y0, width, height, biomeColors);
            minimap.m_heightTexture.SetPixels(x0, y0, width, height, heights);
            return true;
        }

        // The texture columns (or rows) whose sample point falls within half of center, plus one either
        // side so rounding never leaves an edge pixel stale. Redrawing an unchanged pixel is harmless.
        private static bool PixelRange(int center, int half, int size, float pixelSize, out int first, out int last) {
            float offset = size / 2 - 0.5f;
            first = Math.Max(Mathf.FloorToInt((center - half) / pixelSize + offset) - 1, 0);
            last = Math.Min(Mathf.CeilToInt((center + half) / pixelSize + offset) + 1, size - 1);
            return first <= last;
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
                drawnSlots = null;
            }
        }
    }
}
