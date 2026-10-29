using HarmonyLib;
using System;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Island water as it is drawn.
    //
    // The water shader keeps its own copy of two world-edge rules, set on every water material rather than
    // in code: past _WaterEdge (10,500m from the origin, the line GetWaterSurface uses) it lowers the
    // surface by 100m, and past _AshlandsDistance (12,000m around (0, 4,000), the ring WorldGenerator.
    // IsAshlands uses) it blends to Ashlands colours. Every island lies past the first and many past the
    // second, so EdgePatches alone would float ships on a sea drawn 100m down, its floor showing, often red.
    //
    // The shader measures only from the origin, so its drop can't follow an island's round rim. Each zone's
    // sea is drawn whole as sea or as void instead: sea when any part of the zone lies inside a rim, so no
    // part of an island's sea ever shows its floor. The drawn edge is up to a zone outside the rim, and that
    // strip is where things sink through flat-looking water as they fall off the island.
    //
    // EnvMan's far-water plane, which draws the water past the loaded zones, is drawn flat while the camera
    // is in an island slot.
    internal static class IslandWater {
        private static readonly int WaterEdge = Shader.PropertyToID("_WaterEdge");
        // Further out than any island slot.
        private const float NoEdge = 1000000f;

        // Each normal colour and its Ashlands counterpart. Making a pair match takes the shader's distance
        // blend between them out of play.
        private static readonly int[][] ColorPairs = {
            new[] { Shader.PropertyToID("_SurfaceColor"), Shader.PropertyToID("_AshlandsSurfaceColor") },
            new[] { Shader.PropertyToID("_ColorTop"), Shader.PropertyToID("_AshlandsColorTop") },
            new[] { Shader.PropertyToID("_ColorBottom"), Shader.PropertyToID("_AshlandsColorBottom") },
            new[] { Shader.PropertyToID("_ColorBottomShallow"), Shader.PropertyToID("_AshlandsColorBottomShallow") },
            new[] { Shader.PropertyToID("_FoamColor"), Shader.PropertyToID("_AshlandsFoamColor") },
        };

        private static MaterialPropertyBlock block;

        private static EnvMan farWaterOwner;
        private static MeshRenderer farWater;
        // The island the far-water plane is drawn for, or -1 when it is drawn as the material has it.
        private static int farWaterIsland = -1;

        // The island whose sea reaches into the zone centred here, if any. Rims are further apart than a
        // zone is wide (IslandLayout.RimRadiusFor), so no zone reaches two.
        internal static IslandInfo SeaReaching(Vector3 zoneCenter) {
            const float half = ZoneSystem.c_ZoneSizeHalf;
            for (int corner = 0; corner < 4; corner++) {
                float x = zoneCenter.x + ((corner & 1) == 0 ? -half : half);
                float z = zoneCenter.z + ((corner & 2) == 0 ? -half : half);
                if (IslandLayout.TryGetIsland(x, z, out IslandInfo island) == false) { continue; }
                // The zone's nearest point to the island centre.
                float dx = Math.Max(Math.Abs(zoneCenter.x - island.Center.x) - half, 0f);
                float dz = Math.Max(Math.Abs(zoneCenter.z - island.Center.y) - half, 0f);
                if (dx * dx + dz * dz < island.RimRadius * island.RimRadius) { return island; }
            }
            return null;
        }

        // Sea water follows its zone. Pools, hot tubs and dungeon water (a forced depth) belong to whichever
        // island slot they stand in.
        private static IslandInfo IslandFor(WaterVolume volume) {
            Vector3 position = volume.transform.position;
            if (volume.m_forceDepth < 0f) {
                return SeaReaching(ZoneSystem.GetZonePos(ZoneSystem.GetZone(position)));
            }
            IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island);
            return island;
        }

        // Draws the renderer's water as the island's sea. Done through the property block, which vanilla's
        // Water component reads before it writes its draw distance there, so both survive.
        private static void Apply(Renderer renderer, IslandInfo island) {
            Material material = renderer.sharedMaterial;
            if (material == null || material.HasProperty(WaterEdge) == false) { return; }
            block ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.SetFloat(WaterEdge, NoEdge);
            bool ashlands = island.Biome == Heightmap.Biome.AshLands;
            foreach (int[] pair in ColorPairs) {
                if (material.HasProperty(pair[0]) == false || material.HasProperty(pair[1]) == false) { continue; }
                Color color = material.GetColor(ashlands ? pair[1] : pair[0]);
                block.SetColor(pair[0], color);
                block.SetColor(pair[1], color);
            }
            renderer.SetPropertyBlock(block);
        }

        // Drops the overrides. Clearing the block drops Water's draw distance too, so it is asked to put
        // that back.
        private static void Clear(Renderer renderer) {
            renderer.SetPropertyBlock(null);
            renderer.GetComponent<Water>()?.ApplySettings();
        }

        private static void ApplyTo(WaterVolume volume) {
            if (volume.m_waterSurface == null) { return; }
            IslandInfo island = IslandFor(volume);
            if (island != null) { Apply(volume.m_waterSurface, island); }
        }

        // Water loaded before an island arrived was drawn as void. Islands are only ever added during a
        // session, so nothing drawn as sea has to go back.
        internal static void RefreshLoadedWater() {
            foreach (WaterVolume volume in WaterVolume.Instances) {
                ApplyTo(volume);
            }
        }

        [HarmonyPatch(typeof(WaterVolume), nameof(WaterVolume.SetupMaterial))]
        private static class WaterVolume_SetupMaterial_Patch {
            private static void Postfix(WaterVolume __instance) {
                ApplyTo(__instance);
            }
        }

        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.Update))]
        private static class EnvMan_Update_Patch {
            private static void Postfix(EnvMan __instance) {
                if (__instance != farWaterOwner) {
                    farWaterOwner = __instance;
                    farWater = __instance.transform.Find("WaterPlane/watersurface")?.GetComponent<MeshRenderer>();
                    farWaterIsland = -1;
                }
                Camera camera = Utils.GetMainCamera();
                if (farWater == null || camera == null) { return; }

                Vector3 position = camera.transform.position;
                IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island);
                int id = island?.Id ?? -1;
                if (id == farWaterIsland) { return; }
                farWaterIsland = id;
                if (island != null) {
                    Apply(farWater, island);
                } else {
                    Clear(farWater);
                }
            }
        }
    }
}
