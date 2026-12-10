using System.Collections.Generic;

namespace EternalHall.modules.Islands {
    // Save data for one island. Everything needed to rebuild its terrain is here, so the island never
    // depends on the world seed and survives a world regeneration unchanged.
    public class IslandRecord {
        public int Id;
        public long OwnerId;
        public string OwnerName = "";
        // Set on islands another mod requested through the API (for example "clans:<id>"); OwnerId is
        // then 0. Empty on a player's boss island.
        public string OwnerKey = "";
        public Heightmap.Biome Biome;
        public int SlotX;
        public int SlotZ;
        public int Seed;
        public float VirtualX;
        public float VirtualZ;
        public float LandRadius;
        public long CreatedUtcTicks;
        // How the terrain is shaped (IslandTerrain.CurrentTerrainVersion when created). Fixed for the island's
        // life, so an update that changes the shapes never moves land under what someone built. Missing from
        // older saves, which reads as 0: the original shapes.
        public int TerrainVersion;
    }

    // A trophy that was hung on a boss stone before the world was regenerated, waiting to be hung on the
    // new world's stone once it exists.
    public class TrophyRecord {
        public string StonePrefab = "";
        public int ItemHash;
        public int Variant;
        public int Quality = 1;
    }

    public class PendingRegen {
        public string Seed = "";
        public string RequestedBy = "";
        public long RequestedUtcTicks;
    }

    // Everything this mod saves for a world. Kept in a sidecar file next to the world save.
    public class IslandRegistryData {
        public int Version = 1;
        // Fixed when the first island is created; changing it would move every existing island.
        public int SlotSize = IslandLayout.DefaultSlotSize;
        // Seeds the island terrain noise. Independent of the world seed so regeneration leaves islands
        // exactly as they were.
        public int IslandNoiseSeed;
        public int NextId = 1;
        // Bumped by every regeneration. Clients compare it against what they last saw to know when their
        // map and main-world spawn points have gone stale.
        public int WorldGeneration;
        public List<IslandRecord> Islands = new List<IslandRecord>();
        // Last known position of each boss stone, by stone prefab. Monuments send players back here.
        public Dictionary<string, float[]> BossStones = new Dictionary<string, float[]>();
        public PendingRegen PendingRegen;
        public List<TrophyRecord> PendingTrophies = new List<TrophyRecord>();
        // ZDO ids ("user:id") of main world tombstones kept through a regeneration, waiting to be moved
        // next to the new Sacrificial Stones.
        public List<string> PendingTombstones = new List<string>();
        // The main world's anchors players have attuned to. Missing from files written before anchors existed.
        public modules.Anchors.AnchorData Anchors = new modules.Anchors.AnchorData();
    }
}
