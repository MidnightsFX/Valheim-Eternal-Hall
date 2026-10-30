using System;
using System.Collections.Generic;
using System.Linq;

namespace EternalHall.modules.Islands {
    // The fixed pairing between the boss stones at the Sacrificial Stones and the biome of the island
    // each one opens. Keyed by the boss stone prefab, which is what both the stone's ZDO and its
    // in-scene object identify themselves by.
    internal static class BossIslands {
        internal class BossIsland {
            internal string Boss;
            internal string StonePrefab;
            internal Heightmap.Biome Biome;
            // The unique key a player gets for killing the boss, used by RequirePersonalBossKill.
            internal string DefeatKey;
        }

        internal static readonly List<BossIsland> All = new List<BossIsland>() {
            new BossIsland() { Boss = "Eikthyr", StonePrefab = "BossStone_Eikthyr", Biome = Heightmap.Biome.Meadows, DefeatKey = "defeated_eikthyr" },
            new BossIsland() { Boss = "TheElder", StonePrefab = "BossStone_TheElder", Biome = Heightmap.Biome.BlackForest, DefeatKey = "defeated_gdking" },
            new BossIsland() { Boss = "Bonemass", StonePrefab = "BossStone_Bonemass", Biome = Heightmap.Biome.Swamp, DefeatKey = "defeated_bonemass" },
            new BossIsland() { Boss = "DragonQueen", StonePrefab = "BossStone_DragonQueen", Biome = Heightmap.Biome.Mountain, DefeatKey = "defeated_dragon" },
            new BossIsland() { Boss = "Yagluth", StonePrefab = "BossStone_Yagluth", Biome = Heightmap.Biome.Plains, DefeatKey = "defeated_goblinking" },
            new BossIsland() { Boss = "TheQueen", StonePrefab = "BossStone_TheQueen", Biome = Heightmap.Biome.Mistlands, DefeatKey = "defeated_queen" },
            new BossIsland() { Boss = "Fader", StonePrefab = "BossStone_Fader", Biome = Heightmap.Biome.AshLands, DefeatKey = "defeated_fader" },
        };

        private static readonly Dictionary<int, BossIsland> byStoneHash = All.ToDictionary(b => b.StonePrefab.GetStableHashCode());

        internal static readonly HashSet<int> StoneHashes = new HashSet<int>(byStoneHash.Keys);

        internal static BossIsland ByStonePrefab(string prefab) {
            return All.FirstOrDefault(b => string.Equals(b.StonePrefab, prefab, StringComparison.OrdinalIgnoreCase));
        }

        internal static BossIsland ByStoneHash(int hash) {
            return byStoneHash.TryGetValue(hash, out BossIsland found) ? found : null;
        }

        internal static BossIsland ByBiome(Heightmap.Biome biome) {
            return All.FirstOrDefault(b => b.Biome == biome);
        }

        // Accepts the boss name, the stone prefab or the biome, so console commands can take whichever
        // the admin remembers.
        internal static BossIsland Find(string name) {
            if (string.IsNullOrEmpty(name)) { return null; }
            return All.FirstOrDefault(b =>
                string.Equals(b.Boss, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(b.StonePrefab, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(b.Biome.ToString(), name, StringComparison.OrdinalIgnoreCase));
        }

        // Whether this boss's stone offers travel. Only the stone path reads it; admin travel and islands
        // requested through the API do not depend on it.
        internal static bool IsEnabled(BossIsland boss) {
            if (boss == null || ValConfig.BossStoneTravel.Value == false) { return false; }
            return ValConfig.EnabledBossIslands.Value
                .Split(',')
                .Any(s => string.Equals(s.Trim(), boss.Boss, StringComparison.OrdinalIgnoreCase));
        }
    }
}
