using EternalHall.modules.Islands;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace EternalHall.modules.Anchors {
    // What the server saves about anchors, in the island registry's sidecar beside the world. Only anchors someone
    // has attuned to are written down: the stones themselves are part of the world save. Emptied when the main
    // world is regenerated, since every anchor goes with it.
    public class AnchorData {
        // Anchor key -> where its stone stands, x,y,z.
        public Dictionary<string, float[]> Places = new Dictionary<string, float[]>();
        // Player id -> the keys of the anchors that player is attuned to, in the order they found them.
        public Dictionary<long, List<string>> Attuned = new Dictionary<long, List<string>>();
    }

    // An anchor the local player is attuned to, as the server sent it.
    internal sealed class AnchorInfo {
        internal readonly string Key;
        internal readonly Vector3 Position;

        internal AnchorInfo(string key, Vector3 position) {
            Key = key;
            Position = position;
        }

        internal string Name => AnchorNames.Name(Key, Position);
    }

    // An anchor's key and name. The key is where its stone stands, to the meter, which stays the same for the life of
    // the world; the stone keeps a copy in its ZDO, so every machine reads the same key. The name follows from the
    // key, so it is the same on every machine without being sent: one of the Elder Futhark and the anchor's biome.
    internal static class AnchorNames {
        private static readonly string[] Runes = {
            "Fehu", "Uruz", "Thurisaz", "Ansuz", "Raidho", "Kenaz", "Gebo", "Wunjo",
            "Hagalaz", "Naudiz", "Isa", "Jera", "Eihwaz", "Perthro", "Algiz", "Sowilo",
            "Tiwaz", "Berkano", "Ehwaz", "Mannaz", "Laguz", "Ingwaz", "Dagaz", "Othala",
        };

        internal static string KeyFor(Vector3 position) {
            return Mathf.RoundToInt(position.x).ToString(CultureInfo.InvariantCulture) + "," + Mathf.RoundToInt(position.z).ToString(CultureInfo.InvariantCulture);
        }

        internal static string Rune(string key) {
            return Runes[(key.GetStableHashCode() & int.MaxValue) % Runes.Length];
        }

        internal static string Name(string key, Vector3 position) {
            Heightmap.Biome biome = WorldGenerator.instance != null ? WorldGenerator.instance.GetBiome(position) : Heightmap.Biome.None;
            return Localization.instance.Localize("$eh_anchor_name", Rune(key), IslandMonument.BiomeName(biome));
        }
    }
}
