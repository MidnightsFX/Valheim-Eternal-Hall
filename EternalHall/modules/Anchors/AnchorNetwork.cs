using HarmonyLib;
using System.Collections.Generic;

namespace EternalHall.modules.Anchors {
    // Server <-> client traffic for anchors. Per-connection ZRpc, for the same reasons as IslandNetwork: the server
    // knows for certain which player is attuning, and a client only takes its list from its own server connection.
    //
    //   Attune       client -> server  "attune me to the anchor I am standing by", answered with List
    //   ListRequest  client -> server  "which anchors am I attuned to", when the player spawns
    //   List         server -> client  the player's anchors, with a message to show, if any
    //
    // On a host, the local player's requests are answered on the spot.
    internal static class AnchorNetwork {
        private const string AttuneRpc = EternalHall.PluginGUID + ".AnchorAttune";
        private const string ListRequestRpc = EternalHall.PluginGUID + ".AnchorListRequest";
        private const string ListRpc = EternalHall.PluginGUID + ".AnchorList";

        private const int ListFormat = 1;

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.OnNewConnection))]
        private static class ZNet_OnNewConnection_Patch {
            private static void Postfix(ZNet __instance, ZNetPeer peer) {
                if (__instance.IsServer()) {
                    peer.m_rpc.Register(AttuneRpc, OnServerAttune);
                    peer.m_rpc.Register<long>(ListRequestRpc, OnServerListRequest);
                } else {
                    peer.m_rpc.Register<ZPackage>(ListRpc, OnClientList);
                }
            }
        }

        internal static void RequestAttune() {
            if (ZNet.instance == null) { return; }
            if (ZNet.instance.IsServer()) {
                Player player = Player.m_localPlayer;
                if (player == null) { return; }
                AnchorRegistry.TryAttune(player.GetPlayerID(), player.GetPlayerName(), player.transform.position, out string key, out string message);
                AnchorClient.Apply(AnchorRegistry.For(player.GetPlayerID()), message, key);
                return;
            }
            ZNet.instance.GetServerRPC()?.Invoke(AttuneRpc);
        }

        private static void OnServerAttune(ZRpc rpc) {
            ZNetPeer peer = ZNet.instance.GetPeer(rpc);
            if (peer == null || peer.IsReady() == false) { return; }
            // Only a player standing in the world can attune, so this needs their character.
            ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
            long playerId = character != null ? character.GetLong(ZDOVars.s_playerID) : 0;
            if (playerId == 0) {
                Send(peer, new List<AnchorInfo>(), "$eh_anchor_msg_failed", "");
                return;
            }
            AnchorRegistry.TryAttune(playerId, peer.m_playerName, character.GetPosition(), out string key, out string message);
            Send(peer, AnchorRegistry.For(playerId), message, key);
        }

        // Asked for when the local player spawns, from the character's profile rather than the player.
        internal static void RequestList() {
            PlayerProfile profile = Game.instance?.GetPlayerProfile();
            if (ZNet.instance == null || profile == null) { return; }
            if (ZNet.instance.IsServer()) {
                AnchorClient.Apply(AnchorRegistry.For(profile.GetPlayerID()), null, null);
                return;
            }
            ZNet.instance.GetServerRPC()?.Invoke(ListRequestRpc, profile.GetPlayerID());
        }

        private static void OnServerListRequest(ZRpc rpc, long claimedId) {
            ZNetPeer peer = ZNet.instance.GetPeer(rpc);
            if (peer == null || peer.IsReady() == false) { return; }
            if (TryGetPlayerId(peer, claimedId, out long playerId) == false) { return; }
            Send(peer, AnchorRegistry.For(playerId), null, null);
        }

        // Peer -> the player id it claimed before it had a character. See TryGetPlayerId.
        private static readonly Dictionary<long, long> claimedIds = new Dictionary<long, long>();

        internal static void Reset() {
            claimedIds.Clear();
        }

        // The player a connection speaks for: their character's, once it exists. The list is asked for as the player
        // spawns, before there may be a character to read their id from, so the client's own word is taken, but only
        // one id per connection, so a client cannot read the anchors of a list of made-up ids.
        private static bool TryGetPlayerId(ZNetPeer peer, long claimedId, out long playerId) {
            ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
            if (character != null && character.GetLong(ZDOVars.s_playerID) != 0) {
                playerId = character.GetLong(ZDOVars.s_playerID);
                return true;
            }
            if (claimedIds.TryGetValue(peer.m_uid, out long claimed) == false) {
                claimedIds[peer.m_uid] = claimedId;
                claimed = claimedId;
            }
            playerId = claimedId;
            if (claimed != claimedId || claimedId == 0) {
                Logger.LogWarning($"{peer.m_playerName} asked for their anchors as player {claimedId} after already asking as {claimed}; refused.");
                return false;
            }
            return true;
        }

        private static void Send(ZNetPeer peer, List<AnchorInfo> anchors, string message, string key) {
            ZPackage package = new ZPackage();
            package.Write(ListFormat);
            package.Write(message ?? "");
            package.Write(key ?? "");
            package.Write(anchors.Count);
            foreach (AnchorInfo anchor in anchors) {
                package.Write(anchor.Key);
                package.Write(anchor.Position);
            }
            peer.m_rpc.Invoke(ListRpc, package);
        }

        private static void OnClientList(ZRpc rpc, ZPackage package) {
            int format = package.ReadInt();
            if (format != ListFormat) {
                Logger.LogError($"The server sent anchors in format {format}, this client understands {ListFormat}. Update EternalHall on both.");
                return;
            }
            string message = package.ReadString();
            string key = package.ReadString();
            int count = package.ReadInt();
            List<AnchorInfo> anchors = new List<AnchorInfo>(count);
            for (int i = 0; i < count; i++) {
                anchors.Add(new AnchorInfo(package.ReadString(), package.ReadVector3()));
            }
            AnchorClient.Apply(anchors, message, key);
        }
    }
}
