using HarmonyLib;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Shift + Use on an activated boss stone travels to the player's island of that boss's biome.
    //
    // Boss stone item stands hold exactly one trophy orientation, so vanilla never does anything with
    // the alt flag on them and it is free to take over.
    internal static class BossStonePatches {
        private const float RequestCooldown = 3f;
        private static float lastRequest = -RequestCooldown;

        private static BossIslands.BossIsland BossFor(ItemStand stand, out BossStone stone) {
            stone = stand.GetComponentInParent<BossStone>();
            if (stone == null) { return null; }
            return BossIslands.ByStonePrefab(Utils.GetPrefabName(stone.gameObject));
        }

        [HarmonyPatch(typeof(ItemStand), nameof(ItemStand.Interact))]
        private static class ItemStand_Interact_Patch {
            private static bool Prefix(ItemStand __instance, Humanoid user, bool hold, bool alt, ref bool __result) {
                if (alt == false || hold || user != Player.m_localPlayer) { return true; }
                BossIslands.BossIsland boss = BossFor(__instance, out BossStone stone);
                if (boss == null) { return true; }
                __result = true;

                if (BossIslands.IsEnabled(boss) == false) {
                    user.Message(MessageHud.MessageType.Center, "$eh_msg_island_disabled");
                    return false;
                }
                if (stone.IsActivated() == false) {
                    user.Message(MessageHud.MessageType.Center, "$eh_msg_stone_inactive");
                    return false;
                }
                // Checked here because unique keys live in the player's profile, which only the client has.
                if (ValConfig.RequirePersonalBossKill.Value && Player.m_localPlayer.HaveUniqueKey(boss.DefeatKey) == false) {
                    user.Message(MessageHud.MessageType.Center, "$eh_msg_need_personal_kill");
                    return false;
                }
                if (Time.time - lastRequest < RequestCooldown) { return false; }
                lastRequest = Time.time;
                IslandNetwork.RequestIsland(boss.StonePrefab);
                return false;
            }
        }

        [HarmonyPatch(typeof(ItemStand), nameof(ItemStand.GetHoverText))]
        private static class ItemStand_GetHoverText_Patch {
            private static void Postfix(ItemStand __instance, ref string __result) {
                if (string.IsNullOrEmpty(__result) || __instance.HaveAttachment() == false) { return; }
                BossIslands.BossIsland boss = BossFor(__instance, out BossStone stone);
                if (boss == null || BossIslands.IsEnabled(boss) == false || stone.IsActivated() == false) { return; }
                __result += Localization.instance.Localize(
                    "\n[<color=yellow><b>$KEY_AltPlace + $KEY_Use</b></color>] $eh_hover_travel_island",
                    IslandMonument.BiomeName(boss.Biome));
            }
        }
    }
}
