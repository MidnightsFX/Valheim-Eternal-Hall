using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Fills islands with their biome: the monument, a handful of the biome's locations, and vegetation.
    //
    // Vanilla location generation only looks inside the world disc, so islands get their locations
    // registered directly when they are created. ZoneSystem then spawns them, dungeons included, the
    // first time each zone generates, exactly as it does for any other location.
    internal static class IslandPopulation {
        // Server only. Called once, when an island is created.
        internal static void RegisterIslandLocations(IslandInfo island) {
            ZoneSystem zoneSystem = ZoneSystem.instance;
            if (zoneSystem == null || IslandRegistry.IsServer == false) { return; }

            Vector3 center = island.CenterPosition(IslandTerrain.GetHeight(island, island.Center.x, island.Center.y, out _));
            ZoneSystem.ZoneLocation monument = zoneSystem.GetLocation(IslandMonument.LocationName);
            if (monument != null) {
                zoneSystem.RegisterLocation(monument, center, false);
            } else {
                Logger.LogError($"The island monument location is missing; island #{island.Id} will have no way home.");
            }

            int wanted = ValConfig.LocationsPerIsland.Value;
            if (wanted <= 0) { return; }

            HashSet<string> deny = new HashSet<string>(
                ValConfig.IslandLocationDenyList.Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            List<ZoneSystem.ZoneLocation> candidates = zoneSystem.m_locations
                .Where(l => l.m_enable && l.m_prefab.IsValid && l.m_quantity > 0 && l.m_unique == false && l.m_snapToWater == false
                    && (l.m_biome & island.Biome) != 0
                    && deny.Contains(l.m_prefab.Name) == false
                    && l.m_prefab.Name != IslandMonument.LocationName)
                .ToList();
            if (candidates.Count == 0) {
                Logger.LogDebug($"No locations are available for {island.Biome} islands.");
                return;
            }

            System.Random rng = new System.Random(island.Seed);
            List<Vector2s> zones = LandZones(island, zoneSystem).OrderBy(_ => rng.Next()).ToList();

            // Distinct locations first, weighted towards those vanilla places most often.
            List<ZoneSystem.ZoneLocation> picks = new List<ZoneSystem.ZoneLocation>();
            List<ZoneSystem.ZoneLocation> pool = new List<ZoneSystem.ZoneLocation>(candidates);
            while (picks.Count < wanted && pool.Count > 0) {
                ZoneSystem.ZoneLocation pick = WeightedPick(pool, rng);
                picks.Add(pick);
                pool.Remove(pick);
                if (pool.Count == 0 && picks.Count < wanted) { pool.AddRange(candidates); }
            }

            int placed = 0;
            foreach (ZoneSystem.ZoneLocation location in picks) {
                if (TryPlace(island, location, zones, rng, zoneSystem)) { placed++; }
            }
            Logger.LogDebug($"Registered {placed} locations on island #{island.Id}.");
        }

        private static ZoneSystem.ZoneLocation WeightedPick(List<ZoneSystem.ZoneLocation> pool, System.Random rng) {
            double total = pool.Sum(l => Math.Sqrt(l.m_quantity));
            double roll = rng.NextDouble() * total;
            foreach (ZoneSystem.ZoneLocation location in pool) {
                roll -= Math.Sqrt(location.m_quantity);
                if (roll <= 0) { return location; }
            }
            return pool[pool.Count - 1];
        }

        // Zones whose centre is well inland, excluding the monument's zone and its neighbours.
        private static IEnumerable<Vector2s> LandZones(IslandInfo island, ZoneSystem zoneSystem) {
            Vector2s centerZone = ZoneSystem.GetZone(island.CenterPosition());
            int reach = Mathf.CeilToInt(island.LandRadius / ZoneSystem.c_ZoneSize) + 1;
            for (int dx = -reach; dx <= reach; dx++) {
                for (int dz = -reach; dz <= reach; dz++) {
                    if (Math.Abs(dx) <= 1 && Math.Abs(dz) <= 1) { continue; }
                    Vector2s zone = new Vector2s(centerZone.x + dx, centerZone.y + dz);
                    if (zoneSystem.m_locationInstances.ContainsKey(zone)) { continue; }
                    if (IslandTerrain.IsOnLand(island, ZoneSystem.GetZonePos(zone), 20f) == false) { continue; }
                    yield return zone;
                }
            }
        }

        private static bool TryPlace(IslandInfo island, ZoneSystem.ZoneLocation location, List<Vector2s> zones, System.Random rng, ZoneSystem zoneSystem) {
            float radius = Mathf.Max(location.m_exteriorRadius, location.m_interiorRadius);
            float spread = Mathf.Max(0f, ZoneSystem.c_ZoneSize * 0.5f - radius);
            for (int i = 0; i < zones.Count; i++) {
                Vector2s zone = zones[i];
                Vector3 position = ZoneSystem.GetZonePos(zone);
                position.x += (float)(rng.NextDouble() * 2.0 - 1.0) * spread;
                position.z += (float)(rng.NextDouble() * 2.0 - 1.0) * spread;
                position.y = IslandTerrain.GetHeight(island, position.x, position.z, out _);
                float altitude = position.y - ZoneSystem.c_WaterLevel;
                if (altitude < location.m_minAltitude || altitude > location.m_maxAltitude) { continue; }
                zoneSystem.RegisterLocation(location, position, false);
                zones.RemoveAt(i);
                return true;
            }
            return false;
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
