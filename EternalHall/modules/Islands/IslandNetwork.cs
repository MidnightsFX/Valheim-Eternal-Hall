using HarmonyLib;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Server <-> client traffic for islands.
    //
    // Per-connection ZRpc rather than Jotunn CustomRPC or routed RPCs: a ZRpc handler is bound to the
    // socket a call arrived on, so the server knows for certain which player is asking for an island,
    // and a client only accepts registry updates from its own server connection. It also avoids routed
    // teleport RPCs, which some server protection mods drop from non-admins.
    internal static class IslandNetwork {
        private const string RegistryRpc = EternalHall.PluginGUID + ".Registry";
        private const string RequestIslandRpc = EternalHall.PluginGUID + ".RequestIsland";
        private const string IslandTargetRpc = EternalHall.PluginGUID + ".IslandTarget";
        private const string AdminIslandRpc = EternalHall.PluginGUID + ".AdminIsland";

        // How close to the boss stone a player must be standing to use it.
        private const float StoneReach = 12f;

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.OnNewConnection))]
        private static class ZNet_OnNewConnection_Patch {
            private static void Postfix(ZNet __instance, ZNetPeer peer) {
                if (__instance.IsServer()) {
                    peer.m_rpc.Register<string>(RequestIslandRpc, OnServerRequestIsland);
                    peer.m_rpc.Register<string, string>(AdminIslandRpc, OnServerAdminIsland);
                } else {
                    peer.m_rpc.Register<ZPackage>(RegistryRpc, OnClientRegistry);
                    peer.m_rpc.Register<bool, Vector3, string>(IslandTargetRpc, OnClientIslandTarget);
                }
            }
        }

        // The server answers a client's handshake here, before the client spawns, so the client has the
        // island list before it builds terrain around wherever it logged out.
        [HarmonyPatch(typeof(ZNet), nameof(ZNet.RPC_PeerInfo))]
        private static class ZNet_RPC_PeerInfo_Patch {
            private static void Postfix(ZNet __instance, ZRpc rpc) {
                if (__instance.IsServer() == false || IslandRegistry.Data == null) { return; }
                ZNetPeer peer = __instance.GetPeer(rpc);
                if (peer == null || peer.IsReady() == false) { return; }
                SendRegistry(peer);
            }
        }

        private static void SendRegistry(ZNetPeer peer) {
            ZPackage package = new ZPackage();
            IslandRegistry.WriteSnapshot(package);
            peer.m_rpc.Invoke(RegistryRpc, package);
        }

        internal static void BroadcastRegistry() {
            if (ZNet.instance == null || ZNet.instance.IsServer() == false || IslandRegistry.Data == null) { return; }
            foreach (ZNetPeer peer in ZNet.instance.GetPeers()) {
                if (peer.IsReady()) { SendRegistry(peer); }
            }
        }

        private static void OnClientRegistry(ZRpc rpc, ZPackage package) {
            IslandRegistry.ApplyFromServer(package);
        }

        // ---------------------------------------------------------------------------------------
        // Island travel
        // ---------------------------------------------------------------------------------------

        // Asks for the local player's island behind a boss stone. Runs locally on a host.
        internal static void RequestIsland(string stonePrefab) {
            if (ZNet.instance == null) { return; }
            if (ZNet.instance.IsServer()) {
                Player player = Player.m_localPlayer;
                if (player == null) { return; }
                bool ok = TryResolveIsland(stonePrefab, player.GetPlayerID(), player.GetPlayerName(), player.transform.position,
                    out Vector3 target, out string error);
                OnIslandTarget(ok, target, error);
                return;
            }
            ZRpc server = ZNet.instance.GetServerRPC();
            if (server == null) { return; }
            server.Invoke(RequestIslandRpc, stonePrefab);
        }

        private static void OnServerRequestIsland(ZRpc rpc, string stonePrefab) {
            ZNetPeer peer = ZNet.instance.GetPeer(rpc);
            if (peer == null || peer.IsReady() == false) { return; }

            long playerId = peer.m_playerID;
            string playerName = peer.m_playerName;
            ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
            if (character != null) {
                long fromZdo = character.GetLong(ZDOVars.s_playerID);
                if (fromZdo != 0) { playerId = fromZdo; }
            }
            Vector3 position = character != null ? character.GetPosition() : peer.GetRefPos();

            bool ok = TryResolveIsland(stonePrefab, playerId, playerName, position, out Vector3 target, out string error);
            rpc.Invoke(IslandTargetRpc, ok, target, error ?? "");
        }

        // ---------------------------------------------------------------------------------------
        // Admin travel: no boss stone needed. With an owner name, goes to that player's existing island;
        // without one, to (creating if needed) the admin's own.
        // ---------------------------------------------------------------------------------------

        internal static void RequestAdminIsland(string bossOrBiome, string ownerName) {
            if (ZNet.instance == null) { return; }
            if (ZNet.instance.IsServer()) {
                Player player = Player.m_localPlayer;
                if (player == null) { return; }
                bool ok = TryResolveAdminIsland(bossOrBiome, ownerName, player.GetPlayerID(), player.GetPlayerName(), out Vector3 target, out string error);
                OnIslandTarget(ok, target, error);
                return;
            }
            ZNet.instance.GetServerRPC()?.Invoke(AdminIslandRpc, bossOrBiome ?? "", ownerName ?? "");
        }

        private static void OnServerAdminIsland(ZRpc rpc, string bossOrBiome, string ownerName) {
            ZNetPeer peer = ZNet.instance.GetPeer(rpc);
            if (peer == null || peer.IsReady() == false) { return; }
            if (ZNet.instance.IsAdmin(peer.m_socket.GetHostName()) == false) {
                rpc.Invoke(IslandTargetRpc, false, Vector3.zero, "$eh_msg_admin_only");
                return;
            }
            long playerId = peer.m_playerID;
            ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
            if (character != null && character.GetLong(ZDOVars.s_playerID) != 0) {
                playerId = character.GetLong(ZDOVars.s_playerID);
            }
            bool ok = TryResolveAdminIsland(bossOrBiome, ownerName, playerId, peer.m_playerName, out Vector3 target, out string error);
            rpc.Invoke(IslandTargetRpc, ok, target, error ?? "");
        }

        private static bool TryResolveAdminIsland(string bossOrBiome, string ownerName, long playerId, string playerName,
                                                  out Vector3 target, out string error) {
            target = Vector3.zero;
            error = null;
            BossIslands.BossIsland boss = BossIslands.Find(bossOrBiome);
            if (boss == null || IslandRegistry.Data == null) {
                error = "$eh_msg_island_unavailable";
                return false;
            }
            IslandRecord record;
            if (string.IsNullOrEmpty(ownerName) == false) {
                record = IslandRegistry.Data.Islands.Find(i => i.Biome == boss.Biome
                    && string.Equals(i.OwnerName, ownerName, System.StringComparison.OrdinalIgnoreCase));
                if (record == null) {
                    error = "$eh_msg_no_such_island";
                    return false;
                }
            } else {
                record = IslandRegistry.GetOrCreate(playerId, playerName, boss.Biome, out _);
                if (record == null) {
                    error = "$eh_msg_island_full";
                    return false;
                }
            }
            target = IslandTravel.ArrivalPoint(IslandLayout.Current.All.FindIsland(record.Id));
            return true;
        }

        private static void OnClientIslandTarget(ZRpc rpc, bool ok, Vector3 target, string error) {
            OnIslandTarget(ok, target, error);
        }

        private static void OnIslandTarget(bool ok, Vector3 target, string error) {
            Player player = Player.m_localPlayer;
            if (player == null) { return; }
            if (ok == false) {
                player.Message(MessageHud.MessageType.Center, string.IsNullOrEmpty(error) ? "$eh_msg_island_unavailable" : error);
                return;
            }
            IslandTravel.GoToIsland(player, target);
        }

        // Server side of a boss stone request: checks the stone, then finds or creates the island.
        // Returns the island's arrival point.
        private static bool TryResolveIsland(string stonePrefab, long playerId, string playerName, Vector3 requesterPosition,
                                             out Vector3 target, out string error) {
            target = Vector3.zero;
            error = null;
            BossIslands.BossIsland boss = BossIslands.ByStonePrefab(stonePrefab);
            if (boss == null || BossIslands.IsEnabled(boss) == false) {
                error = "$eh_msg_island_disabled";
                return false;
            }
            if (IslandRegistry.Data == null) {
                error = "$eh_msg_island_unavailable";
                return false;
            }
            if (playerId == 0) {
                error = "$eh_msg_island_unavailable";
                return false;
            }

            ZDO stone = FindStoneNear(boss, requesterPosition);
            if (stone == null) {
                error = "$eh_msg_stone_too_far";
                return false;
            }
            if (stone.GetInt(ZDOVars.s_item) == 0) {
                error = "$eh_msg_stone_inactive";
                return false;
            }
            IslandRegistry.SetBossStonePosition(boss.StonePrefab, stone.GetPosition());

            IslandRecord record = IslandRegistry.GetOrCreate(playerId, playerName, boss.Biome, out _);
            if (record == null) {
                error = "$eh_msg_island_full";
                return false;
            }
            IslandInfo island = IslandLayout.Current.All.FindIsland(record.Id);
            target = IslandTravel.ArrivalPoint(island);
            return true;
        }

        // The boss stone's ZDO in the zones around the requester, if it is within reach.
        private static ZDO FindStoneNear(BossIslands.BossIsland boss, Vector3 position) {
            int hash = boss.StonePrefab.GetStableHashCode();
            Vector2s zone = ZoneSystem.GetZone(position);
            for (int dx = -1; dx <= 1; dx++) {
                for (int dz = -1; dz <= 1; dz++) {
                    ZoneSystem.SectorIndex index = ZoneSystem.SectorToIndex(new Vector2s(zone.x + dx, zone.y + dz));
                    var objects = ZDOMan.instance.m_objectsBySector[index.Sector];
                    if (objects == null) { continue; }
                    foreach (ZDO zdo in objects) {
                        if (zdo.GetPrefab() == hash && Utils.DistanceXZ(zdo.GetPosition(), position) <= StoneReach) {
                            return zdo;
                        }
                    }
                }
            }
            return null;
        }

        private static IslandInfo FindIsland(this System.Collections.Generic.IReadOnlyList<IslandInfo> islands, int id) {
            foreach (IslandInfo island in islands) {
                if (island.Id == id) { return island; }
            }
            return null;
        }
    }
}
