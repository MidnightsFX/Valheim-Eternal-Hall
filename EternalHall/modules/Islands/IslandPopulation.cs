using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Fills islands with their biome: the monument, any locations asked for, and vegetation.
    //
    // Vanilla location generation only looks inside the world disc, so islands get their locations
    // registered directly when they are created. ZoneSystem then spawns them, dungeons included, the
    // first time each zone generates, exactly as it does for any other location.
    //
    // By default an island gets its monument and nothing else. The server's config, or a mod requesting
    // an island through the API, can ask for a few of the biome's locations. Island locations never count
    // against vanilla's per-location quantity, so they never cost the main world one of its own.
    internal static class IslandPopulation {
        // Never placed on an island, whatever the config or another mod asks for. StartTemple carries the
        // boss stones, and Hildir's camp and her quest dungeons (Hildir_camp, _crypt, _cave,
        // _plainsfortress) drive a quest line that expects to find them in the main world.
        private static bool NeverOnIslands(string locationName) {
            return locationName == "StartTemple" || locationName.StartsWith("Hildir_", StringComparison.OrdinalIgnoreCase);
        }

        // A location's whole footprint stays at least this far from the monument at the island's centre.
        private const float MonumentClearance = 24f;
        private const int PointsTriedPerZone = 6;

        // The locations a new island gets besides its monument.
        internal sealed class LocationRequest {
            // How many to place; 0 places none.
            internal int Count;
            // Location prefab names to pick from. Empty picks from every eligible location of the island's biome.
            internal HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // The config's list serves every island type at once, so each island only takes the names of its own
            // biome. A mod naming locations for one island means exactly those, whatever their biome.
            internal bool NamesFollowBiome;

            internal static LocationRequest FromConfig() {
                return new LocationRequest() {
                    Count = ValConfig.LocationsPerIsland.Value,
                    Names = SplitNames(ValConfig.IslandLocationAllowList.Value),
                    NamesFollowBiome = true,
                };
            }
        }

        internal static HashSet<string> SplitNames(string list) {
            return new HashSet<string>((list ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);
        }

        // Server only. Called once, when an island is created. A null request uses the server's config.
        internal static void RegisterIslandLocations(IslandInfo island, LocationRequest request) {
            ZoneSystem zoneSystem = ZoneSystem.instance;
            if (zoneSystem == null || IslandRegistry.IsServer == false) { return; }

            Vector3 center = island.CenterPosition(IslandTerrain.GetHeight(island, island.Center.x, island.Center.y, out _));
            ZoneSystem.ZoneLocation monument = zoneSystem.GetLocation(IslandMonument.LocationName);
            if (monument != null) {
                zoneSystem.RegisterLocation(monument, center, false);
            } else {
                Logger.LogError($"The island monument location is missing; island #{island.Id} will have no way home.");
            }

            request ??= LocationRequest.FromConfig();
            if (request.Count <= 0) { return; }

            HashSet<string> deny = SplitNames(ValConfig.IslandLocationDenyList.Value);
            List<ZoneSystem.ZoneLocation> candidates = zoneSystem.m_locations.Where(l => IsEligible(l, island, request, deny)).ToList();
            if (candidates.Count == 0) {
                Logger.LogWarning($"Island #{island.Id} ({island.Biome}) was asked for {request.Count} locations, but none are eligible.");
                return;
            }

            System.Random rng = new System.Random(island.Seed);
            List<Vector2s> zones = FreeZones(island, zoneSystem).OrderBy(_ => rng.Next()).ToList();

            // Distinct locations first, weighted towards those vanilla places most often.
            List<ZoneSystem.ZoneLocation> picks = new List<ZoneSystem.ZoneLocation>();
            List<ZoneSystem.ZoneLocation> pool = new List<ZoneSystem.ZoneLocation>(candidates);
            while (picks.Count < request.Count && pool.Count > 0) {
                ZoneSystem.ZoneLocation pick = WeightedPick(pool, rng);
                picks.Add(pick);
                pool.Remove(pick);
                if (pool.Count == 0 && picks.Count < request.Count) { pool.AddRange(candidates); }
            }

            List<string> placed = new List<string>();
            foreach (ZoneSystem.ZoneLocation location in picks) {
                if (TryPlace(island, location, zones, rng, zoneSystem)) { placed.Add(location.m_prefab.Name); }
            }
            Logger.LogDebug($"Registered {placed.Count} of {request.Count} locations on island #{island.Id}: {string.Join(", ", placed)}.");
        }

        private static bool IsEligible(ZoneSystem.ZoneLocation location, IslandInfo island, LocationRequest request, HashSet<string> deny) {
            if (location.m_enable == false || location.m_prefab.IsValid == false) { return false; }
            string name = location.m_prefab.Name;
            if (NeverOnIslands(name) || deny.Contains(name) || name == IslandMonument.LocationName) { return false; }
            // A unique location belongs to the main world, and one that snaps to water has none to snap to.
            if (location.m_unique || location.m_snapToWater) { return false; }
            bool biomeMatches = (location.m_biome & island.Biome) != 0;
            if (request.Names.Count == 0) { return location.m_quantity > 0 && biomeMatches; }
            return request.Names.Contains(name) && (request.NamesFollowBiome == false || biomeMatches);
        }

        private static ZoneSystem.ZoneLocation WeightedPick(List<ZoneSystem.ZoneLocation> pool, System.Random rng) {
            // A named location vanilla never places on its own still gets a share.
            double total = pool.Sum(l => Math.Sqrt(Math.Max(l.m_quantity, 1)));
            double roll = rng.NextDouble() * total;
            foreach (ZoneSystem.ZoneLocation location in pool) {
                roll -= Math.Sqrt(Math.Max(location.m_quantity, 1));
                if (roll <= 0) { return location; }
            }
            return pool[pool.Count - 1];
        }

        // Every zone over the island that is not the monument's and holds no location yet. Vanilla keeps one
        // location per zone, so each placed location uses up its zone.
        private static IEnumerable<Vector2s> FreeZones(IslandInfo island, ZoneSystem zoneSystem) {
            Vector2s centerZone = ZoneSystem.GetZone(island.CenterPosition());
            // The coast can reach 1.18 times the land radius.
            int reach = Mathf.CeilToInt(island.LandRadius * 1.2f / ZoneSystem.c_ZoneSize);
            for (int dx = -reach; dx <= reach; dx++) {
                for (int dz = -reach; dz <= reach; dz++) {
                    Vector2s zone = new Vector2s(centerZone.x + dx, centerZone.y + dz);
                    if (zone == centerZone || zoneSystem.m_locationInstances.ContainsKey(zone)) { continue; }
                    yield return zone;
                }
            }
        }

        // Tries a few points in each free zone. Like vanilla, a location stays inside its zone; on top of that
        // its whole footprint must be inland of the beach and clear of the monument.
        private static bool TryPlace(IslandInfo island, ZoneSystem.ZoneLocation location, List<Vector2s> zones, System.Random rng, ZoneSystem zoneSystem) {
            float radius = Mathf.Max(location.m_exteriorRadius, location.m_interiorRadius);
            float spread = Mathf.Max(0f, ZoneSystem.c_ZoneSize * 0.5f - radius - 1f);
            Vector3 monument = island.CenterPosition();
            for (int i = 0; i < zones.Count; i++) {
                Vector3 zoneCenter = ZoneSystem.GetZonePos(zones[i]);
                for (int attempt = 0; attempt < PointsTriedPerZone; attempt++) {
                    Vector3 position = zoneCenter;
                    position.x += (float)(rng.NextDouble() * 2.0 - 1.0) * spread;
                    position.z += (float)(rng.NextDouble() * 2.0 - 1.0) * spread;
                    if (IslandTerrain.IsOnLand(island, position, radius) == false) { continue; }
                    if (Utils.DistanceXZ(position, monument) < MonumentClearance + radius) { continue; }
                    position.y = IslandTerrain.GetHeight(island, position.x, position.z, out _);
                    float altitude = position.y - ZoneSystem.c_WaterLevel;
                    if (altitude < location.m_minAltitude || altitude > location.m_maxAltitude) { continue; }
                    zoneSystem.RegisterLocation(location, position, false);
                    zones.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        // Vanilla places a location until the world holds its quantity, counting every instance it knows of.
        // Island instances would make it place that many fewer in the main world the next time locations
        // generate (after a regeneration, genloc, or a mod adding locations), so they are left out of the count.
        [HarmonyPatch(typeof(ZoneSystem), nameof(ZoneSystem.CountNrOfLocation))]
        private static class ZoneSystem_CountNrOfLocation_Patch {
            private static void Postfix(ZoneSystem __instance, ZoneSystem.ZoneLocation location, ref int __result) {
                if (__result <= 0) { return; }
                string name = location.m_prefab.Name;
                foreach (ZoneSystem.LocationInstance instance in __instance.m_locationInstances.Values) {
                    if (instance.m_location.m_prefab.Name == name && IslandLayout.IsInIslandSlot(instance.m_position)) { __result--; }
                }
            }
        }

        // Regenerating locations drops every unplaced location instance, which would strip an island of
        // the locations registered for zones nobody has visited yet. Put the island ones back.
        [HarmonyPatch(typeof(ZoneSystem), nameof(ZoneSystem.ClearNonPlacedLocations))]
        private static class ZoneSystem_ClearNonPlacedLocations_Patch {
            private static void Prefix(ZoneSystem __instance, out List<ZoneSystem.LocationInstance> __state) {
                __state = __instance.m_locationInstances.Values
                    .Where(l => l.m_placed == false && IslandLayout.IsInIslandSlot(l.m_position))
                    .ToList();
            }

            private static void Postfix(ZoneSystem __instance, List<ZoneSystem.LocationInstance> __state) {
                foreach (ZoneSystem.LocationInstance instance in __state) {
                    __instance.RegisterLocation(instance.m_location, instance.m_position, false);
                }
            }
        }

        // Vegetation can be limited to a distance band from the world centre, which every island is far
        // outside. Island points report the distance their biome normally grows at instead.
        [HarmonyPatch(typeof(ZoneSystem), nameof(ZoneSystem.PlaceVegetation))]
        private static class ZoneSystem_PlaceVegetation_Patch {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
                MethodInfo lengthXZ = AccessTools.Method(typeof(Utils), nameof(Utils.LengthXZ), new[] { typeof(Vector3) });
                MethodInfo replacement = AccessTools.Method(typeof(IslandTerrain), nameof(IslandTerrain.DistanceForVegetation));
                int replaced = 0;
                foreach (CodeInstruction instruction in instructions) {
                    if (instruction.Calls(lengthXZ)) {
                        instruction.opcode = OpCodes.Call;
                        instruction.operand = replacement;
                        replaced++;
                    }
                    yield return instruction;
                }
                if (replaced == 0) {
                    Logger.LogWarning("PlaceVegetation no longer measures distance from the world centre the expected way; " +
                        "island vegetation with distance limits may not spawn.");
                }
            }
        }

        // ---------------------------------------------------------------------------------------
        // Recovery (server)
        // ---------------------------------------------------------------------------------------

        // Rebuilds registry entries for islands whose monument exists in the world save but which the
        // sidecar file does not know about.
        internal static IEnumerator RecoverFromMonuments() {
            List<ZDO> monuments = new List<ZDO>();
            int index = 0;
            while (ZDOMan.instance != null && ZDOMan.instance.GetAllZDOsWithPrefabIterative(IslandMonument.PrefabName, monuments, ref index) == false) {
                yield return null;
            }
            bool changed = false;
            foreach (ZDO zdo in monuments) {
                IslandRecord record = IslandMonument.ReadRecord(zdo, out int noiseSeed, out int slotSize);
                if (record != null && IslandRegistry.Recover(record, noiseSeed, slotSize)) { changed = true; }
            }
            if (changed) {
                IslandRegistry.PublishLocal();
                IslandRegistry.ServerSave();
            }
        }
    }
}
