using System;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Island terrain.
    //
    // An island borrows real biome terrain instead of imitating it. It keeps a second WorldGenerator,
    // seeded with the registry's island noise seed rather than the world seed, and asks it for the
    // biome's height at a "virtual" point inside the normal world: the island's virtual centre plus the
    // offset from the island's real centre. Vanilla's per-biome height functions then produce the same
    // hills, Mistlands spires and Ashlands lava fields they would anywhere else, with two changes made
    // while an island is being sampled:
    //
    //   - GetBaseHeight, the continent-scale shape every biome builds on, returns the island's shape
    //     instead, so each island is one landmass with a coast.
    //   - The generator has no rivers, so AddRivers never carves through an island.
    //
    // Because the generator never sees the world seed, regenerating the world leaves islands intact.
    //
    // Everything here runs on HeightmapBuilder's worker thread as well as the main thread.
    internal static class IslandTerrain {
        internal static WorldGenerator Generator;
        private static int generatorSeed;

        // The island the current thread is sampling, read by the GetBaseHeight patch.
        [ThreadStatic]
        private static IslandInfo sampling;

        private const float BeachWidth = 24f;
        private const float VoidHeight = -400f;
        // Distance over which the ocean floor drops into the void at the rim.
        private const float RimDropWidth = 8f;

        internal static bool IsSampling(WorldGenerator generator) {
            return generator == Generator && sampling != null;
        }

        // Main thread only: the WorldGenerator constructor reseeds UnityEngine.Random.
        internal static void EnsureGenerator(int noiseSeed) {
            if (Generator != null && generatorSeed == noiseSeed) { return; }
            int version = WorldGenerator.instance?.m_world?.m_worldGenVersion ?? 2;
            World world = new World() {
                m_name = "EternalHall_Islands",
                m_seedName = "EternalHall_Islands",
                m_seed = noiseSeed,
                m_worldGenVersion = version,
                // Skips river and lake pregeneration in the constructor, which is slow and which islands
                // must not have anyway. Cleared straight after so the height functions take their normal
                // path rather than the main menu's.
                m_menu = true,
            };
            UnityEngine.Random.State state = UnityEngine.Random.state;
            WorldGenerator generator = new WorldGenerator(world);
            UnityEngine.Random.state = state;
            world.m_menu = false;
            Generator = generator;
            generatorSeed = noiseSeed;
        }

        // Where an island's terrain is sampled from. Each biome's height function expects to be in that
        // biome's part of the world: Ashlands relief only rises near the Ashlands ring, so Ashlands
        // islands are anchored just inside it. Everything else is anchored near the origin, far from both
        // rings, with a per-island offset so no two islands share a landscape.
        internal static Vector2 PickVirtualCenter(Heightmap.Biome biome, int seed) {
            System.Random rng = new System.Random(seed);
            if (biome == Heightmap.Biome.AshLands) {
                return new Vector2((float)(rng.NextDouble() * 3000.0 - 1500.0), (float)(-9300.0 + rng.NextDouble() * 200.0 - 100.0));
            }
            return new Vector2((float)(rng.NextDouble() * 8000.0 - 4000.0), (float)(rng.NextDouble() * 8000.0 - 4000.0));
        }

        // Distance used when vegetation asks how far a point is from the world centre. Vegetation is
        // tuned for where its biome naturally occurs, so an island reports that instead of its real,
        // far-outside-the-world distance.
        internal static float DistanceForVegetation(Vector3 point) {
            if (IslandLayout.TryGetIsland(point.x, point.z, out IslandInfo island) == false) {
                return Utils.LengthXZ(point);
            }
            switch (island.Biome) {
                case Heightmap.Biome.Meadows: return 1500f;
                case Heightmap.Biome.BlackForest: return 3500f;
                case Heightmap.Biome.Swamp: return 4500f;
                case Heightmap.Biome.Mountain: return 5000f;
                case Heightmap.Biome.Plains: return 6500f;
                case Heightmap.Biome.Mistlands: return 8000f;
                case Heightmap.Biome.AshLands: return 9500f;
                case Heightmap.Biome.DeepNorth: return 9500f;
                default: return 3000f;
            }
        }

        // The radius of the coast in a given direction. Noise sampled around a circle, so the coastline
        // is irregular but closes on itself.
        internal static float CoastRadius(IslandInfo island, float lx, float lz) {
            double angle = Math.Atan2(lz, lx);
            double nx = Math.Cos(angle) * 1.6 + island.CoastNoiseOffset.x;
            double nz = Math.Sin(angle) * 1.6 + island.CoastNoiseOffset.y;
            float noise = DUtils.PerlinNoise(nx, nz);
            float radius = island.LandRadius * (0.82f + 0.36f * noise);
            return Math.Min(radius, island.RimRadius - 40f);
        }

        // 1 on land, 0 at sea, smooth across the beach.
        private static float LandFactor(float distance, float coast) {
            float t = Mathf.Clamp01((distance - (coast - BeachWidth)) / (BeachWidth * 2f));
            return 1f - t * t * (3f - 2f * t);
        }

        // Terrain height in meters at a world point inside an island's slot.
        internal static float GetHeight(IslandInfo island, float wx, float wz, out Color mask) {
            mask = Color.black;
            float lx = wx - island.Center.x;
            float lz = wz - island.Center.y;
            float distance = (float)Math.Sqrt(lx * lx + lz * lz);
            if (distance >= island.RimRadius + RimDropWidth || Generator == null) {
                return VoidHeight;
            }

            float coast = CoastRadius(island, lx, lz);
            float land = LandFactor(distance, coast);
            // Shallows by the beach, deepening to the rim. Water level is 30m.
            float oceanFloor = Mathf.Lerp(16f, -20f, Mathf.Clamp01((distance - coast) / Math.Max(island.RimRadius - coast, 1f)));

            float height = oceanFloor;
            if (land > 0f) {
                IslandInfo previous = sampling;
                sampling = island;
                try {
                    height = Generator.GetBiomeHeight(island.Biome, island.Virtual.x + lx, island.Virtual.y + lz, out mask);
                } finally {
                    sampling = previous;
                }
                height = Mathf.Lerp(oceanFloor, height, land);
                mask = Color.Lerp(Color.black, mask, land);
            }

            if (distance > island.RimRadius) {
                height = Mathf.Lerp(height, VoidHeight, (distance - island.RimRadius) / RimDropWidth);
            }
            return height;
        }

        // The island's continent shape, standing in for WorldGenerator.GetBaseHeight while sampling.
        // Raw units: multiply by 200 for meters, water is at 0.15.
        internal static float GetBaseHeight(float vx, float vz) {
            IslandInfo island = sampling;
            float lx = vx - island.Virtual.x;
            float lz = vz - island.Virtual.y;
            float distance = (float)Math.Sqrt(lx * lx + lz * lz);
            float coast = CoastRadius(island, lx, lz);
            float land = LandFactor(distance, coast);
            float inland = Mathf.Clamp01(1f - distance / Math.Max(coast, 1f));

            float target;
            switch (island.Biome) {
                case Heightmap.Biome.Mountain:
                    // Mountain height doubles anything above 0.4, so this rises from sea cliffs to peaks.
                    target = 0.3f + 0.32f * inland;
                    break;
                case Heightmap.Biome.BlackForest:
                    target = 0.24f;
                    break;
                case Heightmap.Biome.DeepNorth:
                    // DeepNorth adds 0.1 on top of the base.
                    target = 0.13f;
                    break;
                case Heightmap.Biome.Mistlands:
                    target = 0.19f;
                    break;
                default:
                    target = 0.21f;
                    break;
            }

            // Gentle rolling variation inland, fixed per island.
            float roll = (DUtils.PerlinNoise((lx + island.CoastNoiseOffset.x) * 0.006, (lz + island.CoastNoiseOffset.y) * 0.006) - 0.5f) * 0.08f;
            return Mathf.Lerp(-0.08f, target + roll * land, land);
        }

        internal static float GetHeightOrVanilla(float wx, float wz) {
            if (IslandLayout.TryGetIsland(wx, wz, out IslandInfo island)) {
                return GetHeight(island, wx, wz, out _);
            }
            return WorldGenerator.instance.GetHeight(wx, wz);
        }

        internal static bool IsOnLand(IslandInfo island, Vector3 position, float margin) {
            float lx = position.x - island.Center.x;
            float lz = position.z - island.Center.y;
            float distance = (float)Math.Sqrt(lx * lx + lz * lz);
            return distance + margin < CoastRadius(island, lx, lz) - BeachWidth;
        }
    }
}
