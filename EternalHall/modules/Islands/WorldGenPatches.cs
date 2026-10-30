using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Teaches the world generator about island slots. Outside a slot every patch falls straight through
    // to vanilla after a distance check. These run on HeightmapBuilder's worker thread, so they only read
    // the published IslandSnapshot.
    //
    // Vanilla treats everything past the edge as Ashlands or Deep North ocean with the floor at -400m.
    // Inside an island slot these report the island's biome, its terrain, and a biome sector for it.
    //
    // Other world mods prefix the same methods. Expand World Data answers GetBiome, IsAshlands and
    // GetAshlandsOceanGradient from its own world rules, which make everything out here ocean, and registers
    // them when a world loads, after these. HarmonyX runs every prefix even once one has skipped the original,
    // so the last to set the result wins. These run last (Priority.Last): at an island the island's answer
    // stands, and anywhere else they return untouched and leave the other mod's answer alone.
    internal static class WorldGenPatches {
        private static readonly Dictionary<Heightmap.Biome, BiomeSector> sectors = new Dictionary<Heightmap.Biome, BiomeSector>();
        private static readonly object sectorLock = new object();

        // One shared sector per biome, built on first use. A sector without world data has no alt-biome
        // modifiers, which is right: islands are plain examples of their biome.
        internal static BiomeSector SectorFor(Heightmap.Biome biome) {
            lock (sectorLock) {
                if (sectors.TryGetValue(biome, out BiomeSector sector) == false) {
                    sector = new BiomeSector(null, biome);
                    sectors[biome] = sector;
                }
                return sector;
            }
        }

        // Within the slot the island biome reaches to the rim; the void past it reports ocean.
        private static bool TryIslandBiome(float wx, float wz, out Heightmap.Biome biome) {
            biome = Heightmap.Biome.None;
            if (IslandLayout.TryGetIsland(wx, wz, out IslandInfo island, out Vector2 local) == false) { return false; }
            biome = local.magnitude <= island.RimRadius ? island.Biome : Heightmap.Biome.Ocean;
            return true;
        }

        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GetBiome), new[] { typeof(float), typeof(float), typeof(float), typeof(bool) })]
        private static class WorldGenerator_GetBiome_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(WorldGenerator __instance, float wx, float wy, float oceanLevel, bool waterAlwaysOcean, ref Heightmap.Biome __result) {
                if (__instance == IslandTerrain.Generator) { return true; }
                if (IslandLayout.TryGetIsland(wx, wy, out IslandInfo island, out Vector2 local) == false) { return true; }
                if (local.magnitude > island.RimRadius
                    || (waterAlwaysOcean && IslandTerrain.GetHeight(island, wx, wy, out _) <= oceanLevel)) {
                    __result = Heightmap.Biome.Ocean;
                } else {
                    __result = island.Biome;
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GetBiomeHeight))]
        private static class WorldGenerator_GetBiomeHeight_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(WorldGenerator __instance, float wx, float wy, ref Color mask, ref float __result) {
                if (__instance == IslandTerrain.Generator) { return true; }
                if (IslandLayout.TryGetIsland(wx, wy, out IslandInfo island) == false) { return true; }
                // Whatever biome the caller blended for, the island's own terrain is the answer.
                __result = IslandTerrain.GetHeight(island, wx, wy, out mask);
                return false;
            }
        }

        // The island generator only: its base shape is the island's, not a continent's.
        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GetBaseHeight))]
        private static class WorldGenerator_GetBaseHeight_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(WorldGenerator __instance, float wx, float wy, ref float __result) {
                if (IslandTerrain.IsSampling(__instance) == false) { return true; }
                __result = IslandTerrain.GetBaseHeight(wx, wy);
                return false;
            }
        }

        // Biome sectors drive heightmap corner biomes, weather, spawns, discovery and vegetation. Vanilla
        // clamps far points to the edge of its 2048 grid, which is open ocean.
        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GetBiomeSector), new[] { typeof(float), typeof(float), typeof(bool) })]
        private static class WorldGenerator_GetBiomeSector_Float_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(WorldGenerator __instance, float wx, float wy, ref BiomeSector __result) {
                if (__instance == IslandTerrain.Generator) { return true; }
                if (TryIslandBiome(wx, wy, out Heightmap.Biome biome) == false) { return true; }
                __result = SectorFor(biome);
                return false;
            }
        }

        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GetBiomeSector), new[] { typeof(Vector3), typeof(bool) })]
        private static class WorldGenerator_GetBiomeSector_Vector_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(WorldGenerator __instance, Vector3 worldPos, ref BiomeSector __result) {
                if (__instance == IslandTerrain.Generator) { return true; }
                if (TryIslandBiome(worldPos.x, worldPos.z, out Heightmap.Biome biome) == false) { return true; }
                __result = SectorFor(biome);
                return false;
            }
        }

        // Everything far enough out to hold an island is inside vanilla's Ashlands or Deep North ring,
        // which would bring their weather, boiling sea and wave damping to every island.
        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.IsAshlands))]
        private static class WorldGenerator_IsAshlands_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(float x, float y, ref bool __result) {
                if (IslandLayout.TryGetIsland(x, y, out IslandInfo island) == false) { return true; }
                __result = island.Biome == Heightmap.Biome.AshLands;
                return false;
            }
        }

        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.IsDeepnorth))]
        private static class WorldGenerator_IsDeepnorth_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(float x, float y, ref bool __result) {
                if (IslandLayout.TryGetIsland(x, y, out IslandInfo island) == false) { return true; }
                __result = island.Biome == Heightmap.Biome.DeepNorth;
                return false;
            }
        }

        // Positive is past the Ashlands shore, where the sea boils. Only an Ashlands island's sea does.
        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GetAshlandsOceanGradient), new[] { typeof(float), typeof(float) })]
        private static class WorldGenerator_GetAshlandsOceanGradient_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(float x, float y, ref float __result) {
                if (IslandLayout.TryGetIsland(x, y, out IslandInfo island) == false) { return true; }
                __result = island.Biome == Heightmap.Biome.AshLands ? 1f : -1f;
                return false;
            }
        }

        // Deep North wave damping is a distance check from its own centre.
        [HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.DeepNorthWaveFade))]
        private static class WorldGenerator_DeepNorthWaveFade_Patch {
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(float wx, float wy, ref double __result) {
                if (IslandLayout.TryGetIsland(wx, wy, out IslandInfo island) == false) { return true; }
                __result = island.Biome == Heightmap.Biome.DeepNorth ? 1.0 : 0.0;
                return false;
            }
        }
    }
}
