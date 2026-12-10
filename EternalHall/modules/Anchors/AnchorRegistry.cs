using EternalHall.modules.Islands;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EternalHall.modules.Anchors {
    // The server's record of who is attuned to which anchor, and its checks.
    //
    // Attuning is the server's decision: the player has to be standing by an anchor stone, which the server reads
    // from its own copy of the world, so a client cannot attune itself to an anchor it has never been to. Each player
    // attunes for themselves; finding an anchor is the point.
    //
    // When an admin regenerates the main world, every anchor goes with it, and so does every
    // attunement. This listens for that through the same API event other mods use.
    internal static class AnchorRegistry {
        // How far from a stone a player may stand and still attune to it, allowing for the server's copy of the
        // player's position being a moment behind.
        private const float Reach = 12f;

        private static AnchorData Data => IslandRegistry.Data?.Anchors;

        internal static void Init() {
            RegenAPIReceiver.AddWorldRegeneratedListener(OnWorldRegenerated);
        }

        // The anchors a player is attuned to, oldest first.
        internal static List<AnchorInfo> For(long playerId) {
            List<AnchorInfo> list = new List<AnchorInfo>();
            AnchorData data = Data;
            if (data == null || data.Attuned.TryGetValue(playerId, out List<string> keys) == false) { return list; }
            foreach (string key in keys) {
                if (data.Places.TryGetValue(key, out float[] p) && p != null && p.Length == 3) {
                    list.Add(new AnchorInfo(key, new Vector3(p[0], p[1], p[2])));
                }
            }
            return list;
        }

        // Attunes the player standing at this position to the anchor stone beside them. The key is the anchor's,
        // even when the player was already attuned to it; null when there is no stone in reach.
        internal static bool TryAttune(long playerId, string playerName, Vector3 position, out string key, out string message) {
            key = null;
            AnchorData data = Data;
            if (ValConfig.AnchorsEnabled.Value == false) {
                message = "$eh_anchor_msg_silent";
                return false;
            }
            if (data == null || playerId == 0) {
                message = "$eh_anchor_msg_failed";
                return false;
            }
            ZDO stone = FindStoneNear(position);
            if (stone == null) {
                message = "$eh_anchor_msg_too_far";
                return false;
            }
            key = Anchor.KeyOf(stone);
            Vector3 at = stone.GetPosition();
            data.Places[key] = new[] { at.x, at.y, at.z };
            if (data.Attuned.TryGetValue(playerId, out List<string> keys) == false) {
                keys = new List<string>();
                data.Attuned[playerId] = keys;
            }
            if (keys.Contains(key)) {
                message = "$eh_anchor_msg_already";
                return true;
            }
            keys.Add(key);
            IslandRegistry.ServerSave();
            message = "$eh_anchor_msg_attuned";
            Logger.LogInfo($"{playerName} ({playerId}) attuned to the anchor at {key}; {keys.Count} known.");
            return true;
        }

        // The anchor stone's ZDO in the zones around a position, if one stands within reach.
        private static ZDO FindStoneNear(Vector3 position) {
            Vector2s zone = ZoneSystem.GetZone(position);
            ZDO best = null;
            float bestDistance = Reach;
            for (int dx = -1; dx <= 1; dx++) {
                for (int dz = -1; dz <= 1; dz++) {
                    ZoneSystem.SectorIndex index = ZoneSystem.SectorToIndex(new Vector2s(zone.x + dx, zone.y + dz));
                    if (index.Sector < 0 || index.Sector >= ZDOMan.instance.m_objectsBySector.Length) { continue; }
                    List<ZDO> objects = ZDOMan.instance.m_objectsBySector[index.Sector];
                    if (objects == null) { continue; }
                    foreach (ZDO zdo in objects) {
                        if (zdo.GetPrefab() != AnchorLocation.PrefabHash) { continue; }
                        float distance = Utils.DistanceXZ(zdo.GetPosition(), position);
                        if (distance <= bestDistance) {
                            best = zdo;
                            bestDistance = distance;
                        }
                    }
                }
            }
            return best;
        }

        // Server: the old world's anchors are gone, and everyone's attunements with them. Players online are told
        // now; those offline get the empty list when they join.
        private static void OnWorldRegenerated(Dictionary<string, object> regeneration) {
            AnchorData data = Data;
            if (data == null) { return; }
            int attunements = data.Attuned.Values.Sum(k => k.Count);
            data.Places.Clear();
            data.Attuned.Clear();
            IslandRegistry.ServerSave();
            Logger.LogInfo($"The main world was regenerated: {attunements} anchor attunements forgotten.");
        }
    }
}
