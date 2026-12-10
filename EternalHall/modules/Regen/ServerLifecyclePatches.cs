using EternalHall.modules.Islands;
using HarmonyLib;
using System.Collections;
using UnityEngine;

namespace EternalHall.modules.Regen {
    // Where the island registry and world regeneration hook into the server's world load and save.
    //
    //   ZNet.Awake        -> load the registry; apply a scheduled seed change before the generator starts
    //   ZNet.LoadWorld    -> clear the main world if regenerating (world save read, locations not yet made)
    //   ServerLoadWorld   -> start background upkeep
    //   ZNet.SaveWorld    -> save the registry alongside the world
    internal static class ServerLifecyclePatches {
        private const float TempleCheckInterval = 10f;

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.Awake))]
        private static class ZNet_Awake_Patch {
            private static void Prefix() {
                WorldRegen.Reset();
                Anchors.AnchorNetwork.Reset();
                if (ZNet.m_isServer == false || ZNet.m_world == null) { return; }
                IslandRegistry.ServerLoad(ZNet.m_world);
                WorldRegen.ApplySeedChange(ZNet.m_world);
            }
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.LoadWorld))]
        private static class ZNet_LoadWorld_Patch {
            private static void Postfix() {
                WorldRegen.WipeMainWorld();
            }
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.LoadOldWorld))]
        private static class ZNet_LoadOldWorld_Patch {
            private static void Postfix() {
                WorldRegen.WipeMainWorld();
            }
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.ServerLoadWorld))]
        private static class ZNet_ServerLoadWorld_Patch {
            private static void Postfix(ZNet __instance) {
                if (IslandRegistry.Data == null) { return; }
                __instance.StartCoroutine(IslandPopulation.RecoverFromMonuments());
                __instance.StartCoroutine(TempleUpkeep());
            }
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.SaveWorld))]
        private static class ZNet_SaveWorld_Patch {
            private static void Postfix() {
                if (IslandRegistry.Data == null) { return; }
                WorldRegen.OnWorldSaved();
                IslandRegistry.ServerSave();
            }
        }

        // Keeps boss stone positions current for the monuments, and finishes re-linking the stones after a
        // regeneration once the new Sacrificial Stones have generated.
        private static IEnumerator TempleUpkeep() {
            WaitForSeconds wait = new WaitForSeconds(TempleCheckInterval);
            while (ZNet.instance != null && IslandRegistry.Data != null) {
                yield return wait;
                if (ZoneSystem.instance == null || ZoneSystem.instance.LocationsGenerated == false) { continue; }
                try {
                    WorldRegen.TickTemple();
                } catch (System.Exception e) {
                    Logger.LogWarning($"Checking the Sacrificial Stones failed: {e.Message}");
                }
            }
        }
    }
}
