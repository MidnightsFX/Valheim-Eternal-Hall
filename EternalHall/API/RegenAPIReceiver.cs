using System;
using System.Collections.Generic;

namespace EternalHall {
    // Implementation behind EternalHall.RegenAPI in API/API.cs, found by reflection like IslandAPIReceiver.
    // Its version is IslandAPIReceiver.ApiVersion: one number covers the whole API file.
    //
    // The two regeneration events let other mods forget what they kept about the old main world. Their arguments
    // cross as name -> value maps, rebuilt into classes by the facade, like islands in IslandAPIReceiver.
    //
    // Main thread only.
    public static class RegenAPIReceiver {
        private static readonly List<Action<Dictionary<string, object>>> regeneratedListeners = new List<Action<Dictionary<string, object>>>();
        private static readonly List<Action<Dictionary<string, object>>> playerResetListeners = new List<Action<Dictionary<string, object>>>();

        // Server (or host): the main world has just been cleared and given its new seed, before its new locations are
        // placed. Raised by an admin's eh-regen while the world loads at the next start, before anyone has joined. Keys:
        //   generation (int, regenerations so far, this one included), seed (string, the new seed).
        public static void AddWorldRegeneratedListener(Action<Dictionary<string, object>> listener) {
            if (listener != null && regeneratedListeners.Contains(listener) == false) { regeneratedListeners.Add(listener); }
        }

        public static void RemoveWorldRegeneratedListener(Action<Dictionary<string, object>> listener) {
            regeneratedListeners.Remove(listener);
        }

        // A player's machine: the local character's logout point, bed and map in the old main world have just been
        // reset, as the character joins a world remade since it last played there, before it spawns. Raised once per
        // character and regeneration. Keys:
        //   generation (int).
        public static void AddPlayerWorldResetListener(Action<Dictionary<string, object>> listener) {
            if (listener != null && playerResetListeners.Contains(listener) == false) { playerResetListeners.Add(listener); }
        }

        public static void RemovePlayerWorldResetListener(Action<Dictionary<string, object>> listener) {
            playerResetListeners.Remove(listener);
        }

        internal static void RaiseWorldRegenerated(int generation, string seed) {
            Logger.LogInfo($"Telling {regeneratedListeners.Count} other mod listener(s) the main world was regenerated (generation {generation}, seed '{seed}').");
            Raise(regeneratedListeners, "world regeneration", new Dictionary<string, object>() {
                { "generation", generation },
                { "seed", seed ?? "" },
            });
        }

        internal static void RaisePlayerWorldReset(int generation) {
            Logger.LogInfo($"Telling {playerResetListeners.Count} other mod listener(s) this character's main world was reset (generation {generation}).");
            Raise(playerResetListeners, "player world reset", new Dictionary<string, object>() {
                { "generation", generation },
            });
        }

        // Each listener gets its own copy, so one mod changing the map cannot change what the next one reads.
        private static void Raise(List<Action<Dictionary<string, object>>> listeners, string what, Dictionary<string, object> values) {
            foreach (Action<Dictionary<string, object>> listener in listeners.ToArray()) {
                try {
                    listener(new Dictionary<string, object>(values));
                } catch (Exception e) {
                    Logger.LogWarning($"A {what} listener from another mod failed: {e}");
                }
            }
        }
    }
}
