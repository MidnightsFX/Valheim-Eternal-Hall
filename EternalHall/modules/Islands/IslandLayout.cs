using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // One island as the terrain code sees it. Immutable once built, because the heightmap worker thread
    // reads these with no lock.
    internal sealed class IslandInfo {
        internal readonly int Id;
        internal readonly long OwnerId;
        internal readonly string OwnerName;
        internal readonly string OwnerKey;
        internal readonly Heightmap.Biome Biome;
        internal readonly int SlotX;
        internal readonly int SlotZ;
        internal readonly int Seed;
        // World position of the island centre (x, z).
        internal readonly Vector2 Center;
        // Where the island samples biome terrain from, in the island noise generator's space. See
        // IslandTerrain for why islands borrow terrain from a virtual position inside the normal world.
        internal readonly Vector2 Virtual;
        internal readonly float LandRadius;
        // Past this distance from the centre the ocean ends and the island falls away into the void.
        internal readonly float RimRadius;
        // Offsets the coastline noise so two islands of the same size are not the same shape.
        internal readonly Vector2 CoastNoiseOffset;
        // See IslandRecord.TerrainVersion.
        internal readonly int TerrainVersion;

        internal IslandInfo(IslandRecord record, int slotSize) {
            Id = record.Id;
            OwnerId = record.OwnerId;
            OwnerName = record.OwnerName ?? "";
            OwnerKey = record.OwnerKey ?? "";
            Biome = record.Biome;
            SlotX = record.SlotX;
            SlotZ = record.SlotZ;
            Seed = record.Seed;
            Center = new Vector2(record.SlotX * slotSize, record.SlotZ * slotSize);
            Virtual = new Vector2(record.VirtualX, record.VirtualZ);
            LandRadius = record.LandRadius;
            RimRadius = IslandLayout.RimRadiusFor(slotSize);
            System.Random rng = new System.Random(record.Seed);
            CoastNoiseOffset = new Vector2((float)(rng.NextDouble() * 1000.0), (float)(rng.NextDouble() * 1000.0));
            TerrainVersion = record.TerrainVersion;
        }

        internal Vector3 CenterPosition(float y = 0f) {
            return new Vector3(Center.x, y, Center.y);
        }

        public override string ToString() {
            string owner = OwnerKey.Length > 0 ? OwnerKey : OwnerId.ToString();
            return $"#{Id} {Biome} owner {OwnerName} ({owner}) at {Center.x:0},{Center.y:0}";
        }
    }

    // Everything the game reads while generating terrain, swapped as a whole. Readers grab the current
    // reference once and work from it, so a registry update mid-build can never show them half an island
    // list.
    internal sealed class IslandSnapshot {
        internal readonly int SlotSize;
        internal readonly int NoiseSeed;
        internal readonly int WorldGeneration;
        internal readonly bool RegenPending;
        internal readonly IReadOnlyList<IslandInfo> All;
        internal readonly Dictionary<long, IslandInfo> BySlot;
        internal readonly Dictionary<string, Vector3> BossStones;

        internal static readonly IslandSnapshot Empty = new IslandSnapshot(IslandLayout.DefaultSlotSize, 0, 0, false,
            new List<IslandInfo>(), new Dictionary<string, Vector3>());

        internal IslandSnapshot(int slotSize, int noiseSeed, int worldGeneration, bool regenPending,
                                List<IslandInfo> islands, Dictionary<string, Vector3> bossStones) {
            SlotSize = slotSize;
            NoiseSeed = noiseSeed;
            WorldGeneration = worldGeneration;
            RegenPending = regenPending;
            All = islands;
            BySlot = new Dictionary<long, IslandInfo>();
            foreach (IslandInfo island in islands) {
                BySlot[IslandLayout.SlotKey(island.SlotX, island.SlotZ)] = island;
            }
            BossStones = bossStones;
        }
    }

    // Where islands go, and the lookups every generation patch starts with.
    //
    // Islands sit on a square grid of slots centred on the world origin, using only the slots that lie
    // wholly outside the main world. The grid stops at +-16,256m because ZoneSystem.SectorToIndex folds
    // every zone beyond +-256 zones into one shared sector, which would make every object out there
    // visible to every player out there. Slots inside +-12,288m come first, because that is the area the
    // vanilla minimap texture covers.
    internal static class IslandLayout {
        internal const int DefaultSlotSize = 640;
        // The main world's ocean ends at 10,500m. Islands stay clear of its edge winds and pushes.
        internal const float MainWorldClearance = 10800f;
        internal const float SectorLimit = 16256f;
        internal const float MinimapLimit = 12288f;

        // Below this distance from the origin no point can be inside an island slot, and almost every
        // call the game makes is from the main world, so this is the check that keeps the patches cheap.
        private const float FastRejectRadiusSqr = 10500f * 10500f;

        private static IslandSnapshot current = IslandSnapshot.Empty;

        internal static IslandSnapshot Current => Volatile.Read(ref current);

        internal static void Publish(IslandSnapshot snapshot) {
            Volatile.Write(ref current, snapshot ?? IslandSnapshot.Empty);
        }

        internal static long SlotKey(int x, int z) {
            return ((long)x << 32) | (uint)z;
        }

        // Ocean extends to 40m short of the slot edge, leaving 80m of void between neighbours. That is
        // wider than a zone, which IslandWater relies on: it draws each zone's water as one island's sea or
        // as void, so no zone may reach two seas.
        internal static float RimRadiusFor(int slotSize) {
            return slotSize * 0.5f - 40f;
        }

        internal static bool TryGetIsland(float x, float z, out IslandInfo island) {
            island = null;
            if (x * x + z * z < FastRejectRadiusSqr) { return false; }
            IslandSnapshot snapshot = Current;
            if (snapshot.BySlot.Count == 0) { return false; }
            int sx = (int)Math.Floor(x / snapshot.SlotSize + 0.5f);
            int sz = (int)Math.Floor(z / snapshot.SlotSize + 0.5f);
            return snapshot.BySlot.TryGetValue(SlotKey(sx, sz), out island);
        }

        // As TryGetIsland, also giving the offset from the island centre.
        internal static bool TryGetIsland(float x, float z, out IslandInfo island, out Vector2 local) {
            if (TryGetIsland(x, z, out island)) {
                local = new Vector2(x - island.Center.x, z - island.Center.y);
                return true;
            }
            local = Vector2.zero;
            return false;
        }

        // True anywhere in an allocated island's slot, ocean and void included.
        internal static bool IsInIslandSlot(Vector3 position) {
            return TryGetIsland(position.x, position.z, out _);
        }

        // Every slot an island may use, best first. Deterministic for a given slot size, so allocation is
        // stable across restarts and the same on every machine that ever needs to repeat it.
        internal static List<Vector2Int> CandidateSlots(int slotSize) {
            float half = slotSize * 0.5f;
            int max = (int)Math.Floor((SectorLimit - half) / slotSize);
            List<(Vector2Int slot, bool inMap, float distance)> slots = new List<(Vector2Int, bool, float)>();
            for (int x = -max; x <= max; x++) {
                for (int z = -max; z <= max; z++) {
                    float cx = x * slotSize;
                    float cz = z * slotSize;
                    float dx = Math.Max(Math.Abs(cx) - half, 0f);
                    float dz = Math.Max(Math.Abs(cz) - half, 0f);
                    if (Math.Sqrt(dx * dx + dz * dz) < MainWorldClearance) { continue; }
                    bool inMap = Math.Abs(cx) + half <= MinimapLimit && Math.Abs(cz) + half <= MinimapLimit;
                    slots.Add((new Vector2Int(x, z), inMap, (float)Math.Sqrt(cx * cx + cz * cz)));
                }
            }
            return slots
                .OrderByDescending(s => s.inMap)
                .ThenBy(s => s.distance)
                .ThenBy(s => Math.Atan2(s.slot.y, s.slot.x))
                .Select(s => s.slot)
                .ToList();
        }
    }
}
