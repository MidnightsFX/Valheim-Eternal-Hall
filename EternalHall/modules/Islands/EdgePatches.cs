using HarmonyLib;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // The edge of the world, moved to the edge of each island.
    //
    // Vanilla measures the edge from the world origin: past 10,420m the sea pushes you outward, past
    // 10,500m the water drops away, and below y=-10 out there you die. Inside an island slot the same
    // rules apply, measured from the island centre against its rim, so sailing or swimming off an
    // island ends the same way sailing off the world does.
    internal static class EdgePatches {
        // How far inside the rim the outward push starts. Vanilla uses 80m (10,420 to 10,500).
        private const float PushWidth = 80f;

        [HarmonyPatch(typeof(Player), nameof(Player.EdgeOfWorldKill))]
        private static class Player_EdgeOfWorldKill_Patch {
            private static bool Prefix(Player __instance, float dt) {
                Vector3 position = __instance.transform.position;
                if (IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island, out Vector2 local) == false) { return true; }
                if (__instance.IsDead()) { return false; }

                float distance = local.magnitude;
                float pushStart = island.RimRadius - PushWidth;
                if (distance > pushStart && (__instance.IsSwimming() || position.y < 30f)) {
                    Vector3 outward = new Vector3(local.x, 0f, local.y).normalized;
                    float speed = Utils.LerpStep(pushStart, island.RimRadius, distance) * 10f;
                    __instance.m_body.MovePosition(__instance.m_body.position + outward * speed * dt);
                }
                if (distance > pushStart && position.y < -10f) {
                    HitData hit = new HitData();
                    hit.m_damage.m_damage = 99999f;
                    hit.m_hitType = HitData.HitType.EdgeOfWorld;
                    __instance.Damage(hit);
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(Ship), nameof(Ship.ApplyEdgeForce))]
        private static class Ship_ApplyEdgeForce_Patch {
            private static bool Prefix(Ship __instance, float dt) {
                Vector3 position = __instance.transform.position;
                if (IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island, out Vector2 local) == false) { return true; }
                float distance = local.magnitude;
                float pushStart = island.RimRadius - PushWidth;
                if (distance > pushStart) {
                    Vector3 outward = new Vector3(local.x, 0f, local.y).normalized;
                    float force = Utils.LerpStep(pushStart, island.RimRadius, distance) * 8f;
                    __instance.m_body.AddForce(outward * force * dt, ForceMode.VelocityChange);
                }
                return false;
            }
        }

        // Vanilla lowers the water surface 100m past 10,500m, which is every island. Put it back inside
        // the rim, so the island's sea floats ships and only the void beyond drops away.
        [HarmonyPatch(typeof(WaterVolume), nameof(WaterVolume.GetWaterSurface))]
        private static class WaterVolume_GetWaterSurface_Patch {
            private static void Postfix(WaterVolume __instance, Vector3 point, ref float __result) {
                if (__instance.m_forceDepth >= 0f) { return; }
                if (IslandLayout.TryGetIsland(point.x, point.z, out IslandInfo island, out Vector2 local) == false) { return; }
                if (local.magnitude <= island.RimRadius) {
                    __result += 100f;
                }
            }
        }

        // Vanilla forces a full-strength wind outward over the last 500m of the world, which is the whole
        // of every island. This is UpdateWind with that check measured from the island instead.
        [HarmonyPatch(typeof(EnvMan), nameof(EnvMan.UpdateWind))]
        private static class EnvMan_UpdateWind_Patch {
            private static bool Prefix(EnvMan __instance, long timeSec, float dt) {
                Player player = Player.m_localPlayer;
                if (__instance.m_debugWind || player == null || player.InInterior()) { return true; }
                Vector3 position = player.transform.position;
                if (IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island, out Vector2 local) == false) { return true; }

                EnvSetup environment = __instance.GetCurrentEnvironment();
                if (environment != null) {
                    UnityEngine.Random.State state = UnityEngine.Random.state;
                    float angle = 0f;
                    float intensity = 0.5f;
                    __instance.AddWindOctave(timeSec, 1, ref angle, ref intensity);
                    __instance.AddWindOctave(timeSec, 2, ref angle, ref intensity);
                    __instance.AddWindOctave(timeSec, 4, ref angle, ref intensity);
                    __instance.AddWindOctave(timeSec, 8, ref angle, ref intensity);
                    UnityEngine.Random.state = state;
                    Vector3 direction = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                    intensity = Mathf.Lerp(environment.m_windMin, environment.m_windMax, intensity);

                    float distance = local.magnitude;
                    float edgeStart = island.RimRadius - PushWidth;
                    if (distance > edgeStart) {
                        float t = Utils.LerpStep(edgeStart, island.RimRadius, distance);
                        t = 1f - Mathf.Pow(1f - t, 2f);
                        direction = new Vector3(local.x, 0f, local.y).normalized;
                        intensity = Mathf.Lerp(intensity, 1f, t);
                    } else {
                        Ship ship = Ship.GetLocalShip();
                        if (ship != null && ship.IsWindControllActive()) {
                            direction = ship.transform.forward;
                        }
                    }
                    __instance.SetTargetWind(direction, intensity);
                }
                __instance.UpdateWindTransition(dt);
                return false;
            }
        }
    }
}
