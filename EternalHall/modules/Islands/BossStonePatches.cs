using HarmonyLib;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // Using an activated boss stone travels to the player's island of that boss's biome, in place of
    // reading it.
    //
    // The patches are on the stone's RuneStone rather than its ItemStand: once the trophy is hung the
    // item stand cannot be emptied, so vanilla gives it no hover text and the player only ever sees the
    // stone's "Read" prompt.
    internal static class BossStonePatches {
        private const float RequestCooldown = 3f;
        private static float lastRequest = -RequestCooldown;

        // The boss behind a rune stone that should offer travel, or null to leave it vanilla.
        private static BossIslands.BossIsland TravelBossFor(RuneStone rune) {
            BossStone stone = rune.GetComponentInParent<BossStone>();
            if (stone == null || stone.IsActivated() == false) { return null; }
            BossIslands.BossIsland boss = BossIslands.ByStonePrefab(Utils.GetPrefabName(stone.gameObject));
            return BossIslands.IsEnabled(boss) ? boss : null;
        }

        [HarmonyPatch(typeof(RuneStone), nameof(RuneStone.Interact))]
        private static class RuneStone_Interact_Patch {
            private static bool Prefix(RuneStone __instance, Humanoid character, bool hold, ref bool __result) {
                if (hold || character != Player.m_localPlayer) { return true; }
                BossIslands.BossIsland boss = TravelBossFor(__instance);
                if (boss == null) { return true; }
                __result = true;

                // Checked here because unique keys live in the player's profile, which only the client has.
                if (ValConfig.RequirePersonalBossKill.Value && Player.m_localPlayer.HaveUniqueKey(boss.DefeatKey) == false) {
                    character.Message(MessageHud.MessageType.Center, "$eh_msg_need_personal_kill");
                    return false;
                }
                if (Time.time - lastRequest < RequestCooldown) { return false; }
                lastRequest = Time.time;
                IslandNetwork.RequestIsland(boss.StonePrefab);
                return false;
            }
        }

        [HarmonyPatch(typeof(RuneStone), nameof(RuneStone.GetHoverText))]
        private static class RuneStone_GetHoverText_Patch {
            private static void Postfix(RuneStone __instance, ref string __result) {
                BossIslands.BossIsland boss = TravelBossFor(__instance);
                if (boss == null) { return; }
                __result = Localization.instance.Localize(
                    __instance.m_name + "\n[<color=yellow><b>$KEY_Use</b></color>] $eh_hover_travel_island",
                    IslandMonument.BiomeName(boss.Biome));
            }
        }
    }
}
