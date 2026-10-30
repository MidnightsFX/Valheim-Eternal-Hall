using UnityEngine;

namespace EternalHall.modules.Islands {
    // Moving the local player between the main world and islands.
    internal static class IslandTravel {
        // Arrivals land a few meters south of the monument rather than on top of it.
        private static readonly Vector3 ArrivalOffset = new Vector3(0f, 0f, -8f);

        internal static Vector3 ArrivalPoint(IslandInfo island) {
            Vector3 point = island.CenterPosition() + ArrivalOffset;
            point.y = IslandTerrain.GetHeight(island, point.x, point.z, out _) + 1f;
            return point;
        }

        // A null message travels silently, for callers that announce the trip themselves.
        internal static bool GoToIsland(Player player, Vector3 target, string message = "$eh_msg_traveling_island") {
            Quaternion facing = Quaternion.LookRotation(-ArrivalOffset.normalized);
            if (player.TeleportTo(target, facing, distantTeleport: true) == false) { return false; }
            if (message != null) { player.Message(MessageHud.MessageType.Center, message); }
            return true;
        }

        // Back to the boss stone that matches the island, or the Sacrificial Stones if the server has
        // not seen that stone yet.
        internal static void ReturnToMainWorld(Player player, BossIslands.BossIsland boss) {
            Vector3 target;
            bool haveTemple = ZoneSystem.instance.GetLocationIcon(Game.instance.m_StartLocation, out Vector3 templePos);
            if (boss != null && IslandLayout.Current.BossStones.TryGetValue(boss.StonePrefab, out Vector3 stone)) {
                // Stand on the temple side of the stone, facing it.
                Vector3 toTemple = haveTemple ? templePos - stone : Vector3.forward;
                toTemple.y = 0f;
                target = stone + (toTemple.sqrMagnitude > 0.01f ? toTemple.normalized : Vector3.forward) * 4f;
            } else if (haveTemple) {
                target = templePos + Vector3.up * 2f;
            } else {
                player.Message(MessageHud.MessageType.Center, "$eh_msg_no_return");
                return;
            }
            Vector3 look = haveTemple ? templePos - target : Vector3.forward;
            look.y = 0f;
            Quaternion facing = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look) : Quaternion.identity;
            if (player.TeleportTo(target, facing, distantTeleport: true)) {
                player.Message(MessageHud.MessageType.Center, "$eh_msg_traveling_home");
            }
        }
    }
}
